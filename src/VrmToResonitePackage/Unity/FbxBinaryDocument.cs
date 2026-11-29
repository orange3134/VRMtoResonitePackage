using System.Text;

namespace VrmToResonitePackage.Unity;

/// <summary>Reads the binary FBX scene sections and preserves encoded properties for import-time edits.</summary>
internal sealed class FbxBinaryDocument
{
    internal enum ReadMode { Preserve, Metadata, MorphRemoval, Mesh }

    private readonly byte[] _bytes;
    private readonly bool _wide;
    private readonly int _footer;
    private readonly List<Node> _roots = new();
    private int HeaderSize => _wide ? 25 : 13;

    public List<Node> Objects => _roots.FirstOrDefault(n => n.Name == "Objects")?.Children;
    public List<Node> Connections => _roots.FirstOrDefault(n => n.Name == "Connections")?.Children;
    public IEnumerable<(long Child, long Parent)> ObjectLinks => (Connections ?? [])
        .Where(n => n.Name == "C" && n.Values is ["OO", long, long, ..])
        .Select(n => ((long)n.Values[1], (long)n.Values[2]));

    public static bool IsBinary(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 27 && bytes.StartsWith("Kaydara FBX Binary"u8);

    public FbxBinaryDocument(byte[] bytes, ReadMode mode)
    {
        _bytes = bytes;
        _wide = BitConverter.ToInt32(bytes, 23) >= 7500;
        using var reader = new BinaryReader(new MemoryStream(bytes, writable: false), Encoding.UTF8);
        reader.BaseStream.Position = 27;
        while (true)
        {
            _footer = checked((int)reader.BaseStream.Position);
            var root = ReadNode(reader, bytes.Length, mode, root: true);
            if (root == null) break;
            _roots.Add(root);
        }

        // Normalize scene IDs once for all graph consumers. Unedited properties retain their encoding.
        foreach (var obj in Objects ?? []) WidenId(obj, 0);
        foreach (var link in Connections ?? [])
        {
            if (link.Name != "C") continue;
            WidenId(link, 1);
            WidenId(link, 2);
        }

        static void WidenId(Node node, int index)
        {
            if (node.Values.Length > index && node.Values[index] is int id) node.Values[index] = (long)id;
        }
    }

    private Node ReadNode(BinaryReader reader, long parentEnd, ReadMode mode, bool root = false)
    {
        var stream = reader.BaseStream;
        if (parentEnd - stream.Position < HeaderSize) throw new InvalidDataException("Truncated FBX node header.");
        long end = _wide ? checked((long)reader.ReadUInt64()) : reader.ReadUInt32();
        long count = _wide ? checked((long)reader.ReadUInt64()) : reader.ReadUInt32();
        long length = _wide ? checked((long)reader.ReadUInt64()) : reader.ReadUInt32();
        int nameLength = reader.ReadByte();
        if (end == 0) return null;
        if (end > parentEnd || end - stream.Position < nameLength || length > end - stream.Position - nameLength ||
            count > length)
            throw new InvalidDataException("Invalid FBX node bounds.");

        string name = Encoding.UTF8.GetString(reader.ReadBytes(nameLength));
        int start = checked((int)stream.Position);
        var raw = _bytes.AsMemory(start, (int)length);
        stream.Position += length;
        if (root && name is not ("Objects" or "Connections")) mode = ReadMode.Preserve;
        bool decode = mode switch
        {
            ReadMode.Mesh => true,
            ReadMode.Metadata => name is "Geometry" or "Deformer" or "C" or "Model" or "P" or "DeformPercent" or "FullWeights",
            ReadMode.MorphRemoval => name is "Geometry" or "Deformer" or "C",
            _ => false,
        };
        var values = decode ? new object[(int)count] : [];
        if (values.Length > 0)
        {
            using var props = new BinaryReader(new MemoryStream(_bytes, start, raw.Length, writable: false), Encoding.UTF8);
            for (int i = 0; i < values.Length; i++)
                values[i] = ReadProperty(props, raw, name, mode);
        }
        var node = new Node { Name = name, Properties = raw, PropertyCount = (int)count, Values = values };
        while (stream.Position < end)
        {
            var child = ReadNode(reader, end, mode);
            if (child == null) { node.Terminator = true; break; }
            node.Children.Add(child);
        }
        if (stream.Position != end) throw new InvalidDataException("Invalid FBX node end.");
        return node;
    }

    private static object ReadProperty(BinaryReader reader, ReadOnlyMemory<byte> properties, string name, ReadMode mode)
    {
        ReadOnlyMemory<byte> TakeBytes(int length)
        {
            int start = checked((int)reader.BaseStream.Position);
            if (length < 0 || length > properties.Length - start) throw new InvalidDataException("Invalid FBX property length.");
            reader.BaseStream.Position += length;
            return properties.Slice(start, length);
        }

        char type = (char)reader.ReadByte();
        switch (type)
        {
            case 'Y': return reader.ReadInt16();
            case 'C': return reader.ReadBoolean();
            case 'I': return reader.ReadInt32();
            case 'F': return reader.ReadSingle();
            case 'D': return reader.ReadDouble();
            case 'L': return reader.ReadInt64();
            case 'S': return Encoding.UTF8.GetString(TakeBytes(reader.ReadInt32()).Span);
            case 'R': return TakeBytes(reader.ReadInt32());
            case 'd': case 'i': case 'f': case 'l': case 'b': case 'c':
                int count = reader.ReadInt32(), encoding = reader.ReadInt32();
                var stored = TakeBytes(reader.ReadInt32()).Span;
                if (count < 0 || encoding is not (0 or 1)) throw new InvalidDataException("Invalid FBX array header.");
                if (mode != ReadMode.Mesh && name != "FullWeights") return null;
                return type switch
                {
                    'd' => FbxNumericArray.Decode<double>(stored, count, encoding),
                    'f' when name is "FullWeights" => FbxNumericArray.Decode<float>(stored, count, encoding),
                    'f' when name is "Vertices" or "Normals" or "Weights" =>
                        Array.ConvertAll(FbxNumericArray.Decode<float>(stored, count, encoding), value => (double)value),
                    'i' when mode == ReadMode.Mesh => FbxNumericArray.Decode<int>(stored, count, encoding),
                    _ => null,
                };
            default: throw new InvalidDataException($"Unknown FBX property {type}.");
        }
    }

    public void Save(string path)
    {
        using var stream = File.Create(path); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(_bytes, 0, 27);
        foreach (var node in _roots) WriteNode(writer, node);
        writer.Write(_bytes, _footer, _bytes.Length - _footer);
    }

    private void WriteNode(BinaryWriter writer, Node node)
    {
        long start = writer.BaseStream.Position;
        writer.Write(new byte[HeaderSize]); byte[] name = Encoding.UTF8.GetBytes(node.Name);
        writer.Write(name); writer.Write(node.Properties.Span);
        foreach (var child in node.Children) WriteNode(writer, child);
        if (node.Terminator || node.Children.Count > 0) writer.Write(new byte[HeaderSize]);
        long end = writer.BaseStream.Position; writer.BaseStream.Position = start;
        if (_wide) { writer.Write((ulong)end); writer.Write((ulong)node.PropertyCount); writer.Write((ulong)node.Properties.Length); }
        else { writer.Write(checked((uint)end)); writer.Write((uint)node.PropertyCount); writer.Write((uint)node.Properties.Length); }
        writer.Write(checked((byte)name.Length)); writer.BaseStream.Position = end;
    }

    internal sealed class Node
    {
        public string Name;
        public ReadOnlyMemory<byte> Properties;
        public int PropertyCount;
        public object[] Values;
        public bool Terminator;
        public List<Node> Children = new();
        public static Node New(string name, object value, params Node[] children)
        {
            var node = WithProperties(name, value == null ? [] : [value]);
            node.Children.AddRange(children);
            return node;
        }

        public static Node WithProperties(string name, params object[] values)
        {
            using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            foreach (object value in values)
            {
                switch (value)
                {
                    case int i: writer.Write((byte)'I'); writer.Write(i); break;
                    case long l: writer.Write((byte)'L'); writer.Write(l); break;
                    case double number: writer.Write((byte)'D'); writer.Write(number); break;
                    case string s: writer.Write((byte)'S'); byte[] utf8 = Encoding.UTF8.GetBytes(s); writer.Write(utf8.Length); writer.Write(utf8); break;
                    case double[] a:
                        writer.Write((byte)'d'); writer.Write(a.Length); writer.Write(0); writer.Write(a.Length * 8);
                        foreach (double d in a) writer.Write(d); break;
                    default: throw new InvalidDataException("Unsupported generated FBX property.");
                }
            }
            return new() { Name = name, Properties = stream.ToArray(), PropertyCount = values.Length, Values = values };
        }
    }
}
