using Node = VrmToResonitePackage.Unity.FbxBinaryDocument.Node;

namespace VrmToResonitePackage.Unity;

/// <summary>
/// Reads BlendShapeChannel.DeformPercent values that Unity applies as model-prefab defaults but
/// Assimp/Resonite do not expose as renderer weights.
/// </summary>
internal static class UnityFbxBlendShapeDefaults
{
    internal readonly record struct Channel(string Name, float Weight, string RendererPath, string ShapeName = null,
        long? ExclusiveShapeId = null);

    public static IReadOnlyList<Channel> Read(string path) => Read(path, out _);

    // Material-split meshes can expose Geometry names for every Assimp attachment.
    // Resolve collisions before import, while each shape still has its FBX object ID.
    internal static Dictionary<long, string> ChannelNamesForImport(IEnumerable<Channel> channels)
    {
        var names = new Dictionary<long, string>();
        foreach (var mesh in channels.GroupBy(c => c.RendererPath))
        {
            if (!mesh.GroupBy(c => c.ShapeName).Any(g => g.Count() > 1)) continue;
            if (mesh.Any(c => c.ExclusiveShapeId == null || string.IsNullOrEmpty(c.Name)) ||
                mesh.Select(c => c.Name).Distinct(StringComparer.Ordinal).Count() != mesh.Count()) continue;
            foreach (var channel in mesh)
                if (channel.ShapeName != channel.Name)
                    names[channel.ExclusiveShapeId.Value] = channel.Name;
        }
        return names;
    }

    internal static IReadOnlyList<Channel> Read(string path, out IReadOnlyDictionary<string, string[]> skinBonePaths)
        => Read(path, out skinBonePaths, out _);

    internal static IReadOnlyList<Channel> Read(string path, out IReadOnlyDictionary<string, string[]> skinBonePaths,
        out IReadOnlyDictionary<string, System.Numerics.Matrix4x4> localTransforms)
        => Read(path, out skinBonePaths, out localTransforms, out _);

    internal static IReadOnlyList<Channel> Read(string path, out IReadOnlyDictionary<string, string[]> skinBonePaths,
        out IReadOnlyDictionary<string, System.Numerics.Matrix4x4> localTransforms, out bool hasEmbeddedShapes)
    {
        skinBonePaths = null;
        localTransforms = null;
        hasEmbeddedShapes = false;
        try
        {
            byte[] data = File.ReadAllBytes(path);
            if (!FbxBinaryDocument.IsBinary(data)) return Array.Empty<Channel>();
            var document = new FbxBinaryDocument(data, FbxBinaryDocument.ReadMode.Metadata);
            return ReadChannels(document, out skinBonePaths, out localTransforms, out hasEmbeddedShapes);
        }
        catch
        {
            return Array.Empty<Channel>();
        }
    }

