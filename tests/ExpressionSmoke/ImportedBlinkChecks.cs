using FrooxEngine;
using FrooxEngine.CommonAvatar;
using FrooxEngine.FinalIK;
using Renderite.Shared;
using System.Security.Cryptography;
using System.Text.Json;
using static ExpressionTestFields;

internal static class ImportedBlinkChecks
{
    internal sealed record Binding(string Side, string Renderer, string[] RendererPath, int ShapeIndex, string Shape, float[] Samples);

    public static async Task Inspect(Slot parent, string package, string artifacts)
    {
        using var input = File.OpenRead(package);
        string packageSha256 = Convert.ToHexStringLower(SHA256.HashData(input));
        var avatar = parent.AddSlot("Blink inspection");
        await PackageImporter.ImportPackage(package, avatar);
        await default(ToWorld);
        var rigs = avatar.GetComponentsInChildren<BipedRig>();
        if (rigs.Count == 0)
            throw new InvalidDataException("Imported package has no avatar rig");
        var rig = rigs.Count == 1 ? rigs[0] : null;
        var avatarRoot = rig?.Slot;
        var solvers = avatarRoot?.GetComponents<VRIK>();
        var modelRoot = solvers?.Count == 1 ? PathFrom(avatarRoot, solvers[0].Solver.BoneReferences.root.Target) : null;
        var rigPaths = new { hips = PathFrom(avatarRoot, rig?.TryGetBone(BodyNode.Hips)),
            head = PathFrom(avatarRoot, rig?.TryGetBone(BodyNode.Head)) };
        var rendererPaths = avatar.GetComponentsInChildren<SkinnedMeshRenderer>()
            .ToDictionary(renderer => renderer, renderer => PathFrom(avatarRoot, renderer.Slot));
        EquipAvatar(avatar);
        for (int i = 0; i < 180; i++) await default(NextUpdate);
        var root = avatar.FindExpressionRoot();
        if (root != null) await ImportedGestureAvatarChecks.WaitForExpressionMeshes(root);
        var bindings = await Run(avatar, root, rendererPaths);
        var report = new { packageSha256, status = bindings.Count == 0 ? "absent" : "verified",
            poses = new[] { "open", "left", "right", "both", "reopened" }, bindings,
            modelRoot, rigPaths, rendererPaths = rendererPaths.Values };
        using var output = new FileStream(Path.Combine(artifacts, "blink.json"), FileMode.CreateNew);
        JsonSerializer.Serialize(output, report, new JsonSerializerOptions { WriteIndented = true });
    }

    private static string[] PathFrom(Slot root, Slot slot)
    {
        if (root == null) return null;
        var path = new Stack<string>();
        while (slot != root)
        {
            if (slot == null || string.IsNullOrEmpty(slot.Name) || slot.Name.Contains('/')) return null;
            path.Push(slot.Name);
            slot = slot.Parent;
        }
        return path.ToArray();
    }

    // Exercise saved native links before the fixed-pose replay disconnects tracking.
    public static async Task<List<Binding>> Run(Slot avatar, Slot expressions,
        IReadOnlyDictionary<SkinnedMeshRenderer, string[]> rendererPaths = null)
    {
        var bindings = new List<Binding>();
        foreach (var driver in avatar.GetComponentsInChildren<EyeLinearDriver>())
        {
            if (driver.Eyes.Count == 0) continue;
            var manager = driver.EyeManager.Target ?? throw new Exception("Missing saved EyeManager");
            manager.MinBlinkInterval.Value = manager.MaxBlinkInterval.Value = 1000000;
            var targets = driver.Eyes.Select(eye =>
            {
                var output = expressions?.FindChild("Outputs")?.Children.SingleOrDefault(o =>
                    o.ExpressionVariables<DynamicReferenceVariable<ISyncRef>>().Any(v =>
                        v.VariableName.Value == "ExpressionSystem.Output/OriginalDriver" && v.Reference.Target == eye.OpenCloseTarget));
                var field = output == null ? eye.OpenCloseTarget.Target : OutputTarget(output);
                var renderer = field?.FindNearestParent<SkinnedMeshRenderer>()
                    ?? throw new InvalidDataException("Blink target does not resolve to a skinned mesh");
                int index = Enumerable.Range(0, renderer.BlendShapeWeights.Count).Single(i => renderer.BlendShapeWeights.GetElement(i) == field);
                float tolerance = .005f * Math.Abs(eye.ClosedState.Value - eye.OpenState.Value);
                return (eye, field, renderer, index, tolerance, samples: new List<float>());
            }).ToArray();
            foreach (var (left, right) in new[] { (0f, 0f), (1f, 0f), (0f, 1f), (1f, 1f), (0f, 0f) })
            {
                manager.LeftEyeCloseOverride.Value = left; manager.RightEyeCloseOverride.Value = right;
                for (int i = 0; i < 30; i++) await default(NextUpdate);
                foreach (var (eye, field, _, _, tolerance, samples) in targets)
                {
                    float close = eye.Side.Value switch
                    {
                        EyeSide.Left => manager.LeftEyeClose.Value,
                        EyeSide.Right => manager.RightEyeClose.Value,
                        _ => manager.CombinedEyeClose.Value,
                    };
                    float input = Math.Clamp((close - eye.MinInputCloseness.Value) /
                        (eye.MaxInputCloseness.Value - eye.MinInputCloseness.Value), 0, 1);
                    float expected = eye.OpenState.Value + (eye.ClosedState.Value - eye.OpenState.Value) * input;
                    if (!eye.OpenCloseTarget.IsLinkValid || !float.IsFinite(expected) || !float.IsFinite(field.Value) ||
                        Math.Abs(field.Value - expected) > tolerance)
                        throw new Exception($"Saved {eye.Side.Value} blink did not reach mesh: {field.Value} != {expected}");
                    samples.Add(field.Value);
                }
            }
            foreach (var (eye, _, renderer, index, tolerance, samples) in targets)
            {
                if (Math.Abs(samples[3] - samples[0]) <= tolerance || Math.Abs(samples[4] - samples[0]) > tolerance)
                    throw new InvalidDataException($"Blink weight did not close and reopen on {renderer.Slot.Name}[{index}]");
                bindings.Add(new(eye.Side.Value.ToString(), renderer.Slot.Name, rendererPaths?.GetValueOrDefault(renderer),
                    index, renderer.BlendShapeName(index), samples.ToArray()));
            }
        }
        string required = Environment.GetEnvironmentVariable("RESOPON_TEST_EXPECTED_BLINK_BINDINGS");
        if (required != null && (!int.TryParse(required, out int expectedCount) || expectedCount < 0 || bindings.Count != expectedCount))
            throw new Exception($"Expected {required} saved blink bindings, found {bindings.Count}");
        Console.WriteLine($"Saved native blink bindings verified: {bindings.Count}");
        return bindings;
    }
}
