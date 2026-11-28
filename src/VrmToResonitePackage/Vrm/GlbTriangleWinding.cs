using System.Buffers.Binary;
using System.Text.Json.Nodes;

namespace VrmToResonitePackage.Vrm;

internal static class GlbTriangleWinding
{
    private const int Triangles = 4, TriangleStrip = 5, TriangleFan = 6;

    // A reflection reverses the front face of every triangle. Emit a separate index
    // accessor so lines, other primitive modes and aliased buffer views keep their order.
    internal static void Reverse(JsonNode root, ReadOnlySpan<byte> bin, MemoryStream appended)
    {
        if (root["meshes"] is not JsonArray meshes || root["accessors"] is not JsonArray accessors) return;
        var views = (root["bufferViews"] ??= new JsonArray()).AsArray();
        var rewritten = new Dictionary<(int Source, int Mode, int Count), int>();
        foreach (var primitives in meshes.Select(mesh => mesh?["primitives"]).OfType<JsonArray>())
        foreach (var primitive in primitives.OfType<JsonObject>())
        {
            int mode = primitive["mode"]?.GetValue<int>() ?? Triangles;
            if (mode is not (Triangles or TriangleStrip or TriangleFan)) continue;
            if (primitive["attributes"]?["POSITION"] is not JsonValue position) continue;
            int source = primitive["indices"]?.GetValue<int>() ?? -1;
            JsonNode accessor = source >= 0 ? accessors[source] : null;
            int count = (accessor ?? accessors[position.GetValue<int>()])["count"].GetValue<int>();
            if (count < 3) continue;

            var key = (source, mode, count);
            if (!rewritten.TryGetValue(key, out int replacement))
            {
                int type = accessor?["componentType"]?.GetValue<int>() ??
                    (count <= byte.MaxValue ? 5121 : count <= ushort.MaxValue ? 5123 : 5125);
                int size = IndexSize(type);
                ReadOnlySpan<byte> indices = Indices(accessor, count, size, views, bin);
                int triangles = mode == Triangles ? count / 3 : count - 2;
                int offset = checked(bin.Length + (int)appended.Length);
                for (int face = 0; face < triangles; face++)
                {
                    // Strip triangles alternate winding, fan triangles share vertex zero.
                    var (a, b, c) = mode switch
                    {
                        Triangles => (3 * face, 3 * face + 1, 3 * face + 2),
                        TriangleStrip when (face & 1) != 0 => (face + 1, face, face + 2),
                        TriangleStrip => (face, face + 1, face + 2),
                        _ => (0, face + 1, face + 2)
                    };
                    appended.Write(indices.Slice(a * size, size));
                    appended.Write(indices.Slice(c * size, size));
                    appended.Write(indices.Slice(b * size, size));
                }
                views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = offset,
                    ["byteLength"] = checked(triangles * 3 * size), ["target"] = 34963 });
                while ((appended.Length & 3) != 0) appended.WriteByte(0);
                replacement = accessors.Count;
                accessors.Add(new JsonObject { ["bufferView"] = views.Count - 1, ["componentType"] = type,
                    ["type"] = "SCALAR", ["count"] = checked(triangles * 3) });
                rewritten.Add(key, replacement);
            }
            primitive["indices"] = replacement;
            primitive["mode"] = Triangles;
        }
    }

    private static int IndexSize(int type) => type switch
    {
        5121 => 1, 5123 => 2, 5125 => 4,
        _ => throw new InvalidDataException($"Invalid glTF index component type {type}.")
    };

    private static ReadOnlySpan<byte> Indices(JsonNode accessor, int count, int size, JsonArray views, ReadOnlySpan<byte> bin)
    {
        int length = checked(count * size);
        if (accessor == null)
        {
            var sequential = new byte[length];
            for (int i = 0; i < count; i++)
            {
                if (size == 1) sequential[i] = (byte)i;
                else if (size == 2) BinaryPrimitives.WriteUInt16LittleEndian(sequential.AsSpan(i * size), (ushort)i);
                else BinaryPrimitives.WriteUInt32LittleEndian(sequential.AsSpan(i * size), (uint)i);
            }
            return sequential;
        }
        if (accessor["type"]?.GetValue<string>() != "SCALAR")
            throw new InvalidDataException("Expected a scalar glTF index accessor.");
        ReadOnlySpan<byte> values = accessor["bufferView"] == null ? [] : View(accessor, length, views, bin);
        if (accessor["sparse"] is not JsonObject sparse) return values.IsEmpty ? new byte[length] : values;

        var expanded = values.IsEmpty ? new byte[length] : values.ToArray();
        int replacements = sparse["count"].GetValue<int>();
        int slotSize = IndexSize(sparse["indices"]["componentType"].GetValue<int>());
        var slots = View(sparse["indices"], checked(replacements * slotSize), views, bin);
        var overrides = View(sparse["values"], checked(replacements * size), views, bin);
        for (int i = 0; i < replacements; i++)
        {
            var entry = slots[(i * slotSize)..];
            int slot = slotSize switch { 1 => entry[0], 2 => BinaryPrimitives.ReadUInt16LittleEndian(entry),
                _ => checked((int)BinaryPrimitives.ReadUInt32LittleEndian(entry)) };
            overrides.Slice(i * size, size).CopyTo(expanded.AsSpan(checked(slot * size), size));
        }
        return expanded;
    }

    private static ReadOnlySpan<byte> View(JsonNode storage, int length, JsonArray views, ReadOnlySpan<byte> bin)
    {
        var view = views[storage["bufferView"].GetValue<int>()];
        if (view["buffer"].GetValue<int>() != 0)
            throw new InvalidDataException("VRM triangle indices must be in the embedded GLB buffer.");
        return bin.Slice(view["byteOffset"]?.GetValue<int>() ?? 0, view["byteLength"].GetValue<int>())
            .Slice(storage["byteOffset"]?.GetValue<int>() ?? 0, length);
    }
}
