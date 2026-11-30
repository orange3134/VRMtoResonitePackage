using System.Text.Json.Nodes;

internal static class VrmOrientationChecks
{
    public static void Run(string artifacts)
    {
        var root = JsonNode.Parse("""
            {"asset":{"version":"2.0"},"extensions":{"VRMC_vrm":{"humanoid":{"humanBones":{
                "leftUpperLeg":{"node":1},"rightUpperLeg":{"node":2}}}}},
             "scenes":[{"nodes":[0,2,3]}],"nodes":[{"children":[1]},{"translation":[-1,0,0]},
                {"translation":[1,0,0]},{"mesh":0}],
             "buffers":[{"byteLength":104}],"bufferViews":[{"buffer":0,"byteLength":72},
                {"buffer":0,"byteOffset":72,"byteLength":6},{"buffer":0,"byteOffset":80,"byteLength":8},
                {"buffer":0,"byteOffset":88,"byteLength":3},{"buffer":0,"byteOffset":92,"byteLength":12}],
             "accessors":[{"bufferView":0,"type":"VEC3","componentType":5126,"count":6,"min":[0,0,0],"max":[2,1,0]},
                {"bufferView":1,"type":"SCALAR","componentType":5121,"count":6},
                {"bufferView":2,"type":"SCALAR","componentType":5123,"count":4},
                {"type":"SCALAR","componentType":5125,"count":3,"sparse":{"count":3,
                  "indices":{"bufferView":3,"componentType":5121},"values":{"bufferView":4}}}],
             "meshes":[{"primitives":[{"attributes":{"POSITION":0}},
                {"attributes":{"POSITION":0},"indices":1},{"attributes":{"POSITION":0},"indices":1,"mode":1},
                {"attributes":{"POSITION":0},"indices":2,"mode":5},{"attributes":{"POSITION":0},"indices":2,"mode":6},
                {"attributes":{"POSITION":0},"indices":3}]}]}
            """);
        byte[] binary = new byte[104];
        float[] vertices = [0,0,0, 1,0,0, 0,1,0, 1,1,0, 1,0,0, 2,1,0];
        Buffer.BlockCopy(vertices, 0, binary, 0, 72);
        new byte[] {0,1,2,2,1,3}.CopyTo(binary, 72);
        Buffer.BlockCopy(new ushort[] {0,1,2,3}, 0, binary, 80, 8);
        new byte[] {0,1,2}.CopyTo(binary, 88);
        Buffer.BlockCopy(new uint[] {0,2,1}, 0, binary, 92, 12);
        foreach (var primitive in root["meshes"][0]["primitives"].AsArray())
            primitive["targets"] = JsonNode.Parse("""[{"POSITION":0}]""");
        var (output, data, _, mirrored) = VrmStorageChecks.Preprocess(Path.Combine(artifacts, "winding.vrm"), root, binary);
        if (!mirrored) throw new Exception("Expected X reflection for separated legs");
        int[][] expected = [[0,2,1,3,5,4], [0,2,1,2,3,1], [0,1,2,2,1,3], [0,2,1,2,3,1], [0,2,1,0,3,2], [0,1,2]];
        var primitives = output["meshes"][0]["primitives"].AsArray();
        var guard = output["accessors"][primitives[0]["attributes"]["TEXCOORD_0"].GetValue<int>()];
        int guardStart = output["bufferViews"][guard["bufferView"].GetValue<int>()]["byteOffset"].GetValue<int>();
        if (output["buffers"][0]["byteLength"].GetValue<int>() != data.Length ||
            Enumerable.Range(0, 6).Any(i => BitConverter.ToSingle(data, guardStart + i * 8) != i))
            throw new Exception("Rewritten indices overlap the morph vertex guard or exceed the declared buffer");
        for (int i = 0; i < expected.Length; i++)
        {
            var primitive = primitives[i];
            if ((primitive["mode"]?.GetValue<int>() ?? 4) != (i == 2 ? 1 : 4) || primitive["indices"] == null)
                throw new Exception($"Incorrect reflected primitive mode or missing indices at {i}");
            var accessor = output["accessors"][primitive["indices"].GetValue<int>()];
            var view = output["bufferViews"][accessor["bufferView"].GetValue<int>()];
            int start = (view["byteOffset"]?.GetValue<int>() ?? 0) + (accessor["byteOffset"]?.GetValue<int>() ?? 0);
            int Read(int n) => accessor["componentType"].GetValue<int>() switch
            {
                5121 => data[start + n], 5123 => BitConverter.ToUInt16(data, start + 2*n),
                5125 => checked((int)BitConverter.ToUInt32(data, start + 4*n)), _ => throw new Exception()
            };
            if (!Enumerable.Range(0, accessor["count"].GetValue<int>()).Select(Read).SequenceEqual(expected[i]))
                throw new Exception($"Incorrect winding or shared line indices at primitive {i}");
        }

        // These two skeletons encode the same rest positions with matrix and TRS respectively.
        root["nodes"][0]["translation"] = JsonNode.Parse("[-2,0,0]");
        root["nodes"][0]["scale"] = JsonNode.Parse("[4,1,1]");
        root["nodes"][1]["translation"] = JsonNode.Parse("[1,0,0]");
        CheckMirror(false, "scaled-parent");
        root["nodes"][0] = JsonNode.Parse("""{"children":[1],"matrix":[4,0,0,0,0,1,0,0,0,0,1,0,-2,0,0,1]}""");
        CheckMirror(false, "matrix-parent");
        root["nodes"][0]["matrix"][12] = -4;
        CheckMirror(true, "translated-matrix");
        root["nodes"][0]["matrix"][12] = -3; // Both upper legs are at x=1.
        root["nodes"].AsArray().Add(JsonNode.Parse("""{"translation":[-0.1,0,0]}"""));
        root["nodes"].AsArray().Add(JsonNode.Parse("""{"translation":[0.1,0,0]}"""));
        root["nodes"][1]["children"] = new JsonArray(4);
        root["nodes"][2]["children"] = new JsonArray(5);
        root["extensions"]["VRMC_vrm"]["humanoid"]["humanBones"]["leftFoot"] = JsonNode.Parse("""{"node":4}""");
        root["extensions"]["VRMC_vrm"]["humanoid"]["humanBones"]["rightFoot"] = JsonNode.Parse("""{"node":5}""");
        CheckMirror(true, "feet-with-coincident-upper-legs");

        void CheckMirror(bool expectedMirror, string name)
        {
            var result = VrmStorageChecks.Preprocess(Path.Combine(artifacts, name + ".vrm"), root, binary);
            if (result.Mirrored != expectedMirror)
                throw new Exception("Incorrect VRM1 handedness for " + name);
        }
        Console.WriteLine("PASS: VRM1 reflection follows world-space legs and preserves primitive front faces");
    }
}
