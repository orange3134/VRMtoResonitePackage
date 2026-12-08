using VrmToResonitePackage.Vrm;

internal static class VrmBlinkSnapshot
{
    private sealed record Binding(string path, string shape, int index, string side);

    public static object Capture(VrmModel model, Func<int, string> nodePath)
    {
        var bindings = new HashSet<Binding>();
        var renderers = model.MeshToNodes.Values.SelectMany(nodes => nodes).ToLookup(nodePath);
        foreach (var (preset, side) in new[] { ("blink", "Combined"), ("blinkLeft", "Left"), ("blinkRight", "Right") })
        {
            var expression = model.FindPreset(preset);
            if (expression == null) continue;
            foreach (var bind in expression.Binds)
            {
                int mesh = bind.MeshIndex, index = bind.MorphIndex;
                if (mesh < 0 || mesh >= model.MeshTargetNames.Count || index < 0 || index >= model.MeshTargetNames[mesh].Count ||
                    !model.MeshToNodes.TryGetValue(mesh, out var nodes))
                    return Unverified($"Missing {preset} mesh {mesh} or channel {index}");
                int node = bind.NodeIndex;
                if (node < 0 && nodes.Count == 1) node = nodes[0];
                if (!nodes.Contains(node) || renderers[nodePath(node)].Count() != 1)
                    return Unverified($"Missing or ambiguous {preset} renderer for mesh {mesh}");
                bindings.Add(new Binding(nodePath(node), model.MeshTargetNames[mesh][index], index, side));
            }
        }
        return new { status = "captured", bindings };
    }

    private static object Unverified(string reason) => new { status = "unverified", bindings = Array.Empty<Binding>(), reason };
}
