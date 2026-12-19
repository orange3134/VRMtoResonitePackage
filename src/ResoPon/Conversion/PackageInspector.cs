using Elements.Assets;
using Elements.Core;

namespace VrmToResonitePackage;

/// <summary>
/// Diagnostic utility: decodes a .resonitepackage and prints the saved slot/component
/// structure without launching the engine. Used to verify converter output.
/// </summary>
public static class PackageInspector
{
    public static int Inspect(string packagePath, bool verbose)
    {
        using RecordPackage package = RecordPackage.Decode(packagePath);
        SkyFrost.Base.Record record = package.MainRecord;
        if (record == null)
        {
            Console.Error.WriteLine("R-Main.record が見つかりません。");
            return 1;
        }
        Console.WriteLine($"名前: {record.Name}  所有者: {record.OwnerId}");
        Console.WriteLine($"アセット数: {package.AssetCount}");

        string signature = RecordPackage.GetAssetSignature(new Uri(record.AssetURI));
        using Stream stream = package.ReadAsset(signature);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        memory.Position = 0;
        DataTreeDictionary root = DataTreeConverter.LoadAuto(memory);
        if (root == null)
        {
            Console.Error.WriteLine("メインアセットをDataTreeとしてデコードできませんでした。");
            return 1;
        }

        // Type table: list of type names referenced by index from components.
        var typeNames = new List<string>();
        if (root.TryGetNode("Types") is DataTreeList typesList)
        {
            foreach (DataTreeNode node in typesList.Children)
            {
                typeNames.Add((node as DataTreeValue)?.Extract<string>() ?? "?");
            }
        }

        var componentCounts = new Dictionary<string, int>();
        int slotCount = 0;

        void WalkSlot(DataTreeDictionary slot, int depth)
        {
            slotCount++;
            string name = ExtractField<string>(slot.TryGetNode("Name")) ?? "(unnamed)";
            if (verbose || depth <= 2)
            {
                string transform = verbose
                    ? $" active={ExtractField<bool>(slot.TryGetNode("Active"))}" +
                      $" pos={FormatVec(ExtractFloats(slot.TryGetNode("Position")))}" +
                      $" rot={FormatVec(ExtractFloats(slot.TryGetNode("Rotation")))}" +
                      $" scale={FormatVec(ExtractFloats(slot.TryGetNode("Scale")))}"
                    : "";
                Console.WriteLine($"{new string(' ', depth * 2)}- {name}{transform}");
            }
            foreach (var (typeName, componentData) in Components(slot, typeNames))
            {
                componentCounts[typeName] = componentCounts.GetValueOrDefault(typeName) + 1;
                if (verbose && typeName.Contains("SkinnedMeshRenderer", StringComparison.Ordinal))
                {
                    float[] weights = ExtractFloats(componentData?.TryGetNode("BlendShapeWeights"));
                    if (weights?.Length > 0)
                    {
                        Console.WriteLine($"{new string(' ', (depth + 1) * 2)}blendshapes=[" +
                                          string.Join(", ", weights.Select((weight, index) =>
                                              $"{index}={weight:G6}")) + "]");
                    }
                }
            }
            if (slot.TryGetNode("Children") is DataTreeList children)
            {
                foreach (DataTreeNode child in children.Children)
                {
                    if (child is DataTreeDictionary childDict)
                    {
                        WalkSlot(childDict, depth + 1);
                    }
                }
            }
        }

        if (root.TryGetNode("Object") is DataTreeDictionary objectRoot)
        {
            Console.WriteLine();
            Console.WriteLine("スロットツリー (深さ2まで):");
            WalkSlot(objectRoot, 0);
        }

        // Collected asset providers (materials, textures, meshes) are stored separately.
        var assetCounts = new Dictionary<string, int>();
        if (root.TryGetNode("Assets") is DataTreeList assets)
        {
            foreach (DataTreeNode asset in assets.Children)
            {
                if (asset is DataTreeDictionary assetDict)
                {
                    string typeName = ResolveType(assetDict.TryGetNode("Type"), typeNames);
                    assetCounts[typeName] = assetCounts.GetValueOrDefault(typeName) + 1;
                }
            }
        }

        Console.WriteLine();
        Console.WriteLine($"スロット数: {slotCount}");
        Console.WriteLine("コンポーネント数:");
        foreach ((string type, int count) in componentCounts.OrderByDescending(kv => kv.Value))
        {
            Console.WriteLine($"  {count,5} x {Shorten(type)}");
        }
        Console.WriteLine();
        Console.WriteLine("収集アセット (Assetsノード):");
        foreach ((string type, int count) in assetCounts.OrderByDescending(kv => kv.Value))
        {
            Console.WriteLine($"  {count,5} x {Shorten(type)}");
        }

        if (root.TryGetNode("Object") is DataTreeDictionary objectRoot2)
        {
            ReportDynamicBones(objectRoot2, typeNames, Console.Out);
        }
        return 0;
    }

