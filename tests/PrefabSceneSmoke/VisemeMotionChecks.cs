using System.Text.Json;
using Elements.Core;
using FrooxEngine;
using FrooxEngine.Store;

internal static class VisemeMotionChecks
{
    public static async Task CheckPackage(Slot parent, string package, string expectations)
    {
        var expected = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(expectations));
        if (expected == null || expected.Count == 0) throw new InvalidDataException("Missing phoneme expectations");
        await PackageImporter.ImportPackage(package, parent);
        await default(ToWorld);
        var direct = parent.GetComponentsInChildren<DirectVisemeDriver>().SingleOrDefault();
        var dynamicDriver = parent.GetComponentsInChildren<DynamicVisemeDriver>().SingleOrDefault();
        if ((direct == null) == (dynamicDriver == null)) throw new InvalidDataException("Expected one viseme driver");
        Component driver = (Component)direct ?? dynamicDriver;
        var analyzer = direct?.Source.Target ?? dynamicDriver?.Source.Target;
        if (!driver.Enabled || analyzer == null || !analyzer.Enabled)
            throw new InvalidDataException("Missing active voice source");
        var skin = driver.Slot.GetComponent<SkinnedMeshRenderer>();
        for (int i = 0; i < 7200 && !skin.Mesh.IsAssetAvailable; i++) await default(NextUpdate);
        if (skin.Mesh.Asset?.Data == null) throw new InvalidDataException("Face mesh did not load: " + skin.Slot.Name);
        var weights = Enumerable.Range(0, skin.MeshBlendshapeCount)
            .ToDictionary(skin.BlendShapeName, i => skin.BlendShapeWeights.GetElement(i));

        // Replace only the analyzer signal in this in-memory instance. Leave
        // the saved driver, source influences and mesh targets connected.
        var connected = direct != null
            ? Enum.GetValues<Viseme>().Where(v => direct[v]?.Target != null)
            : dynamicDriver.Drivers.SelectMany(d => d.Sources.Select(s => s.Viseme.Value));
        var signal = connected.ToDictionary(v => v.ToString(), _ => 0f);
        if (!signal.Keys.ToHashSet().SetEquals(expected.Keys)) throw new InvalidDataException("Unexpected phoneme set");
        // Headless worlds can skip the common update that runs both driver types.
        parent.World.ForceFullUpdateCycle = true;
        analyzer.Enabled = false;
        // Silence is itself an active phoneme. A vowel aliased to it must still
        // be at rest when the expected mapping has no dedicated silence shape.
        signal["Silence"] = 1f;
        await Check("silence");
        signal["Silence"] = 0f;
        foreach (string selected in expected.Keys)
        {
            signal[selected] = 0.75f;
            await Check(selected);
            signal[selected] = 0;
        }
        await Check("reset");
        var shared = expected.GroupBy(p => p.Value).Where(g => g.Count() > 1).ToArray();
        foreach (var group in shared)
        {
            signal[group.First().Key] = 0.625f;
            signal[group.Last().Key] = 0.25f;
        }
        await Check("simultaneous");
        if (dynamicDriver != null && shared.Length > 0)
        {
            foreach (var group in shared) signal[group.Last().Key] = 0.75f;
            await Check("sum above one");
        }
        foreach (string name in expected.Keys) signal[name] = 0;
        signal["Silence"] = 1f;
        await Check("return to silence");
        Console.WriteLine($"Verified {expected.Count} phoneme outputs and reset on {skin.Slot.Name}");

        async Task Check(string selected)
        {
            await analyzer.RunSynchronouslyAsync(() =>
            {
                foreach (var (name, value) in signal) analyzer[Enum.Parse<Viseme>(name)].Value = value;
            });
            await default(ToWorld);
            for (int frame = 0; frame < 5; frame++) await default(NextUpdate);
            foreach (var group in expected.GroupBy(p => p.Value))
            {
                float wanted = dynamicDriver != null ? group.Sum(p => signal[p.Key]) : group.Max(p => signal[p.Key]);
                float actual = weights[group.Key].Value;
                if (!float.IsFinite(actual) || Math.Abs(actual - wanted) > 0.001f)
                    throw new InvalidDataException($"{selected} -> {group.Key}: expected {wanted}, got {actual}");
            }
        }
    }
}
