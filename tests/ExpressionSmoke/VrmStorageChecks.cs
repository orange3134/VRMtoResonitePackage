using System.Text;
using System.Text.Json.Nodes;
using VrmToResonitePackage.Vrm;

internal static class VrmStorageChecks
{
    public static void Run(string artifacts)
    {
        CheckImageStorage(artifacts);
        CheckGeometryStorage(artifacts);
        CheckPartialMorphNames(artifacts);
        CheckMixedMorphAttributes(artifacts);
        foreach (bool vrm1 in new[] { false, true })
        {
            var root = JsonNode.Parse("""
                {"asset":{"version":"2.0"},"buffers":[{"byteLength":156}],
                 "nodes":[{"translation":[-1,0,0]},{"translation":[1,0,0]}],
                 "skins":[{"joints":[0],"inverseBindMatrices":0},{"joints":[1],"inverseBindMatrices":0}],
                 "meshes":[{"primitives":[{"mode":0,"attributes":{"POSITION":1,"TANGENT":3},"targets":[{"POSITION":2,"TANGENT":2}]}]}],
                 "accessors":[{"bufferView":0,"type":"MAT4","componentType":5126,"count":1},
                  {"bufferView":1,"type":"VEC3","componentType":5126,"count":2,
                   "sparse":{"count":1,"indices":{"bufferView":2,"componentType":5121},"values":{"bufferView":3}}},
                  {"type":"VEC3","componentType":5126,"count":2,"min":[0,0,0],"max":[0.25,0,0],
                   "sparse":{"count":1,"indices":{"bufferView":2,"componentType":5121},"values":{"bufferView":4,"byteOffset":4}}},
                  {"bufferView":5,"type":"VEC4","componentType":5126,"count":2}],
                 "bufferViews":[{"buffer":0,"byteOffset":0,"byteLength":64},
                  {"buffer":0,"byteOffset":64,"byteLength":28,"byteStride":16},
                  {"buffer":0,"byteOffset":92,"byteLength":1},{"buffer":0,"byteOffset":96,"byteLength":12},
                  {"buffer":0,"byteOffset":108,"byteLength":16},{"buffer":0,"byteOffset":124,"byteLength":32}]}
                """);
            root["extensions"] = JsonNode.Parse(vrm1
                ? """{"VRMC_vrm":{"humanoid":{"humanBones":{"leftUpperLeg":{"node":0},"rightUpperLeg":{"node":1}}}}}"""
                : """{"VRM":{}}""");
            string input = Path.Combine(artifacts, $"storage-{(vrm1 ? 1 : 0)}.vrm");
            var binary = new byte[156];
            foreach (int offset in new[] { 0, 20, 40, 60 }) Put(offset, 1);
            Put(48, 0.75f); Put(64, 2); Put(80, 3); Put(96, 0.5f); Put(112, 0.25f);
            Put(124, 1); Put(136, -1); Put(140, 1); Put(152, 1);
            var targets = root["meshes"][0]["primitives"][0]["targets"][0];
            // A separate accessor can share the sparse replacement bytes with another morph.
            root["accessors"].AsArray().Add(root["accessors"][2].DeepClone());
            targets["NORMAL"] = 4;
            root["meshes"][0]["primitives"][0]["attributes"]["COLOR_0"] = 2;
            root["bufferViews"].AsArray().Add(JsonNode.Parse("""{"buffer":0,"byteOffset":32,"byteLength":32}"""));
            root["accessors"].AsArray().Add(JsonNode.Parse("""{"bufferView":6,"componentType":5126,"type":"VEC4","count":2}"""));
            root["meshes"][0]["primitives"][0]["attributes"]["COLOR_1"] = 5;
            if (vrm1)
                root["accessors"][0]["sparse"] = JsonNode.Parse(
                    """{"count":1,"indices":{"bufferView":2,"componentType":5121},"values":{"bufferView":0}}""");
            var (result, data, baked, mirrored) = Preprocess(input, root, binary);
            var matrices = result["skins"].AsArray().Select(s => result["accessors"][s["inverseBindMatrices"].GetValue<int>()]);
            if (baked == vrm1 || mirrored != vrm1 || matrices.Any(m => Read(m, component: 12) != -0.75f))
                throw new Exception("Shared inverse bind matrix was not mirrored exactly once");
            if (vrm1 && matrices.Any(m => Read(m["sparse"]["values"], component: 12) != -0.75f))
                throw new Exception("Sparse inverse bind matrices must use the same reflection as the base");
            var colors = result["meshes"][0]["primitives"][0]["attributes"]["COLOR_1"];
            if (Read(result["accessors"][colors.GetValue<int>()], element: 1, width: 16) != 0.75f)
                throw new Exception("Mirroring a skin matrix changed a vertex color sharing its storage");
            if (!vrm1)
            {
                root["buffers"].AsArray().Add(JsonNode.Parse("""{"byteLength":64,"uri":"external.bin"}"""));
                root["bufferViews"][0]["buffer"] = 1;
                var external = Preprocess(Path.Combine(artifacts, "external-matrices.vrm"), root, binary);
                if (external.Baked || external.Root["nodes"][0]["translation"][0].GetValue<float>() != -1)
                    throw new Exception("A VRM0 bake must leave the skeleton intact when its matrices are external");
                root["bufferViews"][0]["buffer"] = 0;
                root["buffers"][0]["uri"] = "external.bin";
                var externalZero = Preprocess(Path.Combine(artifacts, "external-zero-matrices.vrm"), root, binary);
                if (externalZero.Baked || !externalZero.Binary.SequenceEqual(binary) ||
                    externalZero.Root["nodes"][0]["translation"][0].GetValue<float>() != -1)
                    throw new Exception("VRM0 must skip the bake when buffer zero has a URI");
            }
            if (vrm1)
            {
                var primitive = result["meshes"][0]["primitives"][0];
                JsonNode Accessor(JsonNode field) => result["accessors"][field.GetValue<int>()];
                var position = Accessor(primitive["attributes"]["POSITION"]);
                var tangent = Accessor(primitive["attributes"]["TANGENT"]);
                var color = Accessor(primitive["attributes"]["COLOR_0"]);
                foreach (var (_, field) in primitive["targets"][0].AsObject())
                {
                    var morph = Accessor(field);
                    if (Read(morph["sparse"]["values"]) != -.25f || morph["min"][0].GetValue<float>() != -.25f)
                        throw new Exception("Aliased sparse morph data or bounds were not mirrored exactly once");
                }
                if (Read(position) != -2 || Read(position, element: 1, width: 12) != -3 ||
                    Read(position["sparse"]["values"]) != -.5f || Read(tangent) != -1 ||
                    Read(tangent, component: 3) != 1 || Read(tangent, 1, 16, 3) != -1 ||
                    Read(color["sparse"]["values"]) != .25f || color["max"][0].GetValue<float>() != .25f)
                    throw new Exception("Unexpected mirrored vertex attributes or modified vertex colors");
            }

            float Read(JsonNode storage, int element = 0, int width = 0, int component = 0)
            {
                var view = result["bufferViews"][storage["bufferView"].GetValue<int>()];
                int start = (view["byteOffset"]?.GetValue<int>() ?? 0) + (storage["byteOffset"]?.GetValue<int>() ?? 0);
                return BitConverter.ToSingle(data, start + element * (view["byteStride"]?.GetValue<int>() ?? width) + component * 4);
            }

            void Put(int offset, float value) => BitConverter.TryWriteBytes(binary.AsSpan(offset), value);
        }
    }

