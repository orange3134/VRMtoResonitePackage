using System.Runtime.InteropServices;
using Elements.Assets;
using Elements.Core;
using FrooxEngine;
using FrooxEngine.Store;
using ResoPon.Contracts;

namespace VrmToResonitePackage;

internal static class EditorMeshes
{
    internal sealed record MeshAsset(string Name, Uri Url, string[] BlendShapes);

    internal static async Task<MeshAsset[]> ReadAsync(string directory, List<AvatarRenderer> renderers, LocalDB database)
    {
        if (renderers.Count == 0) return [];
        var groups = renderers.ToLookup(r => r.Mesh);
        var assets = new MeshAsset[groups.Count];
        using var reader = new BinaryReader(File.OpenRead(Path.Combine(directory, "meshes.bin")));
        for (int i = 0; i < assets.Length; i++)
        {
            if (!groups.Contains(i)) throw new InvalidDataException($"Missing renderer for mesh {i}.");
            string name = reader.ReadString();
            var mesh = ReadMesh(reader);
            foreach (var source in groups[i])
            {
                if (source.Skinned && source.Weights.Length != mesh.BlendShapeCount)
                    throw new InvalidDataException($"Invalid renderer references for {name}.");
            }
            var shapes = mesh.BlendShapes.Select(shape => shape.Name).ToArray();
            var uri = await MeshAssetWriter.SaveAsync(database, mesh).ConfigureAwait(false);
            assets[i] = new MeshAsset(name, uri ?? throw new IOException($"Could not save mesh {name}."), shapes);
        }
        if (reader.BaseStream.Position != reader.BaseStream.Length)
            throw new InvalidDataException("Unused data in meshes.bin.");
        return assets;
    }

    internal static async Task<MeshRenderer[]> Build(MeshAsset[] meshes, List<AvatarRenderer> renderers, Slot[] nodes, Slot assetsSlot)
    {
        var providers = new StaticMesh[meshes.Length];
        for (int i = 0; i < providers.Length; i++)
        {
            var provider = assetsSlot.AddSlot(meshes[i].Name).AttachComponent<StaticMesh>();
            provider.URL.Value = meshes[i].Url;
            providers[i] = provider;
        }

        var result = new MeshRenderer[renderers.Count];
        for (int i = 0; i < result.Length; i++)
        {
            var source = renderers[i];
            var node = nodes[source.Node];
            var renderer = source.Skinned ? node.AttachComponent<SkinnedMeshRenderer>() : node.AttachComponent<MeshRenderer>();
            renderer.Enabled = source.Enabled;
            renderer.Mesh.Target = providers[source.Mesh];
            if (renderer is SkinnedMeshRenderer skin)
            {
                foreach (int bone in source.Bones) skin.Bones.Add().Target = bone < 0 ? null : nodes[bone];
                foreach (float weight in source.Weights) skin.BlendShapeWeights.Add(weight / 100f);
            }
            result[i] = renderer;
        }
        var deadline = DateTime.UtcNow.AddMinutes(2);
        while (providers.Any(p => !p.IsAssetAvailable || p.Asset?.Data == null))
        {
            if (DateTime.UtcNow >= deadline) throw new TimeoutException("Unity meshes did not finish loading.");
            await default(NextUpdate);
        }
        return result;
    }

