using VrmToResonitePackage.Vrchat;
using Plan = VrmToResonitePackage.Vrchat.VrchatModularAvatarPlan;

internal static class ModularAvatarPlanChecks
{
    public static void Run()
    {
        var outfit = new VrchatBoneTarget("outfit", "Arm");
        var hips = new VrchatBoneTarget("outfit", "Hips");
        var body = new VrchatBoneTarget("body", "Arm");
        var first = new VrchatBoneTarget(null, "Pin", null, "first", 1);
        var second = first with { PrefabGuid = "second" };
        var identities = new Dictionary<VrchatBoneTarget, int>
            { [outfit] = 3, [hips] = 4, [body] = 1, [first] = 6, [second] = 7 };
        Plan.Node[] nodes =
        [
            new("Root", -1), new("Arm", 0), new("Hips", 1),
            new("Arm", 1), new("xHips.1", 3), new("Helper", 4),
            new("Pin", 0, MetersPerUnit: 0.01f), new("Pin", 0),
            new("Final", 0), new("Hips", 8), new("Arm", 0), new("Hips", 10)
        ];
        var plan = Plan.Create(nodes, identities, 0,
            [
                new() { SourceBoneTarget = outfit, TargetBoneTarget = body, Prefix = "x", Suffix = ".1" },
                new() { SourceBoneTarget = outfit, TargetPath = "Final" }
            ],
            [
                new() { SourceBoneTarget = first, TargetBoneTarget = hips, TargetPath = "Helper",
                        AttachmentMode = 2, MatchScale = true },
                new() { SourceName = "Helper", TargetBoneTarget = first },
                new() { SourceName = "Helper", TargetPath = "$$AVATAR", AttachmentMode = 4 },
                new() { SourceBoneTarget = second, TargetPath = "Final/Hips/Helper", AttachmentMode = 3 },
                new() { SourceName = "Pin", SourceBoneTarget = first with { PrefabGuid = "missing" }, TargetPath = "" },
                new() { SourceName = "Pin", TargetPath = "Arm/Hips" }
            ]);
        if (plan.Merges[0].Mappings[4] != 2 || plan.Merges[1].Mappings[2] != 9 ||
            !plan.Merges[0].Edits.SequenceEqual([new Plan.Reparent(5, 2), new Plan.Remove(4), new Plan.Remove(3)]) ||
            !plan.Merges[1].Edits.SequenceEqual([new Plan.Reparent(5, 9), new Plan.Remove(2), new Plan.Remove(1)]) ||
            identities[hips] != 4 || nodes[5].Parent != 4)
            throw new Exception("Nested merges must forward identities and move helpers before consuming their bones.");
        if (!plan.Proxies.SequenceEqual([new Plan.Proxy(6, 5, true, true, 0.01f),
                new(5, 0, true, false, null), new(7, 5, false, true, null), new(6, 11, false, false, null)]))
            throw new Exception("Proxy paths must follow merges, keep duplicate occurrences distinct and reject cycles.");

        var retained = Plan.Create(
            [new("Root", -1), new("Arm", 0), new("Hips", 1), new("Arm", 0), new("Hips", 3, HasRenderer: true)],
            identities, 0,
            [new() { SourceBoneTarget = outfit, TargetBoneTarget = body }],
            [new() { SourceName = "Hips", TargetPath = "Arm/Hips" }]);
        if (retained.Merges.Single().Mappings[4] != 2 || retained.Merges.Single().Edits.Count != 0 ||
            retained.Proxies.Count != 0)
            throw new Exception("Retain renderer branches after mapping and skip ambiguous destination paths.");

        var ordered = Plan.Create(
            [
                new("Root", -1), new("Body", 0), new("Ear", 1, SiblingIndex: 1),
                new("Eye", 1, SiblingIndex: 0), new("Outfit", 0), new("Ribbon", 4, SiblingIndex: 2),
                new("Eye", 4, SiblingIndex: 1), new("Flower", 4, SiblingIndex: 0),
                new("Final", 0), new("Hair", 8)
            ], new Dictionary<VrchatBoneTarget, int> { [outfit] = 4, [body] = 1 }, 0,
            [
                new() { SourceBoneTarget = outfit, TargetBoneTarget = body },
                new() { SourceBoneTarget = body, TargetName = "Final" }
            ], []);
        if (!ordered.Merges[0].Edits.OfType<Plan.Reparent>().SequenceEqual([new(7, 1), new(5, 1)]) ||
            !ordered.Merges[1].Edits.OfType<Plan.Reparent>().SequenceEqual([new(3, 8), new(2, 8), new(7, 8), new(5, 8)]))
            throw new Exception("Moved siblings must follow Unity order across chained merges without interleaving existing children.");
    }
}