    private static IReadOnlyList<Channel> ReadChannels(FbxBinaryDocument document,
        out IReadOnlyDictionary<string, string[]> skinBonePaths,
        out IReadOnlyDictionary<string, System.Numerics.Matrix4x4> localTransforms, out bool hasEmbeddedShapes)
    {
        var sceneObjects = document.Objects ?? [];
        hasEmbeddedShapes = sceneObjects.Any(n => n.Name == "Geometry" && n.Children.Any(c => c.Name == "Shape"));
        var objects = sceneObjects.Where(n => n.Name is "Model" or "Geometry" or "Deformer" &&
            n.Values.Length >= 3 && n.Values[0] is long).ToDictionary(n => (long)n.Values[0]);
        var connections = document.ObjectLinks.Distinct().ToArray();
        var parents = connections.GroupBy(c => c.Child).ToDictionary(g => g.Key, g => g.Select(c => c.Parent).ToArray());
        // A cluster can have earlier links to other objects. Enumerate this
        // parent's incoming connections in file order, not global child order.
        var children = connections.ToLookup(c => c.Parent, c => c.Child);
        var skinPaths = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var skin in objects.Where(e => e.Value.Name == "Deformer" && e.Value.Values[2] as string == "Skin"))
        {
            // Connection order is the cluster index order; object names alone cannot
            // distinguish a mesh from a joint or repeated names in separate branches.
            var clusters = children[skin.Key].Where(id => objects.GetValueOrDefault(id)?.Values[2] as string == "Cluster");
            var paths = new List<string>();
            bool valid = true;
            foreach (long cluster in clusters)
            {
                var bones = children[cluster].Where(id => objects.GetValueOrDefault(id)?.Name == "Model").ToArray();
                string path = bones.Length == 1 ? ModelPath(bones[0], new()) : null;
                if (path == null) { valid = false; break; }
                paths.Add(path);
            }
            if (!valid) continue;
            foreach (long model in ModelsAbove(skin.Key, new()))
                if (ModelPath(model, new()) is string path)
                {
                    if (skinPaths.ContainsKey(path)) skinPaths[path] = null; // ambiguous multiple skins
                    else skinPaths.Add(path, paths.ToArray());
                }
        }
        skinBonePaths = skinPaths.Where(p => p.Value != null).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var transforms = new Dictionary<string, System.Numerics.Matrix4x4>();
        var ambiguous = new HashSet<string>();
        foreach (var entry in objects.Where(e => e.Value.Name == "Model"))
            if (ModelPath(entry.Key, new()) is string path &&
                UnityFbxLocalTransform.TryRead(entry.Value.Children
                    .FirstOrDefault(n => n.Name == "Properties70")?.Children
                    .Where(n => n.Name == "P").Select(n => (IReadOnlyList<object>)n.Values), out var matrix,
                    entry.Value.Values[2] as string == "Mesh" && !skinPaths.ContainsKey(path) &&
                    !children[entry.Key].Any(id => objects.GetValueOrDefault(id)?.Name == "Model")))
            {
                if (!transforms.TryAdd(path, matrix)) ambiguous.Add(path);
            }
        foreach (string path in ambiguous) transforms.Remove(path);
        localTransforms = transforms;
        var result = new List<Channel>();
        foreach (var entry in objects.Where(e => e.Value.Name == "Deformer" &&
                     e.Value.Values[2] as string == "BlendShapeChannel"))
        {
            var channel = entry.Value;
            double percent = channel.Children.FirstOrDefault(child => child.Name == "DeformPercent")
                ?.Values.FirstOrDefault() switch { double d => d, float f => f, _ => 0d };
            double endWeight = GetEndFrameWeight(channel);
            float weight = endWeight > 0 ? (float)(percent / endWeight * 100d) : (float)percent;
            var shapes = children[entry.Key].Select(objects.GetValueOrDefault)
                .Where(o => o?.Name == "Geometry" && o.Values[2] as string == "Shape").ToArray();
            string shapeName = shapes.Length == 1 ? NormalizeObjectName(shapes[0].Values[1] as string) : null;
            long? shapeId = shapes.Length == 1 && shapes[0].Values is [long id, string, "Shape"] &&
                parents[id].Length == 1 ? id : null;
            foreach (long model in ModelsAbove(entry.Key, new()))
                if (ModelPath(model, new()) is string path)
                    result.Add(new Channel(NormalizeObjectName(channel.Values[1] as string), weight, path, shapeName, shapeId));
        }
        return result;

        HashSet<long> ModelsAbove(long id, HashSet<long> visited)
        {
            var models = new HashSet<long>();
            if (!visited.Add(id) || !objects.TryGetValue(id, out var current)) return models;
            if (current.Name == "Model") { models.Add(id); return models; }
            foreach (long parent in parents.GetValueOrDefault(id) ?? Array.Empty<long>())
                models.UnionWith(ModelsAbove(parent, visited));
            return models;
        }

        string ModelPath(long id, HashSet<long> visited)
        {
            if (!visited.Add(id)) return null;
            var modelParents = (parents.GetValueOrDefault(id) ?? Array.Empty<long>())
                .Where(parent => objects.GetValueOrDefault(parent)?.Name == "Model").ToArray();
            if (modelParents.Length > 1) return null;
            string parentPath = modelParents.Length == 0 ? "RootNode" : ModelPath(modelParents[0], visited);
            string name = NormalizeObjectName(objects[id].Values[1] as string);
            return parentPath == null || string.IsNullOrEmpty(name) ? null : parentPath + "/" + name;
        }
    }

    private static double GetEndFrameWeight(Node channel)
    {
        object weights = channel.Children
            .FirstOrDefault(child => child.Name == "FullWeights")
            ?.Values.FirstOrDefault();
        return weights switch
        {
            double[] values when values.Length > 0 => values[^1],
            float[] values when values.Length > 0 => values[^1],
            _ => 100d,
        };
    }

    private static string NormalizeObjectName(string name)
    {
        if (name == null)
        {
            return null;
        }
        int separator = name.IndexOf('\0');
        return separator >= 0 ? name[..separator] : name;
    }
}