    internal static void ReportDynamicBones(DataTreeDictionary objectRoot, List<string> typeNames, TextWriter output)
    {
        var chains = new List<(string slotName, string templateName, int bindings, int colliders)>();
        var slotsById = new Dictionary<string, DataTreeDictionary>();
        var settings = new HashSet<string>();
        var legacySettings = new HashSet<string>();
        string rootId = ExtractField<object>(objectRoot.TryGetNode("ID"))?.ToString();
        var colliderSlots = new List<(string parent, float[] pos)>();
        var transformNotes = new List<string>();
        bool sawAvatar = false, sawLegacy = false;

        static IEnumerable<DataTreeDictionary> Children(DataTreeDictionary slot)
            => slot.TryGetNode("Children") is DataTreeList children ? children.Children.OfType<DataTreeDictionary>() : [];

        void Walk(DataTreeDictionary slot, string parentName)
        {
            if (ExtractField<object>(slot.TryGetNode("ID"))?.ToString() is string id) slotsById[id] = slot;
            string name = ExtractField<string>(slot.TryGetNode("Name")) ?? "(unnamed)";
            DataTreeDictionary chain = null;
            bool hasSphereCollider = false, publishesRoot = false;
            foreach (var (type, data) in Components(slot, typeNames))
            {
                if (SlotVariable(type, data) is var (variable, target))
                {
                    if (variable == AvatarVariables.Settings) settings.Add(target);
                    if (variable == LegacySettings) legacySettings.Add(target);
                    if (variable == AvatarVariables.Root && target == rootId) publishesRoot = true;
                }
                switch (type)
                {
                    case "[FrooxEngine]FrooxEngine.DynamicVariableSpace":
                        string space = ExtractField<string>(data?.TryGetNode("SpaceName"));
                        sawAvatar |= space == AvatarVariables.Space;
                        sawLegacy |= space == AvatarVariables.Legacy;
                        break;
                    case "[FrooxEngine]FrooxEngine.DynamicBoneSphereCollider":
                        hasSphereCollider = true;
                        break;
                    case "[FrooxEngine]FrooxEngine.DynamicBoneChain":
                        chain ??= data;
                        break;
                }
            }
            if (hasSphereCollider) colliderSlots.Add((parentName, ExtractFloats(slot.TryGetNode("Position"))));
            if (!publishesRoot && (name is "CenteredRoot" or "Root" || name.EndsWith("_L_Hand") || name == "LeftHand"))
            {
                float[] rot = ExtractFloats(slot.TryGetNode("Rotation"));
                float[] pos = ExtractFloats(slot.TryGetNode("Position"));
                transformNotes.Add($"{parentName}/{name}: pos={FormatVec(pos)} rot={FormatVec(rot)}");
            }

            if (chain != null && ReadDynamicBoneController(slot, typeNames, name, parentName)
                is { Template: not null, Bindings: > 0 } controller)
            {
                var refs = chain.TryGetNode("StaticColliders");
                if (refs is DataTreeDictionary wrapper) refs = wrapper.TryGetNode("Data");
                int colliders = (refs as DataTreeList)?.Children.Count() ?? 0;
                chains.Add((controller.BoneName, controller.Template, controller.Bindings, colliders));
            }

            foreach (var child in Children(slot))
                Walk(child, name);
        }

        Walk(objectRoot, "");
        settings.IntersectWith(slotsById.Keys);
        legacySettings.IntersectWith(slotsById.Keys);
        var settingsRoots = (settings.Count > 0 ? settings : legacySettings).Select(id => slotsById[id]).ToList();
        if (settingsRoots.Count == 0)
            settingsRoots.AddRange(Children(objectRoot).Where(slot =>
                ExtractField<string>(slot.TryGetNode("Name")) is "Avatar Settings" or "<color=#00ffff>Avatar Settings</color>"));
        var templates = settingsRoots.SelectMany(Children)
            .Where(slot => ExtractField<string>(slot.TryGetNode("Name")) == "Dynamic Bone Settings")
            .SelectMany(Children).Where(slot => Components(slot, typeNames).Any(c =>
                c.Type == "[FrooxEngine]FrooxEngine.DynamicBoneChain" && c.Data != null))
            .Select(slot => ExtractField<string>(slot.TryGetNode("Name")) ?? "(unnamed)").ToList();

        if (!sawAvatar && !sawLegacy && chains.Count == 0 && templates.Count == 0)
        {
            return;
        }

        output.WriteLine();
        output.WriteLine("揺れもの構成:");
        output.WriteLine($"  DynamicVariableSpace(Avatar): {(sawAvatar ? "あり" : "なし")}");
        output.WriteLine($"  DynamicVariableSpace(modular_avatar): {(sawLegacy ? "あり" : "なし")}");
        output.WriteLine($"  AvatarSettingsRoot 公開: {(legacySettings.Count > 0 ? "あり" : "なし")}");
        output.WriteLine($"  テンプレート ({templates.Count}): {string.Join(", ", templates)}");
        output.WriteLine($"  チェーン ({chains.Count}):");
        foreach ((string slotName, string templateName, int bindings, int colliders) in chains)
        {
            output.WriteLine($"    - {slotName}: template={templateName ?? "?"}, bindings={bindings}, colliders={colliders}");
        }
        output.WriteLine($"  コライダースロット ({colliderSlots.Count}):");
        foreach ((string parent, float[] pos) in colliderSlots)
        {
            output.WriteLine($"    - {parent}: localPos={FormatVec(pos)}");
        }
        output.WriteLine("  主要トランスフォーム:");
        foreach (string note in transformNotes)
        {
            output.WriteLine($"    - {note}");
        }
    }