    internal static MeshX ReadMesh(BinaryReader reader)
    {
        int count = ReadCount(reader, 12);
        var mesh = new MeshX { VertexCapacity = count };
        mesh.SetVertexCount(count);
        Read(mesh.RawPositions);
        mesh.HasNormals = reader.ReadBoolean();
        if (mesh.HasNormals) Read(mesh.RawNormals);
        mesh.HasTangents = reader.ReadBoolean();
        if (mesh.HasTangents) Read(mesh.RawTangents);
        mesh.HasColors = reader.ReadBoolean();
        if (mesh.HasColors) Read(mesh.RawColors);
        for (int uv = 0; uv < 8; uv++)
        {
            int dimension = reader.ReadByte();
            if (dimension == 0) continue;
            if (dimension is < 2 or > 4) throw new InvalidDataException("Invalid UV dimension.");
            mesh.SetUV_Dimension(uv, dimension);
            if (dimension == 2) Read(mesh.GetRawUVs(uv));
            else if (dimension == 3) Read(mesh.GetRawUVs_3D(uv));
            else Read(mesh.GetRawUVs_4D(uv));
        }

        int submeshes = ReadCount(reader, 4);
        for (int i = 0; i < submeshes; i++)
        {
            int length = ReadCount(reader, 4);
            if (length % 3 != 0) throw new InvalidDataException("Incomplete triangle in meshes.bin.");
            var submesh = mesh.AddSubmesh<TriangleSubmesh>();
            submesh.SetCount(length / 3);
            var indices = submesh.RawIndicies.AsSpan(0, length);
            reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(indices));
            foreach (int index in indices)
                if ((uint)index >= count) throw new InvalidDataException("Triangle index outside mesh.");
        }
        ReadSkin(reader, mesh);
        ReadShapes(reader, mesh);
        return mesh;

        void Read<T>(T[] values) where T : unmanaged =>
            reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(values.AsSpan(0, count)));
    }

    private static void ReadSkin(BinaryReader reader, MeshX mesh)
    {
        int bones = ReadCount(reader, 64);
        if (bones == 0) return;
        mesh.HasBoneBindings = true;
        var pose = new float[16];
        for (int i = 0; i < bones; i++)
        {
            reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(pose.AsSpan()));
            mesh.AddBone($"Bone{i}").BindPose = new float4x4(pose);
        }
        for (int v = 0; v < mesh.VertexCount; v++)
        {
            var binding = new BoneBinding();
            for (int i = 0; i < 4; i++)
            {
                int bone = reader.ReadInt32();
                float weight = reader.ReadSingle();
                if (!float.IsFinite(weight) || weight < 0 || (weight > 0 && (uint)bone >= bones))
                    throw new InvalidDataException("Invalid skin binding in meshes.bin.");
                binding.SetBinding(i, weight > 0 ? bone : 0, weight);
            }
            mesh.RawBoneBindings[v] = binding;
        }
        mesh.SortTrimAndNormalizeBoneWeights();
        mesh.FillInEmptyBindings(0);
    }

    private static void ReadShapes(BinaryReader reader, MeshX mesh)
    {
        int shapes = ReadCount(reader, 5);
        long frameVertices = 0;
        for (int i = 0; i < shapes; i++)
        {
            var shape = mesh.AddBlendShape(reader.ReadString());
            shape.HasNormals = mesh.HasNormals;
            shape.HasTangents = mesh.HasTangents;
            int frames = ReadCount(reader, 8);
            // Sparse records become dense arrays in MeshX. Bound the expanded size before allocating frames.
            frameVertices += (long)frames * mesh.VertexCount;
            if (frameVertices > 100_000_000) throw new InvalidDataException("Too many blendshape vertices.");
            for (int f = 0; f < frames; f++)
            {
                var frame = shape.AddFrame(reader.ReadSingle() / 100f);
                int deltas = ReadCount(reader, 40);
                if (deltas > mesh.VertexCount) throw new InvalidDataException("Too many blendshape deltas.");
                for (int d = 0; d < deltas; d++)
                {
                    int v = reader.ReadInt32();
                    if ((uint)v >= mesh.VertexCount) throw new InvalidDataException("Blendshape index outside mesh.");
                    frame.SetPositionDelta(v, Vector());
                    float3 normal = Vector(), tangent = Vector();
                    if (shape.HasNormals) frame.SetNormalDelta(v, normal);
                    if (shape.HasTangents) frame.SetTangentDelta(v, tangent);
                }
            }
        }

        float3 Vector() => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }

    private static int ReadCount(BinaryReader reader, int itemSize)
    {
        int count = reader.ReadInt32();
        if (count < 0 || count > (reader.BaseStream.Length - reader.BaseStream.Position) / itemSize)
            throw new InvalidDataException("Invalid count in meshes.bin.");
        return count;
    }
}