    private static void CheckPartialMorphNames(string artifacts)
    {
        var root = JsonNode.Parse("""
            {"asset":{"version":"2.0"},"extensions":{"VRM":{}},"buffers":[{"byteLength":36}],
             "bufferViews":[{"buffer":0,"byteLength":36}],
             "accessors":[{"bufferView":0,"componentType":5126,"type":"VEC3","count":3}],
             "meshes":[{"extras":{"targetNames":["Blink",""]},"primitives":[
               {"attributes":{"POSITION":0},"targets":[{"POSITION":0},{"POSITION":0},{"POSITION":0}],
                "extras":{"targetNames":["Ignored","Smile"]}},
               {"attributes":{"POSITION":0},"targets":[{"POSITION":0},{"POSITION":0},{"POSITION":0}],
                "extras":{"targetNames":["Other","Later","Frown"]}}]}]}
            """);
        string input = Path.Combine(artifacts, "partial-morph-names.vrm");
        var output = Preprocess(input, root, new byte[36]).Root;
        string[] expected = ["Blink", "Smile", "Frown"];
        if (!VrmParser.Parse(input).MeshTargetNames.Single().SequenceEqual(expected) ||
            !output["meshes"][0]["extras"]["targetNames"].AsArray().Select(n => n.GetValue<string>()).SequenceEqual(expected))
            throw new Exception("Missing mesh morph names must retain the names authored on individual primitives");
    }

