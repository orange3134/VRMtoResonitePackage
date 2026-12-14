using System.Text.Json;
using System.Text.Json.Serialization;
using ResoPon.Contracts;
using VrmToResonitePackage;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;
using VrmToResonitePackage.Vrm;

internal static class AvatarInputSnapshot
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IncludeFields = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    private sealed record Mesh(string[] Shapes);
    private sealed record Pose(string Name, bool Active, float[] Position, float[] Rotation, float[] Scale);
    private sealed record Renderer(bool Skinned, string[] Bones, string[] Materials, string[] Shapes, float[] Weights);

    private static Mesh[] ReadMeshes(string directory, AvatarInput avatar)
    {
        var groups = avatar.Renderers.ToLookup(r => r.Mesh);
        var result = new Mesh[groups.Count];
        using var reader = new BinaryReader(File.OpenRead(Path.Combine(directory, "meshes.bin")));
        for (int i = 0; i < groups.Count; i++)
        {
            reader.ReadString();
            var mesh = EditorMeshes.ReadMesh(reader);
            if (!groups.Contains(i) || groups[i].Any(r => r.Skinned && mesh.BlendShapeCount != r.Weights.Length))
                throw new InvalidDataException($"Bad mesh binding at {i}");
            result[i] = new(mesh.BlendShapes.Select(shape => shape.Name).ToArray());
        }
        if (reader.BaseStream.Position != reader.BaseStream.Length || result.Length == 0)
            throw new InvalidDataException("Missing or unused meshes");
        return result;
    }

    private static AvatarInput ReadInput(string file) =>
        JsonSerializer.Deserialize<AvatarInput>(File.ReadAllText(file), new JsonSerializerOptions { IncludeFields = true });

    internal static Dictionary<string, object> BeforeBake(string file)
    {
        var input = ReadInput(file);
        return new()
        {
            ["transforms"] = Transforms(input, out _),
            ["humanoid"] = input.HumanBones.ToDictionary(b => VrchatConstants.NormalizeHumanName(b.Name), b => input.Nodes[b.Node].Name)
        };
    }

    private static SortedDictionary<string, Pose> Transforms(AvatarInput input, out string[] addresses)
    {
        addresses = new string[input.Nodes.Count];
        var childCounts = new int[input.Nodes.Count];
        var transforms = new SortedDictionary<string, Pose>(StringComparer.Ordinal);
        for (int i = 0; i < input.Nodes.Count; i++)
        {
            var n = input.Nodes[i];
            string id = i == 0 ? "r" : $"{addresses[n.Parent]}/{childCounts[n.Parent]++}";
            addresses[i] = id;
            transforms.Add(id, new(n.Name, n.Active, n.Position, n.Rotation, n.Scale));
        }
        return transforms;
    }

    internal static Dictionary<string, object> Editor(string directory, bool vrm)
    {
        string file = Path.Combine(directory, "avatar.json");
        var input = vrm ? ReadInput(file) : EditorAvatar.Read(file);
        var meshes = ReadMeshes(directory, input);
        var transforms = Transforms(input, out var addresses);
        if (vrm)
        {
            var bones = input.HumanBones.ToDictionary(b => VrchatConstants.NormalizeHumanName(b.Name), b => addresses[b.Node]);
            var shapes = input.Renderers.Select(r => (addresses[r.Node], meshes[r.Mesh].Shapes));
            return VrmSections(transforms.ToDictionary(k => k.Key, k => k.Value.Name), bones, shapes);
        }
        var channels = new Dictionary<int, string[]>();
        foreach (var r in input.Renderers)
            if (r.Skinned) channels[r.Node] = meshes[r.Mesh].Shapes;
        using var source = EditorAvatar.Extract(input, directory, channels);
        var sections = Components(source);
        sections.Add("transforms", transforms);
        sections.Add("renderers", input.Renderers.GroupBy(r => addresses[r.Node]).ToDictionary(g => g.Key,
            g => g.Select(r => new Renderer(r.Skinned, r.Bones.Select(b => b < 0 ? "" : addresses[b]).ToArray(),
                r.Materials.Select(m => m < 0 ? "" : input.Materials[m].Guid ?? "").ToArray(),
                r.Skinned ? meshes[r.Mesh].Shapes : [], r.Weights)).ToArray()));
        return sections;
    }

    internal static Dictionary<string, object> Standalone(string file, string avatarName, string guid, string sha256,
        string sceneRoot, Action<UnityPackage> supplement, out string geometryError)
    {
        geometryError = null;
        if (Path.GetExtension(file).Equals(".vrm", StringComparison.OrdinalIgnoreCase)) return Vrm(file);
        using var package = UnityPackage.Open(file);
        var selected = VrchatAvatarParser.SelectAvatar(package, avatarName);
        if (selected.SourceGuid != guid || selected.PrefabChildId != null ||
            AvatarInputParity.Hash(package.ByGuid(guid).DiskPath) != sha256)
            throw new InvalidDataException("Standalone selected a different prefab or scene.");
        if (!string.IsNullOrEmpty(sceneRoot) && selected.SceneRootPath != sceneRoot)
            throw new InvalidDataException($"Scene root mismatch: {selected.SceneRootPath} vs {sceneRoot}");
        using var source = VrchatAvatarParser.Extract(package, avatarName, null);
        var result = Components(source);
        try
        {
            supplement?.Invoke(package);
            using var view = selected.CreateView(package);
            var snapshot = JsonSerializer.SerializeToElement(ResolvedSnapshot.Capture(view, guid), Json);
            var sections = snapshot.GetProperty("sections");
            float[] Vector(JsonElement node, string key) =>
                (key == "localRotation" ? "xyzw" : "xyz").Select(c => node.GetProperty(key).GetProperty(c.ToString()).GetSingle()).ToArray();
            var transforms = sections.GetProperty("transforms").EnumerateArray().ToDictionary(n => n.GetProperty("id").GetString(),
                n => new Pose(n.GetProperty("name").GetString(), n.GetProperty("activeSelf").GetBoolean(),
                    Vector(n, "localPosition"), Vector(n, "localRotation"), Vector(n, "localScale")));
            result.Add("transforms", transforms);
            var renderers = sections.GetProperty("renderers").EnumerateArray()
                .Where(r => r.GetProperty("mesh").GetProperty("fileId").GetString() != "0")
                .GroupBy(r => r.GetProperty("transform").GetString());
            result.Add("renderers", renderers.ToDictionary(g => g.Key, g => g.Select(r =>
            {
                var shapes = r.GetProperty("blendShapes").EnumerateArray().ToArray();
                return new Renderer(r.GetProperty("type").GetString() == "UnityEngine.SkinnedMeshRenderer",
                    r.GetProperty("bones").EnumerateArray().Select(b => b.GetString()).ToArray(),
                    r.GetProperty("materials").EnumerateArray().Select(m => m.GetProperty("guid").GetString()).ToArray(),
                    shapes.Select(s => s.GetProperty("name").GetString()).ToArray(),
                    shapes.Select(s => s.GetProperty("weight").GetSingle()).ToArray());
            }).ToArray()));
        }
        catch (Exception error) { geometryError = error.Message; }
        return result;
    }

    private static Dictionary<string, object> Components(VrchatAvatarInput input)
    {
        var avatar = VrchatAvatarParser.Parse(input);
        var model = VrchatModelAdapter.ToAvatarModel(avatar);
        var descriptor = input.Descriptor;
        return new()
        {
            ["humanoid"] = model.HumanBones.ToDictionary(p => p.Key, p => model.GetNodeName(p.Value)),
            ["viewPosition"] = avatar.ViewPosition,
            ["eyes"] = new { left = descriptor.LeftEye?.Name, right = descriptor.RightEye?.Name },
            ["lipSync"] = descriptor.LipSync,
            ["visemes"] = avatar.Visemes.Select(v => new { v.ResonitePreset, v.BlendShapeName,
                renderer = v.MeshTarget?.Name ?? v.MeshGameObjectName }).ToArray(),
            ["blink"] = avatar.AdditionalBlinks.Prepend(avatar.Blink).Where(b => b != null)
                .Select(b => new { b.Preset, b.BlendShapeIndex, b.BlendShapeName, renderer = b.MeshTarget?.Name ?? b.MeshGameObjectName }).ToArray(),
            ["physBones"] = avatar.PhysBones.OrderBy(b => b.RootBoneName, StringComparer.Ordinal).Select(b => new
            {
                b.RootBoneName, b.Enabled, b.Pull, b.Spring, b.Stiffness, b.Gravity, b.GravityFalloff,
                b.Immobile, b.Radius, b.IgnoreMultiChild, b.IgnoreBoneNames,
                colliders = b.Colliders.Select(c => new { c.AttachBoneName, c.Enabled, c.Offset, c.Tail, c.Radius })
            }).ToArray(),
            ["springChains"] = model.SpringChains.OrderBy(c => c.Name, StringComparer.Ordinal).Select(c => new
            {
                c.Name, c.Enabled, c.HitRadius, c.IgnoreMultiChild, c.AngleSegment,
                roots = c.RootNodes.Select(model.GetNodeName),
                ignored = c.ExcludedRootNodes.Select(model.GetNodeName),
                colliders = c.ColliderIndices.Select(i => model.SpringColliders[i]).Select(s => new
                {
                    node = model.GetNodeName(s.NodeIndex), s.Offset, s.Radius, s.CapsuleDirection, s.CapsuleHeight
                })
            }).ToArray(),
            ["fx"] = avatar.Expressions.Clips.OrderBy(c => c.Name, StringComparer.Ordinal).Select(c => new
            {
                c.Name, c.Duration, c.Loop, curves = c.Curves.Select(k => new { k.Binding.Path, k.Binding.Shape, k.Keys })
            }).ToArray(),
            ["blinkWeights"] = avatar.BlinkInitialValues.ToDictionary(p => p.Key.Key, p => p.Value),
            ["initialWeights"] = avatar.BaseExpressionInitialValues.ToDictionary(p => p.Key.Key, p => p.Value)
        };
    }

    private static Dictionary<string, object> Vrm(string path)
    {
        var model = VrmParser.Parse(path);
        using var file = File.OpenRead(path);
        using var glb = JsonDocument.Parse(VrmParser.ReadGlbJsonChunk(file));
        var root = glb.RootElement;
        var nodes = root.GetProperty("nodes");
        var addresses = new Dictionary<int, string>();
        void Visit(JsonElement children, string parent)
        {
            int index = 0;
            foreach (var child in children.EnumerateArray())
            {
                int id = child.GetInt32();
                string address = $"{parent}/{index++}";
                addresses.Add(id, address);
                if (nodes[id].TryGetProperty("children", out var descendants)) Visit(descendants, address);
            }
        }
        int scene = root.TryGetProperty("scene", out var active) ? active.GetInt32() : 0;
        Visit(root.GetProperty("scenes")[scene].GetProperty("nodes"), "r");
        var names = addresses.ToDictionary(p => p.Value, p => model.GetNodeName(p.Key));
        var bones = model.HumanBones.ToDictionary(p => p.Key, p => addresses[p.Value]);
        var shapes = addresses.Where(p => model.NodeMeshIndices[p.Key] >= 0)
            .Select(p => (p.Value, model.MeshTargetNames[model.NodeMeshIndices[p.Key]].ToArray()));
        return VrmSections(names, bones, shapes);
    }

    private static Dictionary<string, object> VrmSections(Dictionary<string, string> names, Dictionary<string, string> bones,
        IEnumerable<(string Address, string[] Shapes)> meshes)
    {
        names.Remove("r");
        return new()
        {
            ["hierarchy"] = names,
            ["humanoid"] = bones.ToDictionary(p => p.Key, p => names[p.Value]),
            ["boneAddresses"] = bones,
            ["meshShapes"] = meshes.ToDictionary(p => p.Address, p => p.Shapes)
        };
    }
}
