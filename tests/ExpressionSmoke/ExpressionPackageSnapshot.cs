using System.Text.Json;
using FrooxEngine;

// Compare authored data independently of runtime graph layout and session-local IDs.
internal static class ExpressionPackageSnapshot
{
    public static string Capture(Slot root, string artifacts)
    {
        Directory.CreateDirectory(artifacts);
        var outputs = root.FindChild("Outputs").Children.ToDictionary(
            output => OutputIdentity(output), output => new
            {
                Default = ExpressionTestFields.NeutralDefault(output),
                TrackingWeight = Value<float>(output, "TrackingWeight")
            }, StringComparer.Ordinal);
        var clips = new SortedDictionary<string, object>(StringComparer.Ordinal);
        foreach (var entry in root.FindChild("Clips").Children)
        {
            string id = ClipIdentity(entry);
            var pose = Pose(entry);
            clips.Add(id, new
            {
                Name = entry.GetComponent<ContextMenuItemSource>()?.Label.Value ?? entry.Name,
                Values = pose,
                Bindings = pose.Keys.ToArray()
            });
        }
        var tableSlot = root.FindChild("DV").FindChild("GestureTable");
        string pairPrefix = ExpressionTestFields.VariablePath(tableSlot, "");
        var table = tableSlot.ExpressionVariables<DynamicReferenceVariable<Slot>>()
            .ToDictionary(v => v.VariableName.Value[pairPrefix.Length..], v => v.Reference.Target);
        int gestureCount = (int)Math.Sqrt(table.Count);
        var keys = (from left in Enumerable.Range(0, gestureCount) from right in Enumerable.Range(0, gestureCount)
                    select $"L{left}R{right}").ToArray();
        if (gestureCount < 8 || table.Count != gestureCount * gestureCount || keys.Any(key => !table.ContainsKey(key)))
            throw new InvalidOperationException("Baseline comparison needs a complete square gesture table");
        string json = JsonSerializer.Serialize(new
        {
            Outputs = new SortedDictionary<string, object>(outputs.ToDictionary(p => p.Key, p => (object)p.Value), StringComparer.Ordinal),
            Clips = clips,
            Pairs = keys.Select(key => table[key] == null ? null : ClipIdentity(table[key])).ToArray()
        }, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(artifacts, "expressions.json"), json);
        return json;
    }

    public static SortedDictionary<string, float> Pose(Slot entry)
    {
        var values = new SortedDictionary<string, float>(StringComparer.Ordinal);
        string prefix = ExpressionTestFields.VariablePath(entry, "");
        var outputs = entry.Parent.Parent.FindChild("Outputs").Children.ToDictionary(o => Value<string>(o, "Id"));
        foreach (var variable in entry.ExpressionVariables<DynamicValueVariable<float>>())
        {
            string key = variable.VariableName.Value[prefix.Length..];
            values.Add(OutputIdentity(outputs[key]), variable.Value.Value);
        }
        return values;
    }

    private static string ClipIdentity(Slot entry) => JsonSerializer.Serialize(new {
        Name = entry.Name, Sibling = entry.Parent.Children.Where(c => c.Name == entry.Name).ToList().IndexOf(entry)
    });

    public static string OutputIdentity(Slot output)
    {
        var target = ExpressionTestFields.OutputTarget(output);
        var renderer = target.FindNearestParent<SkinnedMeshRenderer>();
        var owner = renderer ?? target.FindNearestParent<Component>();
        var system = output.Parent.Parent.Parent;
        var avatar = system.Parent;
        if (avatar.AvatarSystem() != system) throw new InvalidOperationException("Output is outside Avatar/Systems");
        var path = new Stack<string>();
        for (var slot = owner.Slot; slot != avatar; slot = slot.Parent)
        {
            if (slot == null) throw new InvalidOperationException("Output target is outside the avatar");
            int sibling = slot.Parent.Children.Where(s => s.Name == slot.Name).ToList().IndexOf(slot);
            path.Push(JsonSerializer.Serialize(new { Name = slot.Name, Sibling = sibling }));
        }
        int component = owner.Slot.GetComponents<Component>().Where(c => c.GetType() == owner.GetType()).ToList().IndexOf(owner);
        string shape = renderer == null ? "Value" : renderer.BlendShapeName(Enumerable.Range(0, renderer.BlendShapeWeights.Count)
            .Single(i => renderer.BlendShapeWeights.GetElement(i) == target));
        return JsonSerializer.Serialize(new { Path = path.ToArray(), Component = owner.GetType().FullName, Index = component, Shape = shape });
    }

    private static T Value<T>(Slot slot, string name) => slot.ExpressionVariables<DynamicValueVariable<T>>()
        .Single(v => v.VariableName.Value == ExpressionTestFields.VariablePath(slot, name)).Value.Value;
}