    private static void CheckMixedMorphAttributes(string artifacts)
    {
        var root = JsonNode.Parse("""
            {"asset":{"version":"2.0"},"extensions":{"VRM":{}},"scene":0,"scenes":[{"nodes":[0]}],
             "nodes":[{"name":"Face","mesh":0}],"buffers":[{"byteLength":156}],
             "bufferViews":[{"buffer":0,"byteLength":36},{"buffer":0,"byteOffset":36,"byteLength":36},
              {"buffer":0,"byteOffset":72,"byteLength":48},{"buffer":0,"byteOffset":120,"byteLength":36}],
             "accessors":[{"bufferView":0,"componentType":5126,"type":"VEC3","count":3,"min":[0,0,0],"max":[1,1,0]},
              {"bufferView":1,"componentType":5126,"type":"VEC3","count":3},
              {"bufferView":2,"componentType":5126,"type":"VEC4","count":3},
              {"bufferView":3,"componentType":5126,"type":"VEC3","count":3,"min":[0,0.25,0],"max":[0,0.25,0]}],
             "meshes":[{"name":"Face","extras":{"targetNames":["Smile"]},"primitives":[
              {"attributes":{"POSITION":0,"NORMAL":1,"TANGENT":2},"targets":[{"POSITION":3,"NORMAL":3}]},
              {"attributes":{"POSITION":0,"NORMAL":1,"TANGENT":2},"targets":[{"POSITION":3,"TANGENT":3},{"POSITION":3}]}]}]}
            """);
        var bin = new byte[156];
        void Put(int offset, float value) => BitConverter.TryWriteBytes(bin.AsSpan(offset), value);
        Put(12, 1);
        Put(28, 1);
        for (int v = 0; v < 3; v++)
        {
            Put(36 + v * 12 + 8, 1);
            Put(72 + v * 16, 1);
            Put(72 + v * 16 + 12, 1);
            Put(120 + v * 12 + 4, .25f);
        }
        var (result, data, _, _) = Preprocess(Path.Combine(artifacts, "mixed-morph.vrm"), root, bin);
        var primitives = result["meshes"][0]["primitives"];
        var first = primitives[0]["targets"][0];
        var second = primitives[1]["targets"][0];
        if (first["NORMAL"]?.GetValue<int>() != 3 || second["TANGENT"]?.GetValue<int>() != 3 ||
            !data.AsSpan(0, bin.Length).SequenceEqual(bin))
            throw new Exception("Mixed primitives lost authored morph deltas");
        if (primitives[1]["targets"].AsArray().Count != 1)
            throw new Exception("Primitive target counts must match the resolved names");
        float GuardId(JsonNode primitive)
        {
            var guard = result["accessors"][primitive["attributes"]["TEXCOORD_0"].GetValue<int>()];
            var guardView = result["bufferViews"][guard["bufferView"].GetValue<int>()];
            return BitConverter.ToSingle(data, guardView["byteOffset"].GetValue<int>() + sizeof(float));
        }
        if (GuardId(primitives[0]) == GuardId(primitives[1]))
            throw new Exception("Primitives with identical base geometry and different morphs must survive Assimp FindInstances");
        int zeroIndex = first["TANGENT"].GetValue<int>();
        var zero = result["accessors"][zeroIndex];
        var view = result["bufferViews"][zero["bufferView"].GetValue<int>()];
        if (second["NORMAL"].GetValue<int>() != zeroIndex || zero["type"].GetValue<string>() != "VEC3" ||
            zero["componentType"].GetValue<int>() != 5126 || zero["count"].GetValue<int>() != 3 ||
            view["byteLength"].GetValue<int>() != 36 || data.AsSpan(view["byteOffset"].GetValue<int>(), 36).ContainsAnyExcept((byte)0))
            throw new Exception("Absent morph deltas must share a zero vector stream of the correct length");

        root["meshes"][0]["primitives"][0]["attributes"].AsObject().Remove("TANGENT");
        var fallback = Preprocess(Path.Combine(artifacts, "mixed-morph-no-tangents.vrm"), root, bin);
        var targets = fallback.Root["meshes"][0]["primitives"].AsArray().Select(p => p["targets"][0]).ToArray();
        if (targets.Any(t => t["TANGENT"] != null || t["NORMAL"] == null))
            throw new Exception("A missing base tangent should suppress only that target's tangent deltas");
    }

