using System.Buffers.Binary;
using System.Text.Json.Nodes;

namespace VrmToResonitePackage.Vrm;

internal static class GlbMorphTargets
{
    public static bool NormalizeLayout(JsonNode root)
    {
        if (root["meshes"] is not JsonArray meshes) return false;
        bool changed = false;
        foreach (var mesh in meshes.OfType<JsonObject>())
        {
            var names = VrmParser.GetMeshTargetNames(mesh);
            if (mesh["primitives"] is JsonArray primitives)
            {
                foreach (var targets in primitives.Select(p => p?["targets"]).OfType<JsonArray>())
                {
                    while (targets.Count > names.Count)
                    {
                        targets.RemoveAt(targets.Count - 1);
                        changed = true;
                    }
                }
            }

            var existing = (mesh["extras"] as JsonObject)?["targetNames"] as JsonArray;
            if (names.SequenceEqual(existing?.Select(n => n?.GetValue<string>()) ?? [])) continue;
            if (mesh["extras"] is not JsonObject extras)
                mesh["extras"] = extras = new JsonObject();
            var array = new JsonArray();
            foreach (string name in names) array.Add(name);
            extras["targetNames"] = array;
            changed = true;
        }
        return changed;
    }

    // Assimp's JoinIdenticalVertices and FindInstances both ignore morph deltas.
    // Distinguish rest-pose vertices within and across primitives using an unused UV channel.
    public static void AddVertexGuardChannel(JsonNode root, GlbEmbeddedBuffer embedded, MemoryStream appended)
    {
        if (root["meshes"] is not JsonArray meshes || root["accessors"] is not JsonArray accessors ||
            root["bufferViews"] is not JsonArray views) return;

        int primitiveId = 0;
        foreach (var primitives in meshes.Select(m => m?["primitives"]).OfType<JsonArray>())
        foreach (var primitive in primitives.OfType<JsonObject>())
        {
            if (primitive["targets"] is not JsonArray { Count: > 0 } ||
                primitive["attributes"] is not JsonObject attributes || attributes["POSITION"] is not JsonValue position)
                continue;
            int count = accessors[position.GetValue<int>()]?["count"]?.GetValue<int>() ?? 0;
            if (count <= 0) continue;

            int offset = embedded.AppendedOffset(appended.Length);
            int length = checked(count * 2 * sizeof(float));
            int start = checked((int)appended.Length);
            appended.SetLength(checked(start + length));
            var bytes = appended.GetBuffer().AsSpan(start, length);
            for (int v = 0; v < count; v++)
            {
                BinaryPrimitives.WriteSingleLittleEndian(bytes[(v * 8)..], v);
                BinaryPrimitives.WriteSingleLittleEndian(bytes[(v * 8 + 4)..], primitiveId);
            }
            appended.Position = appended.Length;
            primitiveId++;

            int channel = 0;
            while (attributes[$"TEXCOORD_{channel}"] != null) channel++;
            attributes[$"TEXCOORD_{channel}"] = accessors.Count;
            accessors.Add(new JsonObject { ["bufferView"] = views.Count, ["componentType"] = 5126,
                ["count"] = count, ["type"] = "VEC2" });
            views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = length, ["target"] = 34962 });
        }
    }

    // FrooxEngine decides which morph streams to read from the first primitive it merges.
    // glTF defines an omitted morph attribute as zero displacement from its base attribute.
    public static bool AlignShadingAttributes(JsonNode root, GlbEmbeddedBuffer? embedded, MemoryStream appended)
    {
        if (root["meshes"] is not JsonArray meshes) return false;
        var accessors = root["accessors"] as JsonArray;
        var zerosByCount = new Dictionary<int, int>();
        bool changed = false;
        foreach (var primitives in meshes.Select(m => m?["primitives"]).OfType<JsonArray>())
        {
            if (primitives.Count < 2 || primitives[0]?["targets"] is not JsonArray { Count: > 0 } targets) continue;
            foreach (string semantic in new[] { "NORMAL", "TANGENT" })
            {
                int BaseCount(JsonNode p)
                {
                    int index = p?["attributes"]?[semantic]?.GetValue<int>() ?? -1;
                    return accessors != null && (uint)index < accessors.Count
                        ? accessors[index]?["count"]?.GetValue<int>() ?? 0 : 0;
                }
                for (int i = 0; i < targets.Count; i++)
                {
                    bool HasDelta(JsonNode p) => p["targets"][i]?[semantic] != null;
                    if (primitives.All(HasDelta) || !primitives.Any(HasDelta)) continue;

                    // Without the matching base attribute, a morph stream would be invalid glTF.
                    bool canPad = embedded.HasValue && primitives.All(p => HasDelta(p) ||
                        (p["targets"][i] is JsonObject && BaseCount(p) > 0));
                    foreach (var p in primitives)
                    {
                        if (p["targets"][i] is not JsonObject target) continue;
                        if (!canPad) target.Remove(semantic);
                        else if (!HasDelta(p)) target[semantic] = ZeroAccessor(BaseCount(p));
                    }
                    changed = true;
                }
            }
        }
        return changed;

        int ZeroAccessor(int count)
        {
            if (zerosByCount.TryGetValue(count, out int index)) return index;
            var views = (root["bufferViews"] ??= new JsonArray()).AsArray();
            int length = checked(count * 3 * sizeof(float));
            int offset = embedded.Value.AppendedOffset(appended.Length);
            appended.SetLength(checked(appended.Length + length));
            appended.Position = appended.Length;
            views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = length });
            index = accessors.Count;
            accessors.Add(new JsonObject { ["bufferView"] = views.Count - 1, ["componentType"] = 5126,
                ["type"] = "VEC3", ["count"] = count });
            zerosByCount.Add(count, index);
            return index;
        }
    }
}
