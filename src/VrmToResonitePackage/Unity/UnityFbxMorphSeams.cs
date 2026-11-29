using System.Globalization;
using System.Text;
using Elements.Core;

namespace VrmToResonitePackage.Unity;

/// <summary>Applies the model's morph import policy before Assimp welds vertices and chooses renderer types.</summary>
internal static partial class UnityFbxMorphSeams
{
    public static string Prepare(string path, bool importBlendShapes = true, string outputPath = null,
        IReadOnlyDictionary<long, string> shapeGeometryNames = null, bool matchUnityPolygons = false,
        UnitySkinWeights skinWeights = null)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < 27 || !bytes.AsSpan().StartsWith("Kaydara FBX Binary"u8))
            return importBlendShapes && skinWeights == null ? path : PrepareAscii(path, bytes, importBlendShapes, outputPath, skinWeights);
        var document = new Document(bytes, importBlendShapes || matchUnityPolygons || skinWeights != null);
        var objects = document.Roots.FirstOrDefault(n => n.Name == "Objects")?.Children;
        var connections = document.Roots.FirstOrDefault(n => n.Name == "Connections")?.Children;
        if (objects == null || connections == null) return path;
        bool weightsChanged = skinWeights != null && FilterBinaryWeights(objects, connections, skinWeights);
        bool topologyChanged = false;
        if (matchUnityPolygons)
            foreach (var mesh in objects.Where(n => IsGeometry(n, "Mesh")))
            {
                topologyChanged |= TriangulateNgons(mesh);
                topologyChanged |= RotateQuadCorners(mesh);
            }
        if (!importBlendShapes)
        {
            var deformers = objects.Where(n => n.Name == "Deformer" && n.Values is [int or long, _, "BlendShape", ..])
                .Select(n => Convert.ToInt64(n.Values[0])).ToHashSet();
            int removed = connections.RemoveAll(n => n.Name == "C" && n.Values is ["OO", int or long, ..] &&
                    deformers.Contains(Convert.ToInt64(n.Values[1])));
            foreach (var mesh in objects.Where(n => IsGeometry(n, "Mesh")))
                removed += mesh.Children.RemoveAll(n => n.Name == "Shape");
            if (removed == 0 && !topologyChanged && !weightsChanged) return path;
            string filtered = outputPath ?? Path.ChangeExtension(path, ".no-morphs.fbx");
            document.Save(filtered);
            return filtered;
        }
        int embeddedShapes = ExpandEmbeddedShapes(objects, connections);
        // Only Geometry and Deformer objects participate in Shape -> Channel ->
        // BlendShape -> Mesh traversal. Some exporters repeat unrelated Texture IDs
        // (e.g. Nagma); leave those records intact without indexing them here.
        var byId = objects.Where(n => (n.Name is "Geometry" or "Deformer") && n.Values.FirstOrDefault() is long)
            .ToDictionary(n => (long)n.Values[0]);
        var parents = connections.Where(n => n.Name == "C" && n.Values.Length >= 3 && n.Values[0] as string == "OO")
            .GroupBy(n => (long)n.Values[1]).ToDictionary(g => g.Key, g => g.Select(n => (long)n.Values[2]).ToArray());
        var shapes = new Dictionary<long, List<Node>>();
        foreach (var shape in objects.Where(n => IsGeometry(n, "Shape")))
        {
            if (shapeGeometryNames != null && shapeGeometryNames.TryGetValue((long)shape.Values[0], out string name))
            {
                string original = (string)shape.Values[1];
                int separator = original.IndexOf('\0');
                shape.Values[1] = separator < 0 ? name : name + original[separator..];
                shape.Properties = Node.WithProperties("Geometry", shape.Values).Properties;
            }
            var visited = new HashSet<long>();
            void Visit(long id)
            {
                if (!visited.Add(id) || !byId.TryGetValue(id, out var node)) return;
                if (IsGeometry(node, "Mesh"))
                {
                    if (!shapes.TryGetValue(id, out var list)) shapes[id] = list = new();
                    list.Add(shape); return;
                }
                foreach (long parent in parents.GetValueOrDefault(id) ?? []) Visit(parent);
            }
            Visit((long)shape.Values[0]);
        }
        int protectedMeshes = 0;
        foreach (var (id, meshShapes) in shapes)
        {
            var mesh = byId[id];
            var positions = Array<double>(mesh, "Vertices");
            if (positions == null || positions.Length % 3 != 0) continue;
            int count = positions.Length / 3;
            var coincident = Enumerable.Range(0, count)
                .GroupBy(i => ((float)positions[i * 3], (float)positions[i * 3 + 1], (float)positions[i * 3 + 2]))
                .Where(g => g.Count() > 1).Select(g => g.ToArray()).ToArray();
            if (!meshShapes.Any(shape => HasMorphSeam(shape, coincident, count))) continue;

            // ImportVertexColors is disabled in the VRChat conversion path. Preserve all
            // authored color layers and use an unused one only as a temporary weld key.
            var used = mesh.Children.Where(n => n.Name == "LayerElementColor").Select(n => (int)n.Values[0]).ToHashSet();
            int channel = Enumerable.Range(0, 8).FirstOrDefault(i => !used.Contains(i), -1);
            if (channel < 0) throw new InvalidDataException("Cannot protect FBX morph seams: all eight color channels are occupied.");
            var colors = new double[count * 4];
            for (int i = 0; i < count; i++) { colors[i * 4] = i; colors[i * 4 + 3] = 1; }
            mesh.Children.Add(Node.New("LayerElementColor", channel,
                Node.New("Version", 101), Node.New("Name", "ResoPonMorphVertex"),
                Node.New("MappingInformationType", "ByVertice"), Node.New("ReferenceInformationType", "Direct"),
                Node.New("Colors", colors)));
            var layer = mesh.Children.FirstOrDefault(n => n.Name == "Layer" &&
                !n.Children.Any(c => c.Name == "LayerElement" && c.Children.Any(t => t.Name == "Type" && t.Values[0] as string == "LayerElementColor")));
            if (layer == null)
            {
                int index = mesh.Children.Where(n => n.Name == "Layer").Select(n => (int)n.Values[0]).DefaultIfEmpty(-1).Max() + 1;
                layer = Node.New("Layer", index, Node.New("Version", 100)); mesh.Children.Add(layer);
            }
            layer.Children.Add(Node.New("LayerElement", null, Node.New("Type", "LayerElementColor"), Node.New("TypedIndex", channel)));
            protectedMeshes++;
        }
        if (!weightsChanged && !topologyChanged && protectedMeshes == 0 && embeddedShapes == 0 && shapeGeometryNames is not { Count: > 0 }) return path;
        string output = outputPath ?? Path.ChangeExtension(path, ".morph-seams.fbx");
        document.Save(output);
        if (protectedMeshes > 0) UniLog.Log($"Protected morph seams in {protectedMeshes} FBX mesh(es): {Path.GetFileName(path)}.");
        if (embeddedShapes > 0) UniLog.Log($"Expanded {embeddedShapes} embedded FBX shapes: {Path.GetFileName(path)}.");
        return output;
    }

    private static bool IsGeometry(Node n, string kind) => n.Name == "Geometry" && n.Values.Length >= 3 && n.Values[2] as string == kind;

    // Older FBX files store the named Shape directly under its mesh. Assimp expects
    // separate geometry and deformer objects. Keep the sparse control-point arrays
    // verbatim and create the links in the mesh's original shape index order.
    private static int ExpandEmbeddedShapes(List<Node> objects, List<Node> connections)
    {
        var meshes = objects.Where(n => IsGeometry(n, "Mesh") && n.Children.Any(c => c.Name == "Shape")).ToArray();
        if (meshes.Length == 0) return 0;
        var used = objects.Select(n => n.Values.FirstOrDefault()).OfType<long>().ToHashSet();
        foreach (var c in connections.Where(n => n.Name == "C"))
            used.UnionWith(c.Values.Skip(1).Take(2).OfType<long>());
        long next = 0;
        long NewId()
        {
            do { next++; } while (used.Contains(next));
            return next;
        }
        void Link(long from, long to) => connections.Add(Node.WithProperties("C", "OO", from, to));

        int count = 0;
        foreach (var mesh in meshes)
        {
            var properties = mesh.Children.FirstOrDefault(n => n.Name == "Properties70");
            long deformer = NewId();
            var blendShape = Node.WithProperties("Deformer", deformer, "\0\u0001Deformer", "BlendShape");
            blendShape.Children.Add(Node.New("Version", 100));
            objects.Add(blendShape);
            Link(deformer, (long)mesh.Values[0]);
            foreach (var embedded in mesh.Children.Where(n => n.Name == "Shape").ToArray())
            {
                if (embedded.Values is not [string name])
                    throw new InvalidDataException("Expected a named embedded FBX shape.");
                long channelId = NewId(), shapeId = NewId();
                var channel = Node.WithProperties("Deformer", channelId, name + "\0\u0001Deformer", "BlendShapeChannel");
                channel.Children.Add(Node.New("Version", 100));
                var weight = properties?.Children.FirstOrDefault(p => p.Name == "P" && p.Values.FirstOrDefault() as string == name);
                channel.Children.Add(Node.New("DeformPercent", Convert.ToDouble(weight?.Values.LastOrDefault(), CultureInfo.InvariantCulture)));
                channel.Children.Add(Node.New("FullWeights", new double[] { 100 }));
                var shape = Node.WithProperties("Geometry", shapeId, name + "\0\u0001Geometry", "Shape");
                shape.Children.Add(Node.New("Version", 100));
                shape.Children.AddRange(embedded.Children);
                objects.Add(channel);
                objects.Add(shape);
                Link(channelId, deformer);
                Link(shapeId, channelId);
                mesh.Children.Remove(embedded);
                count++;
            }
        }
        return count;
    }

    private static string PrepareAscii(string path, byte[] bytes, bool importBlendShapes, string outputPath, UnitySkinWeights settings)
    {
        // Latin-1 keeps character offsets identical to byte offsets, including in UTF-8
        // names. Preserve all text outside the weight arrays and removed morph connections.
        string text = Encoding.Latin1.GetString(bytes);
        var deformers = new HashSet<long>();
        var skins = new HashSet<long>();
        var clusters = new Dictionary<long, SkinCluster>();
        var connections = new List<(long Source, long Target, int Start, int End)>();
        var edits = new List<(int Start, int End, string Value)>();
        SkinCluster cluster = null;
        int depth = 0, cursor = 0;
        bool objects = false, links = false;
        while (cursor < text.Length)
        {
            var token = Next(ref cursor);
            if (token.SequenceEqual("{")) { depth++; continue; }
            if (token.SequenceEqual("}"))
            {
                if (--depth < 2) cluster = null;
                continue;
            }
            if (depth == 0 && !token.SequenceEqual(":"))
            {
                objects = token.SequenceEqual("Objects");
                links = token.SequenceEqual("Connections");
            }
            if (depth == 2 && cluster != null)
            {
                if (token.SequenceEqual("Indexes"))
                    cluster.Indices = ReadArray<int>(ref cursor, out _, out _);
                else if (token.SequenceEqual("Weights"))
                {
                    cluster.Weights = ReadArray<double>(ref cursor, out int first, out int last);
                    cluster.Write = values => edits.Add((first, last,
                        string.Join(",", values.Select(w => w.ToString("R", CultureInfo.InvariantCulture)))));
                }
            }
            if (depth != 1) continue;
            int start = cursor - token.Length, end = cursor;
            if (objects && token.SequenceEqual("Deformer") && Next(ref end).SequenceEqual(":"))
            {
                var id = Next(ref end);
                if (!Next(ref end).SequenceEqual(",")) continue;
                Next(ref end); // Object name.
                if (!Next(ref end).SequenceEqual(",") ||
                    !long.TryParse(id, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long deformerId)) continue;
                var kind = Next(ref end);
                if (!importBlendShapes && kind.SequenceEqual("\"BlendShape\"")) deformers.Add(deformerId);
                if (settings != null && kind.SequenceEqual("\"Skin\"")) skins.Add(deformerId);
                if (settings != null && kind.SequenceEqual("\"Cluster\"")) clusters.Add(deformerId, cluster = new());
            }
            if (links && token.SequenceEqual("C") && Next(ref end).SequenceEqual(":") &&
                Next(ref end).SequenceEqual("\"OO\"") && Next(ref end).SequenceEqual(","))
            {
                var source = Next(ref end);
                if (!Next(ref end).SequenceEqual(",")) continue;
                var target = Next(ref end);
                if (long.TryParse(source, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long sourceId) &&
                    long.TryParse(target, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long targetId))
                    connections.Add((sourceId, targetId, start, end));
            }
        }
        if (settings != null) FilterSkinWeights(settings, clusters, skins, connections.Select(c => (c.Source, c.Target)));
        foreach (var connection in connections)
            if (deformers.Contains(connection.Source))
                edits.Add((connection.Start, connection.End, ""));
        if (edits.Count == 0) return path;
        string output = outputPath ?? Path.ChangeExtension(path, importBlendShapes ? ".skin-weights.fbx" : ".no-morphs.fbx");
        using var writer = new StreamWriter(output, false, Encoding.Latin1);
        int copied = 0;
        foreach (var edit in edits.OrderBy(e => e.Start))
        {
            writer.Write(text.AsSpan(copied, edit.Start - copied));
            writer.Write(edit.Value);
            copied = edit.End;
        }
        writer.Write(text.AsSpan(copied));
        return output;

        T[] ReadArray<T>(ref int pos, out int first, out int last) where T : ISpanParsable<T>
        {
            if (!Next(ref pos).SequenceEqual(":")) throw new InvalidDataException("Expected FBX skin array.");
            var token = Next(ref pos);
            bool bracketed = token.StartsWith("*");
            if (bracketed)
            {
                if (!Next(ref pos).SequenceEqual("{") || !Next(ref pos).SequenceEqual("a") || !Next(ref pos).SequenceEqual(":"))
                    throw new InvalidDataException("Expected FBX skin array data.");
                token = Next(ref pos);
            }
            first = last = pos - token.Length;
            var values = new List<T>();
            while (T.TryParse(token, CultureInfo.InvariantCulture, out var value))
            {
                values.Add(value);
                last = pos;
                token = Next(ref pos);
                if (!token.SequenceEqual(",")) break;
                token = Next(ref pos);
            }
            if (bracketed && !token.SequenceEqual("}")) throw new InvalidDataException("Invalid FBX skin array.");
            if (!bracketed) pos = last;
            return values.ToArray();
        }

        ReadOnlySpan<char> Next(ref int i)
        {
            while (i < text.Length)
            {
                if (char.IsWhiteSpace(text[i])) { i++; continue; }
                if (text[i] != ';') break;
                while (i < text.Length && text[i] != '\n' && text[i] != '\r') i++;
            }
            int start = i;
            if (i < text.Length)
            {
                char first = text[i++];
                if (first == '"')
                {
                    while (i < text.Length && text[i++] != '"') { }
                }
                else if (first is not (':' or ',' or '{' or '}'))
                    while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not (':' or ',' or '{' or '}' or ';' or '"')) i++;
            }
            return text.AsSpan(start, i - start);
        }
    }
    private static T[] Array<T>(Node n, string name) => n.Children.FirstOrDefault(c => c.Name == name)?.Values.FirstOrDefault() as T[];
    private static bool HasMorphSeam(Node shape, int[][] groups, int vertexCount)
    {
        var indices = Array<int>(shape, "Indexes");
        if (indices == null) return false;
        foreach (string attribute in new[] { "Vertices", "Normals" })
        {
            var values = Array<double>(shape, attribute);
            if (values == null) continue;
            if (values.Length != indices.Length * 3 || indices.Any(i => i < 0 || i >= vertexCount))
                throw new InvalidDataException("Invalid FBX morph vertex array.");
            var deltas = indices.Select((index, i) => (index, value: ((float)values[i * 3], (float)values[i * 3 + 1], (float)values[i * 3 + 2])))
                .ToDictionary(p => p.index, p => p.value);
            if (groups.Any(group => group.Skip(1).Any(i => deltas.GetValueOrDefault(i) != deltas.GetValueOrDefault(group[0])))) return true;
        }
        return false;
    }

    // Keep original property bytes (including compressed/unknown arrays) verbatim.
    // Only node offsets and the new color layer are serialized again.
    private sealed class Node
    {
        public string Name;
        public byte[] Properties;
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

    private sealed class Document
    {
        private readonly byte[] _bytes;
        private readonly bool _wide;
        private readonly bool _readMeshData;
        private readonly long _footer;
        public List<Node> Roots = new();
        private int HeaderSize => _wide ? 25 : 13;
        public Document(byte[] bytes, bool readMeshData)
        {
            _readMeshData = readMeshData;
            _bytes = bytes; _wide = BitConverter.ToInt32(bytes, 23) >= 7500;
            using var reader = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
            reader.BaseStream.Position = 27;
            while (true)
            {
                long start = reader.BaseStream.Position;
                var node = ReadNode(reader);
                if (node == null) { _footer = start; break; }
                Roots.Add(node);
            }
        }
        private Node ReadNode(BinaryReader reader)
        {
            long end = _wide ? checked((long)reader.ReadUInt64()) : reader.ReadUInt32();
            long count = _wide ? checked((long)reader.ReadUInt64()) : reader.ReadUInt32();
            long length = _wide ? checked((long)reader.ReadUInt64()) : reader.ReadUInt32();
            byte nameLength = reader.ReadByte();
            if (end == 0) return null;
            if (end > _bytes.Length || end <= reader.BaseStream.Position || count > int.MaxValue || length > int.MaxValue)
                throw new InvalidDataException("Invalid FBX node bounds.");
            string name = Encoding.UTF8.GetString(reader.ReadBytes(nameLength));
            byte[] raw = reader.ReadBytes((int)length);
            // Disconnecting morphs needs only object IDs and links. Preserve the
            // original property bytes without inflating vertex and shape arrays.
            var values = _readMeshData || name is "Geometry" or "Deformer" or "C" ? new object[(int)count] : [];
            using (var props = new BinaryReader(new MemoryStream(raw), Encoding.UTF8))
                for (int i = 0; i < values.Length; i++) values[i] = ReadProperty(props, raw, name);
            var node = new Node { Name = name, Properties = raw, PropertyCount = (int)count, Values = values };
            while (reader.BaseStream.Position < end)
            {
                if (end - reader.BaseStream.Position < HeaderSize) throw new InvalidDataException("Truncated FBX child node.");
                var child = ReadNode(reader);
                if (child == null) { node.Terminator = true; break; }
                node.Children.Add(child);
            }
            if (reader.BaseStream.Position != end) throw new InvalidDataException("Invalid FBX node end.");
            return node;
        }
        private static object ReadProperty(BinaryReader r, byte[] properties, string nodeName)
        {
            char type = (char)r.ReadByte();
            switch (type)
            {
                case 'Y': return r.ReadInt16(); case 'C': return r.ReadBoolean(); case 'I': return r.ReadInt32();
                case 'F': return r.ReadSingle(); case 'D': return r.ReadDouble(); case 'L': return r.ReadInt64();
                case 'S': return Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
                case 'R': return r.ReadBytes(r.ReadInt32());
                case 'd': case 'i': case 'f': case 'l': case 'b': case 'c':
                    int count = r.ReadInt32(), encoding = r.ReadInt32(), length = r.ReadInt32();
                    long start = r.BaseStream.Position;
                    if (count < 0 || length < 0 || length > properties.Length - start)
                        throw new InvalidDataException("Invalid FBX array bounds.");
                    var stored = properties.AsSpan((int)start, length);
                    r.BaseStream.Position = start + length;
                    return type switch
                    {
                        'd' => FbxNumericArray.Decode<double>(stored, count, encoding),
                        'f' when nodeName is "Vertices" or "Normals" =>
                            System.Array.ConvertAll(FbxNumericArray.Decode<float>(stored, count, encoding), value => (double)value),
                        'i' => FbxNumericArray.Decode<int>(stored, count, encoding),
                        _ => null,
                    };
                default: throw new InvalidDataException($"Unknown FBX property {type}.");
            }
        }
        public void Save(string path)
        {
            using var stream = File.Create(path); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(_bytes, 0, 27);
            foreach (var node in Roots) WriteNode(writer, node);
            writer.Write(_bytes, (int)_footer, _bytes.Length - (int)_footer);
        }
        private void WriteNode(BinaryWriter writer, Node node)
        {
            long start = writer.BaseStream.Position;
            writer.Write(new byte[HeaderSize]); byte[] name = Encoding.UTF8.GetBytes(node.Name);
            writer.Write(name); writer.Write(node.Properties);
            foreach (var child in node.Children) WriteNode(writer, child);
            if (node.Terminator || node.Children.Count > 0) writer.Write(new byte[HeaderSize]);
            long end = writer.BaseStream.Position; writer.BaseStream.Position = start;
            if (_wide) { writer.Write((ulong)end); writer.Write((ulong)node.PropertyCount); writer.Write((ulong)node.Properties.Length); }
            else { writer.Write(checked((uint)end)); writer.Write((uint)node.PropertyCount); writer.Write((uint)node.Properties.Length); }
            writer.Write(checked((byte)name.Length)); writer.BaseStream.Position = end;
        }
    }
}
