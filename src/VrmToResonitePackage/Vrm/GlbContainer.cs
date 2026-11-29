using System.Text;

namespace VrmToResonitePackage.Vrm;

/// <summary>Locates GLB chunks without loading the binary payload during metadata reads.</summary>
internal sealed class GlbContainer
{
    private const uint Magic = 0x46546C67, Version = 2;
    private const uint JsonType = 0x4E4F534A, BinaryType = 0x004E4942;

    internal readonly record struct Chunk(uint Type, long Offset, uint Length);
    private readonly List<Chunk> _chunks = new();
    public Chunk Json { get; }
    public Chunk? Binary { get; }

    public GlbContainer(Stream stream)
    {
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        if (stream.Length < 12 || reader.ReadUInt32() != Magic || reader.ReadUInt32() != Version)
            throw new InvalidDataException("GLB 2.0 のヘッダーが見つかりません。");
        if (reader.ReadUInt32() != stream.Length)
            throw new InvalidDataException("GLBヘッダーのファイル長が実際のサイズと一致しません。");
        while (stream.Position < stream.Length)
        {
            if (stream.Length - stream.Position < 8)
                throw new InvalidDataException("GLBチャンクのヘッダーが途中で終了しています。");
            uint length = reader.ReadUInt32();
            uint type = reader.ReadUInt32();
            if (length > stream.Length - stream.Position)
                throw new InvalidDataException("GLBチャンクがファイルの範囲外を指しています。");
            var chunk = new Chunk(type, stream.Position, length);
            if (type == JsonType)
            {
                if (Json.Type == JsonType) throw new InvalidDataException("GLBのJSONチャンクが重複しています。");
                Json = chunk;
            }
            else if (type == BinaryType)
            {
                if (Binary.HasValue) throw new InvalidDataException("GLBのBINチャンクが重複しています。");
                Binary = chunk;
            }
            _chunks.Add(chunk);
            stream.Position += length;
        }
        if (Json.Type != JsonType) throw new InvalidDataException("GLBのJSONチャンクが見つかりません。");
    }

    public byte[] ReadJson(Stream stream)
    {
        stream.Position = Json.Offset;
        byte[] bytes = new byte[checked((int)Json.Length)];
        stream.ReadExactly(bytes);
        return bytes;
    }

    public void WriteUpdated(Stream output, byte[] original, byte[] json, MemoryStream appendedBinary)
    {
        int padding = (4 - (json.Length & 3)) & 3;
        using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(Version);
        writer.Write(checked((uint)(original.LongLength - Json.Length + json.Length + padding + appendedBinary.Length)));
        foreach (var chunk in _chunks)
        {
            if (chunk.Type == JsonType)
            {
                writer.Write(checked((uint)json.Length + (uint)padding));
                writer.Write(JsonType);
                writer.Write(json);
                for (int i = 0; i < padding; i++) writer.Write((byte)' ');
            }
            else
            {
                writer.Write(checked((uint)(chunk.Length + (chunk.Type == BinaryType ? appendedBinary.Length : 0))));
                writer.Write(chunk.Type);
                writer.Write(original, checked((int)chunk.Offset), checked((int)chunk.Length));
                if (chunk.Type == BinaryType) appendedBinary.WriteTo(output);
            }
        }
    }
}