    private static void CheckGeometryStorage(string artifacts)
    {
        var root = JsonNode.Parse("""
            {"asset":{"version":"2.0"},"extensions":{"VRMC_vrm":{"humanoid":{"humanBones":{
              "leftUpperLeg":{"node":0},"rightUpperLeg":{"node":1}}}}},
             "nodes":[{"translation":[-1,0,0]},{"translation":[1,0,0]}],
             "buffers":[{"byteLength":39}],"bufferViews":[{"buffer":0,"byteLength":36},
              {"buffer":0,"byteOffset":36,"byteLength":3}],
             "accessors":[{"bufferView":0,"componentType":5126,"type":"VEC3","count":3},
              {"bufferView":1,"componentType":5121,"type":"SCALAR","count":3}],
             "meshes":[{"primitives":[{"attributes":{"POSITION":0},"targets":[{"POSITION":0}],"indices":1}]}]}
            """);
        string input = Path.Combine(artifacts, "geometry-storage.vrm");
        byte[] bin = new byte[40];
        bin[37] = 1;
        bin[38] = 2;
        var embedded = Preprocess(input, root, bin);
        var firstNewView = embedded.Root["bufferViews"][2];
        if (!embedded.Mirrored || firstNewView["byteOffset"].GetValue<int>() != bin.Length ||
            !embedded.Binary.AsSpan(0, bin.Length).SequenceEqual(bin))
            throw new Exception("Appended geometry must follow the aligned source chunk");

        root["buffers"][0]["byteLength"] = 41;
        ExpectInvalid(() => Preprocess(input, root, bin), "Declared buffer exceeded the source BIN chunk");
        root["buffers"][0]["byteLength"] = 38;
        ExpectInvalid(() => Preprocess(input, root, bin), "Triangle indices included BIN alignment padding");
        root["buffers"][0]["byteLength"] = 39;
        root["bufferViews"][0]["byteOffset"] = 4;
        ExpectInvalid(() => Preprocess(input, root, bin), "Mirrored vertex positions included BIN alignment padding");
        root["bufferViews"][0].AsObject().Remove("byteOffset");

        root["accessors"][0]["sparse"] = JsonNode.Parse(
            """{"count":1,"indices":{"bufferView":2,"componentType":5121},"values":{"bufferView":0}}""");
        root["bufferViews"].AsArray().Add(JsonNode.Parse("""{"buffer":0,"byteOffset":39,"byteLength":1}"""));
        ExpectInvalid(() => Preprocess(input, root, bin), "Appending geometry made an out-of-bounds sparse index valid");
        root["bufferViews"][2]["byteOffset"] = 38;
        root["accessors"][0]["sparse"]["indices"]["byteOffset"] = 1;
        ExpectInvalid(() => Preprocess(input, root, bin), "Sparse index offset exceeded its original view");
        root["accessors"][0].AsObject().Remove("sparse");
        root["bufferViews"].AsArray().RemoveAt(2);

        root["buffers"][0]["uri"] = "external.bin";
        var external = Preprocess(input, root, bin);
        if (external.Mirrored || !external.Binary.SequenceEqual(bin) || external.Root["buffers"][0]["byteLength"].GetValue<int>() != 39 ||
            external.Root["meshes"][0]["primitives"][0]["attributes"]["TEXCOORD_0"] != null)
            throw new Exception("Geometry rewriting used an unrelated BIN chunk for URI-backed buffer zero");
    }

