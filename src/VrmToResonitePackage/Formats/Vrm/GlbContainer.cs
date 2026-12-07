using System.Text;
using System.Text.Json.Nodes;

namespace VrmToResonitePackage.Vrm;

/// <summary>Locates GLB chunks without loading the binary payload during metadata reads.</summary>
internal sealed class GlbContainer
{
    private const uint Magic = 0x46546C67, Version = 2;
    private const uint JsonType = 0x4E4F534A, BinaryType = 0x004E4942;

    internal readonly record struct Chunk(uint Type, long Offset, uint Length);
    private readonly List<Chunk> _chunks = new();
    public Chunk Json { get; }
    private Chunk? Binary { get; }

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

    public GlbEmbeddedBuffer? GetEmbeddedBuffer(JsonNode root)
    {
        if (Binary is not { } bin || root?["buffers"] is not JsonArray { Count: > 0 } buffers ||
            buffers[0] is not JsonObject buffer || buffer.ContainsKey("uri"))
            return null;
        long length = buffer["byteLength"]?.GetValue<long>() ?? -1;
        if (length < 0 || length > bin.Length)
            throw new InvalidDataException("埋め込みバッファの宣言長がBINチャンクの範囲外です。");
        return new GlbEmbeddedBuffer(bin.Offset, length, bin.Length);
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

/// <summary>Views address the declared bytes of buffer zero. New data follows the entire BIN chunk, including padding.</summary>
internal readonly record struct GlbEmbeddedBuffer(long FileOffset, long DeclaredLength, uint ChunkLength)
{
    public int AppendedOffset(long position) => checked((int)(ChunkLength + position));

    // Appending a new view increases buffers[0].byteLength. Check the original references
    // first, including views that are carried over without reading their contents.
    public void ValidateSourceViews(JsonNode root)
    {
        if (root["bufferViews"] is not JsonArray views) return;
        foreach (var view in views)
            if (view?["buffer"]?.GetValue<int>() == 0) LocateView(view);

        if (root["accessors"] is not JsonArray accessors) return;
        foreach (var accessor in accessors)
        {
            if (accessor?["sparse"] is not JsonObject sparse) continue;
            var indices = sparse["indices"];
            int index = indices?["bufferView"]?.GetValue<int>() ?? -1;
            if ((uint)index >= views.Count) throw new InvalidDataException("Invalid sparse index bufferView.");
            var view = views[index];
            if (view?["buffer"]?.GetValue<int>() != 0) continue;
            long offset = indices["byteOffset"]?.GetValue<long>() ?? 0;
            int count = sparse["count"].GetValue<int>();
            int size = IndexSize(indices["componentType"].GetValue<int>());
            if (count < 0 || count > accessor["count"].GetValue<int>() || offset < 0 ||
                offset > view["byteLength"].GetValue<int>() - (long)count * size)
                throw new InvalidDataException("Sparse indices exceed their source bufferView.");
        }
    }

    internal static int IndexSize(int type) => type switch
    {
        5121 => 1, 5123 => 2, 5125 => 4,
        _ => throw new InvalidDataException($"Invalid glTF index component type {type}.")
    };

    public (long Offset, int Length) LocateView(JsonNode view)
    {
        if (view?["buffer"]?.GetValue<int>() != 0)
            throw new InvalidDataException("bufferViewが埋め込みバッファを参照していません。");
        long start = view["byteOffset"]?.GetValue<long>() ?? 0;
        int length = view["byteLength"]?.GetValue<int>() ?? -1;
        if (start < 0 || length < 0 || start > DeclaredLength - length)
            throw new InvalidDataException("bufferViewが埋め込みバッファの宣言範囲外を指しています。");
        return (FileOffset + start, length);
    }

    public ReadOnlySpan<byte> ReadView(byte[] file, JsonNode view)
    {
        var (offset, length) = LocateView(view);
        return file.AsSpan(checked((int)offset), length);
    }
}