    private static float[] ExtractFloats(DataTreeNode node)
    {
        if (node is DataTreeDictionary dict)
        {
            node = dict.TryGetNode("Data");
        }
        if (node is DataTreeList list)
        {
            return list.Children.Select(c =>
            {
                try { return ExtractField<float>(c); }
                catch { return 0f; }
            }).ToArray();
        }
        return null;
    }

    private static string FormatVec(float[] v)
    {
        return v == null ? "?" : "(" + string.Join(", ", v.Select(f => f.ToString("+0.0000;-0.0000"))) + ")";
    }

    internal static IEnumerable<(string Type, DataTreeDictionary Data)> Components(DataTreeDictionary slot, List<string> typeNames)
    {
        if (slot.TryGetNode("Components") is DataTreeDictionary componentsDict &&
            componentsDict.TryGetNode("Data") is DataTreeList componentList)
        {
            foreach (DataTreeNode component in componentList.Children)
            {
                if (component is DataTreeDictionary cd)
                {
                    yield return (ResolveType(cd.TryGetNode("Type"), typeNames), cd.TryGetNode("Data") as DataTreeDictionary);
                }
            }
        }
    }

    internal static (string BoneName, string Template, int Bindings) ReadDynamicBoneController(
        DataTreeDictionary slot, List<string> typeNames, string name, string parentName)
    {
        DataTreeDictionary Selector(DataTreeDictionary child) => Components(child, typeNames)
            .FirstOrDefault(c => c.Type == "[FrooxEngine]FrooxEngine.ValueField<string>" && c.Data != null).Data;
        bool IsBinding(DataTreeDictionary child) => Components(child, typeNames)
            .Any(c => c.Type.StartsWith("[FrooxEngine]FrooxEngine.DynamicField<", StringComparison.Ordinal) && c.Data != null);
        var selector = Selector(slot);
        DataTreeDictionary legacySelector = null;
        int directBindings = 0, wrappedBindings = 0;
        if (slot.TryGetNode("Children") is DataTreeList children)
        {
            foreach (var child in children.Children.OfType<DataTreeDictionary>())
            {
                if (IsBinding(child)) directBindings++;
                switch (ExtractField<string>(child.TryGetNode("Name")))
                {
                    case "Template Name":
                        legacySelector ??= Selector(child);
                        break;
                    case "Bindings" when child.TryGetNode("Children") is DataTreeList fields:
                        wrappedBindings += fields.Children.OfType<DataTreeDictionary>().Count(IsBinding);
                        break;
                }
            }
        }
        // A legacy bone may carry an unrelated string field. Its selector and bindings live in child slots.
        if (legacySelector != null && (wrappedBindings > 0 || selector == null || directBindings == 0))
            return (name, ExtractField<string>(legacySelector.TryGetNode("Value")), wrappedBindings);
        if (selector != null)
            return (parentName, ExtractField<string>(selector.TryGetNode("Value")), directBindings);
        return (name, null, directBindings + wrappedBindings);
    }

    internal const string LegacySettings = "modular_avatar/AvatarSettingsRoot";

    internal static (string Name, string Target)? SlotVariable(string type, DataTreeDictionary data)
        => type == "[FrooxEngine]FrooxEngine.DynamicReferenceVariable<[FrooxEngine]FrooxEngine.Slot>" &&
           ExtractField<string>(data?.TryGetNode("VariableName")) is string name &&
           ExtractField<object>(data.TryGetNode("Reference"))?.ToString() is string target
            ? (name, target) : null;

    private static string ResolveType(DataTreeNode typeNode, List<string> typeNames)
    {
        if (typeNode is DataTreeValue value)
        {
            object raw = value.Extract<object>();
            if (raw is int index && index >= 0 && index < typeNames.Count)
            {
                return typeNames[index];
            }
            if (raw is long longIndex && longIndex >= 0 && longIndex < typeNames.Count)
            {
                return typeNames[(int)longIndex];
            }
            if (raw is string s)
            {
                return s;
            }
        }
        return "?";
    }

    private static T ExtractField<T>(DataTreeNode node)
    {
        // Sync fields are saved as dictionaries with a "Data" entry.
        if (node is DataTreeDictionary dict)
        {
            node = dict.TryGetNode("Data");
        }
        if (node is DataTreeValue value)
        {
            try
            {
                return value.Extract<T>();
            }
            catch
            {
                return default;
            }
        }
        return default;
    }

    private static string Shorten(string typeName)
    {
        // Strip assembly-qualified noise, keep readable generic names.
        int bracket = typeName.IndexOf('[');
        string core = bracket > 0 ? typeName[..bracket] : typeName;
        return core.Length > 100 ? core[..100] : typeName.Length > 120 ? typeName[..120] : typeName;
    }
}
