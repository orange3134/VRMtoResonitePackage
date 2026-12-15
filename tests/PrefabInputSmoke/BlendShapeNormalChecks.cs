using Elements.Assets;
using Elements.Core;
using VrmToResonitePackage.Vrchat;

internal static class BlendShapeNormalChecks
{
    public static void Run()
    {
        string Meta(int mode) => $"ModelImporter:\n  tangentSpace:\n    blendShapeNormalImportMode: {mode}\n    normalCalculationMode: 4\n";
        Require(VrchatBlendShapeNormals.CalculationMode(Meta(1)) == 4 &&
            VrchatBlendShapeNormals.CalculationMode(Meta(0)) == null &&
            VrchatBlendShapeNormals.CalculationMode(Meta(2)) == null &&
            VrchatBlendShapeNormals.CalculationMode("guid: example") == null, "only explicit Calculate requests normal regeneration");
        foreach (int mode in new[] { 0, 1, 2, 3, 4 })
        {
            var mesh = new MeshX { HasNormals = true };
            // A folded helper has zero-area triangles and invalid shading in its rest pose.
            for (int i = 0; i < 4; i++) mesh.AddVertex(float3.Zero);
            mesh.RawNormals[0] = new float3(1, 0, 0);
            mesh.AddVertex(new float3(3, 0, 0)); mesh.AddVertex(new float3(4, 0, 0)); mesh.AddVertex(new float3(3, 1, 0));
            for (int i = 4; i < 7; i++) mesh.RawNormals[i] = new float3(0, 1, 0); // authored custom normals
            var triangles = mesh.AddSubmesh<TriangleSubmesh>();
            triangles.AddTriangle(0, 1, 2); triangles.AddTriangle(0, 2, 3); triangles.AddTriangle(4, 5, 6);
            var open = mesh.AddDenseBlendShape("Open helper").AddFrame(1);
            open.RawPositions[1] = new float3(1, 0, 0);
            open.RawPositions[2] = new float3(1, 1, 0);
            open.RawPositions[3] = new float3(0, 1, 0);
            var other = mesh.AddDenseBlendShape("Unrelated expression"); other.HasNormals = true;
            var otherFrame = other.AddFrame(1); otherFrame.RawPositions[4] = new float3(0, 0, .1f);
            var empty = mesh.AddDenseBlendShape("Empty").AddFrame(1);
            var basePositions = mesh.RawPositions.Take(mesh.VertexCount).ToArray();
            var baseNormals = mesh.RawNormals.Take(mesh.VertexCount).ToArray();
            var deltas = open.RawPositions.Take(mesh.VertexCount).ToArray();
            if (mode == 4)
            {
                var sparse = new MeshX(mesh);
                for (int i = 0; i < 128; i++) sparse.AddVertex(float3.Zero);
                sparse.ConvertBlendShapesToSparseIfEfficient();
                Require(sparse.GetBlendShape(0) is SparseBlendShape, "fixture uses sparse morphs");
                Require(VrchatBlendShapeNormals.Recalculate(sparse, mode) == 2, "sparse morphs processed");
                var frame = sparse.GetBlendShape(0)[0];
                Require(frame.GetPositionDelta(2) == deltas[2] &&
                    (sparse.RawNormals[0] + frame.GetNormalDelta(0) - new float3(0, 0, 1)).Magnitude < 1e-5f,
                    "sparse morphs retain positions and receive normal deltas");
            }
            Require(VrchatBlendShapeNormals.Recalculate(mesh, mode) == 2, "only moving frames processed");
            for (int i = 0; i < 4; i++)
            {
                Require((mesh.RawNormals[i] + open.RawNormals[i] - new float3(0, 0, 1)).Magnitude < 1e-5f,
                    "expanded helper gets its geometric normal, including stationary adjacent vertices");
                Require(otherFrame.RawNormals[i] == float3.Zero, "unrelated active shapes cannot accumulate helper rest-normal corrections");
            }
            for (int i = 4; i < 7; i++) Require(open.RawNormals[i] == float3.Zero, "untouched custom normals preserved");
            Require(basePositions.SequenceEqual(mesh.RawPositions.Take(mesh.VertexCount)) &&
                baseNormals.SequenceEqual(mesh.RawNormals.Take(mesh.VertexCount)) &&
                deltas.SequenceEqual(open.RawPositions.Take(mesh.VertexCount)), "normal repair preserves base geometry and morph positions");
            Require(!empty.BlendShape.HasNormals, "empty indexed placeholders stay empty");
            var normals = open.RawNormals.Take(mesh.VertexCount).ToArray();
            VrchatBlendShapeNormals.Recalculate(mesh, mode);
            Require(normals.SequenceEqual(open.RawNormals.Take(mesh.VertexCount)), "recalculation is idempotent");
        }
        CheckSparseRename();
        Console.WriteLine("PASS: Calculated blendshape normals restore collapsed helpers and preserve unrelated shapes");
    }

    private static void CheckSparseRename()
    {
        var mesh = new MeshX { HasNormals = true, HasTangents = true };
        for (int i = 0; i < 128; i++) mesh.AddVertex(float3.Zero);
        var shape = mesh.AddDenseBlendShape("Source");
        shape.HasNormals = shape.HasTangents = true;
        foreach (float weight in new[] { .5f, 1f })
        {
            var frame = shape.AddFrame(weight);
            frame.SetPositionDelta(10, new float3(weight, 0, 0));
            frame.SetNormalDelta(10, new float3(0, weight, 0));
            frame.SetTangentDelta(10, new float3(0, 0, weight));
        }
        // Automatic sparsification can drop normal and tangent channels. Build them explicitly.
        var sparse = mesh.AddSparseBlendShape("Smile");
        sparse.HasNormals = sparse.HasTangents = true;
        foreach (var frame in shape.Frames) sparse.CreateSparseFrameFromDense(frame);
        var aliases = new Dictionary<string, string> { ["Smile"] = "Face.Smile" };
        Require(VrchatBlendShapeRepair.RestoreChannelNames(mesh, aliases) == 1, "sparse channel renamed");
        var restored = mesh.GetBlendShape("Face.Smile");
        Require(restored.Frames.Select(f => f.Weight).SequenceEqual(new[] { .5f, 1f }), "frame weights preserved");
        foreach (var frame in restored.Frames)
        {
            Require(frame.GetPositionDelta(10) == new float3(frame.Weight, 0, 0) &&
                frame.GetNormalDelta(10) == new float3(0, frame.Weight, 0) &&
                frame.GetTangentDelta(10) == new float3(0, 0, frame.Weight) &&
                frame.GetPositionDelta(11) == float3.Zero, "sparse deltas preserved after renaming");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