    private static void CheckImageStorage(string artifacts)
    {
        string path = Path.Combine(artifacts, "image-storage.vrm");
        var root = JsonNode.Parse("""
            {"asset":{"version":"2.0"},"extensions":{"VRM":{}},"nodes":[{"name":"Root"}],
             "buffers":[{"byteLength":6},{"byteLength":6,"uri":"external.bin"}],
             "bufferViews":[{"buffer":0,"byteOffset":2,"byteLength":4},{"buffer":1,"byteOffset":2,"byteLength":4}],
             "images":[{"bufferView":0,"mimeType":"image/jpeg"},{"bufferView":1,"mimeType":"image/png"}]}
            """);
        byte[] bin = [0, 1, 2, 3, 4, 5, 0, 0];
        WriteGlb(path, root, bin);
        var (data, extension) = VrmParser.ExtractImage(path, 0);
        if (!data.SequenceEqual(bin[2..6]) || extension != ".jpg")
            throw new Exception("Embedded image bytes or MIME type changed");
        ExpectInvalid(() => VrmParser.ExtractImage(path, 1), "External buffer view used bytes from the embedded buffer");

        // Keep an unknown chunk through a JSON rewrite that moves both following chunks.
        byte[] extraChunk = [4, 0, 0, 0, 84, 69, 83, 84, 7, 8, 9, 10];
        using (var writer = new BinaryWriter(File.OpenWrite(path)))
        {
            writer.BaseStream.Seek(0, SeekOrigin.End);
            writer.Write(extraChunk);
            writer.BaseStream.Position = 8;
            writer.Write(checked((uint)writer.BaseStream.Length));
        }
        string output = Path.ChangeExtension(path, ".glb");
        GlbPreprocessor.CreateImportableGlb(path, output, out _, new Dictionary<int, string> { [0] = "OwnerMarker" });
        if (!File.ReadAllBytes(output).AsSpan().EndsWith(extraChunk) ||
            !VrmParser.ExtractImage(output, 0).data.SequenceEqual(data) || !VrmParser.Parse(output).NodeNames.Contains("OwnerMarker"))
            throw new Exception("Rewriting GLB metadata lost an image, node marker or unknown chunk");

        root["bufferViews"][0]["byteLength"] = 6;
        WriteGlb(path, root, bin);
        ExpectInvalid(() => VrmParser.ExtractImage(path, 0), "Image included bytes from alignment padding");
        using (var stream = File.OpenWrite(path)) stream.SetLength(stream.Length - 1);
        ExpectInvalid(() => VrmParser.Parse(path), "Metadata parser accepted a truncated container");
        ExpectInvalid(() => GlbPreprocessor.CreateImportableGlb(path, output, out _), "Preprocessor accepted a truncated container");
    }

    private static void ExpectInvalid(Action action, string message)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new Exception(message);
    }

    private static void WriteGlb(string input, JsonNode root, byte[] binary)
    {
        byte[] json = Encoding.UTF8.GetBytes(root.ToJsonString());
        int padded = (json.Length + 3) & ~3;
        using (var writer = new BinaryWriter(File.Create(input)))
        {
            writer.Write(0x46546C67); writer.Write(2); writer.Write(28 + padded + binary.Length);
            writer.Write(padded); writer.Write(0x4E4F534A); writer.Write(json);
            for (int i = json.Length; i < padded; i++) writer.Write((byte)' ');
            writer.Write(binary.Length); writer.Write(0x004E4942); writer.Write(binary);
        }
    }

    internal static (JsonNode Root, byte[] Binary, bool Baked, bool Mirrored) Preprocess(string input, JsonNode root, byte[] binary)
    {
        WriteGlb(input, root, binary);
        string output = Path.ChangeExtension(input, ".glb");
        bool baked = GlbPreprocessor.CreateImportableGlb(input, output, out bool mirrored);
        using var stream = File.OpenRead(output);
        var result = JsonNode.Parse(VrmParser.ReadGlbJsonChunk(stream));
        using var reader = new BinaryReader(stream);
        int length = reader.ReadInt32();
        if (reader.ReadUInt32() != 0x004E4942 || length % 4 != 0 || stream.Length - stream.Position != length)
            throw new Exception("Invalid GLB binary chunk");
        return (result, reader.ReadBytes(length), baked, mirrored);
    }
}
