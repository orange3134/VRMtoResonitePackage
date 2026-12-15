#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using ResoPon.Contracts;
using UnityEngine;
using UnityEngine.Rendering;

internal sealed class ResoPonMeshExporter : IDisposable
{
    private readonly BinaryWriter writer;
    private readonly Dictionary<Mesh, int> meshes = new Dictionary<Mesh, int>();

    public ResoPonMeshExporter(string directory)
    {
        writer = new BinaryWriter(File.Create(Path.Combine(directory, "meshes.bin"), 65536));
    }

    public void Dispose() => writer.Dispose();

    public AvatarRenderer Add(Renderer renderer, int node, Func<Transform, int> nodeId)
    {
        var skin = renderer as SkinnedMeshRenderer;
        Mesh mesh = skin ? skin.sharedMesh :
            renderer is MeshRenderer ? renderer.GetComponent<MeshFilter>()?.sharedMesh : null;
        if (!mesh) return null;
        if (!meshes.TryGetValue(mesh, out int id))
        {
            id = meshes.Count;
            meshes.Add(mesh, id);
            WriteMesh(mesh);
        }

        var bones = skin ? skin.bones : Array.Empty<Transform>();
        var weights = new float[skin ? mesh.blendShapeCount : 0];
        for (int i = 0; i < weights.Length; i++) weights[i] = skin.GetBlendShapeWeight(i);
        return new AvatarRenderer
        {
            Node = node, Mesh = id, Enabled = renderer.enabled, Skinned = skin != null,
            Bones = Array.ConvertAll(bones, bone => bone ? nodeId(bone) : -1),
            Weights = weights
        };
    }

    private void WriteMesh(Mesh mesh)
    {
        writer.Write(mesh.name);
        writer.Write(mesh.vertexCount);
        Write(mesh.vertices);
        WriteChannel(mesh.normals);
        WriteChannel(mesh.tangents);
        WriteChannel(mesh.colors);

        for (int uv = 0; uv < 8; uv++)
        {
            var attribute = VertexAttribute.TexCoord0 + uv;
            int dimension = mesh.HasVertexAttribute(attribute) ? mesh.GetVertexAttributeDimension(attribute) : 0;
            writer.Write((byte)dimension);
            if (dimension == 2)
            {
                var values = new List<Vector2>(mesh.vertexCount);
                mesh.GetUVs(uv, values);
                Write(values.ToArray());
            }
            else if (dimension == 3)
            {
                var values = new List<Vector3>(mesh.vertexCount);
                mesh.GetUVs(uv, values);
                Write(values.ToArray());
            }
            else if (dimension == 4)
            {
                var values = new List<Vector4>(mesh.vertexCount);
                mesh.GetUVs(uv, values);
                Write(values.ToArray());
            }
            else if (dimension != 0) throw new InvalidDataException($"Unsupported UV dimension in {mesh.name}.");
        }

        writer.Write(mesh.subMeshCount);
        for (int i = 0; i < mesh.subMeshCount; i++)
        {
            if (mesh.GetTopology(i) != MeshTopology.Triangles)
                throw new InvalidDataException($"Only triangle submeshes are supported in {mesh.name}.");
            int[] triangles = mesh.GetTriangles(i);
            writer.Write(triangles.Length);
            Write(triangles);
        }

        var poses = mesh.bindposes;
        writer.Write(poses.Length);
        foreach (var pose in poses)
            for (int row = 0; row < 4; row++)
                for (int column = 0; column < 4; column++) writer.Write(pose[row, column]);
        if (poses.Length > 0)
        {
            var weights = mesh.boneWeights;
            if (weights.Length != mesh.vertexCount)
                throw new InvalidDataException($"Missing skin weights in {mesh.name}.");
            foreach (var w in weights)
            {
                writer.Write(w.boneIndex0); writer.Write(w.weight0);
                writer.Write(w.boneIndex1); writer.Write(w.weight1);
                writer.Write(w.boneIndex2); writer.Write(w.weight2);
                writer.Write(w.boneIndex3); writer.Write(w.weight3);
            }
        }
        WriteShapes(mesh);
    }

    private void WriteChannel<T>(T[] values) where T : unmanaged
    {
        writer.Write(values.Length != 0);
        Write(values);
    }

    private void Write<T>(T[] values) where T : unmanaged =>
        writer.Write(MemoryMarshal.AsBytes(values.AsSpan()));

    private struct Delta
    {
        public int Index;
        public Vector3 Position, Normal, Tangent;
    }

    private void WriteShapes(Mesh mesh)
    {
        writer.Write(mesh.blendShapeCount);
        if (mesh.blendShapeCount == 0) return;
        var positions = new Vector3[mesh.vertexCount];
        var normals = new Vector3[mesh.vertexCount];
        var tangents = new Vector3[mesh.vertexCount];
        var deltas = new Delta[mesh.vertexCount];
        for (int i = 0; i < mesh.blendShapeCount; i++)
        {
            writer.Write(mesh.GetBlendShapeName(i));
            int frames = mesh.GetBlendShapeFrameCount(i);
            writer.Write(frames);
            for (int f = 0; f < frames; f++)
            {
                writer.Write(mesh.GetBlendShapeFrameWeight(i, f));
                mesh.GetBlendShapeFrameVertices(i, f, positions, normals, tangents);
                int count = 0;
                for (int v = 0; v < positions.Length; v++)
                {
                    if (positions[v].Equals(Vector3.zero) && normals[v].Equals(Vector3.zero) &&
                        tangents[v].Equals(Vector3.zero)) continue;
                    deltas[count++] = new Delta
                    {
                        Index = v, Position = positions[v], Normal = normals[v], Tangent = tangents[v]
                    };
                }
                writer.Write(count);
                writer.Write(MemoryMarshal.AsBytes(deltas.AsSpan(0, count)));
            }
        }
    }
}
#endif
