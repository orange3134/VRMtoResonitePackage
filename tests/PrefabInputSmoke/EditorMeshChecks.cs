using Elements.Assets;
using Elements.Core;
using VrmToResonitePackage;

internal static class EditorMeshChecks
{
    public static void Run()
    {
        using var input = new MemoryStream();
        using var writer = new BinaryWriter(input);
        writer.Write(3);
        foreach (var value in new[] { 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f }) writer.Write(value);
        writer.Write(true);
        for (int i = 0; i < 3; i++) Vector(0, 0, 1);
        writer.Write(true);
        for (int i = 0; i < 3; i++) { Vector(1, 0, 0); writer.Write(-1f); }
        writer.Write(true);
        for (int i = 0; i < 3; i++) { Vector(1, 0, .5f); writer.Write(.75f); }
        writer.Write((byte)2);
        for (int i = 0; i < 3; i++) { writer.Write(.2f); writer.Write(.8f); }
        writer.Write((byte)0);
        writer.Write((byte)3);
        for (int i = 0; i < 3; i++) Vector(.25f, .5f, 1f);
        writer.Write(new byte[5]);
        writer.Write(1);
        writer.Write(3);
        long triangle = input.Position;
        writer.Write(2); writer.Write(1); writer.Write(0);
        writer.Write(1);
        for (int i = 0; i < 16; i++) writer.Write(i % 5 == 0 ? 1f : i == 3 ? .125f : 0f);
        for (int i = 0; i < 12; i++) { writer.Write(0); writer.Write(i % 4 == 0 ? 1f : 0f); }
        writer.Write(1);
        writer.Write("笑顔");
        writer.Write(2);
        foreach (var weight in new[] { 50f, 100f })
        {
            writer.Write(weight);
            writer.Write(1);
            writer.Write(2);
            Vector(0, .2f, 0); Vector(.3f, 0, 0); Vector(0, 0, .4f);
        }

        using var reader = new BinaryReader(input);
        input.Position = 0;
        var source = EditorMeshes.ReadMesh(reader);
        string path = Path.Combine(".tmp_verify", Guid.NewGuid().ToString("N") + ".meshx");
        Directory.CreateDirectory(".tmp_verify");
        MeshAssetWriter.SaveToFile(source, path);
        var mesh = new MeshX(path);
        if (input.Position != input.Length || mesh.VertexCount != 3 ||
            mesh.RawPositions[1] != new float3(1, 0, 0) || mesh.RawUV0s[1] != new float2(.2f, .8f) ||
            mesh.GetRawUVs_3D(2)[0] != new float3(.25f, .5f, 1) ||
            mesh.RawColors[2].a != .75f || mesh.RawTangents[0].w != -1 ||
            !mesh.GetSubmesh(0).RawIndicies.Take(3).SequenceEqual(new[] { 2, 1, 0 }) ||
            mesh.GetBone(0).BindPose.m03 != .125f || mesh.RawBoneBindings[1].weight0 != 1)
            throw new Exception("Editor mesh attributes changed after saving.");
        var frames = mesh.GetBlendShape("笑顔").Frames.ToArray();
        if (frames.Length != 2 || frames[0].Weight != .5f || frames[1].Weight != 1 ||
            frames[0].GetPositionDelta(1) != float3.Zero || frames[1].GetPositionDelta(2).y != .2f ||
            frames[1].GetNormalDelta(2).x != .3f || frames[1].GetTangentDelta(2).z != .4f)
            throw new Exception("Editor blendshape frames changed after saving.");
        input.Position = triangle;
        writer.Write(3);
        input.Position = 0;
        try
        {
            EditorMeshes.ReadMesh(reader);
            throw new Exception("Accepted triangle referencing a missing vertex.");
        }
        catch (InvalidDataException) { }
        Console.WriteLine("PASS: Unity editor mesh streams, skin, sparse blendshapes and invalid indices");

        void Vector(float x, float y, float z) { writer.Write(x); writer.Write(y); writer.Write(z); }
    }
}
