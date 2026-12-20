using System.Security.Cryptography;
using System.Text.Json;
using FrooxEngine;

namespace VrmToResonitePackage.Vrchat;

/// <summary>Opt-in conversion evidence. Never attach diagnostics to the exported avatar.</summary>
internal sealed class VrchatMergeTrace(VrchatAvatar avatar, IReadOnlyDictionary<Slot, string> models)
{
    private sealed record Entry(int Index, string[] SourcePath, string Occurrence, string SourceGuid,
        string Action, string[] DestinationPath, Slot Target);

    private readonly List<Entry> entries = [];
    private readonly List<string> warnings = [];

    public void Capture(Slot[] slots, VrchatModularAvatarPlan.Node[] nodes, VrchatModularAvatarPlan plan)
    {
        // The plan indexes the original tree. Remember identities before Destroy
        // and follow successive merges even when a destination is itself removed.
        var redirects = new Dictionary<int, int>();
        var moved = new HashSet<int>();
        var removed = new HashSet<int>();
        foreach (var step in plan.Merges)
        {
            if (step.Warning != null) warnings.Add(step.Warning);
            foreach (var (source, target) in step.Mappings) redirects[source] = target;
            foreach (var edit in step.Edits)
                if (edit is VrchatModularAvatarPlan.Reparent) moved.Add(edit.Source);
                else if (edit is VrchatModularAvatarPlan.Remove) removed.Add(edit.Source);
        }

        string[] PathOf(int index)
        {
            var path = new Stack<string>();
            for (; index > 0; index = nodes[index].Parent) path.Push(nodes[index].Name ?? "");
            return path.ToArray();
        }

        var affected = new bool[slots.Length];
        for (int i = 1; i < slots.Length; i++)
        {
            affected[i] = redirects.ContainsKey(i) || moved.Contains(i) || affected[nodes[i].Parent];
            if (!affected[i]) continue;
            int destination = i;
            var seen = new HashSet<int>();
            while (redirects.TryGetValue(destination, out int next))
            {
                if (!seen.Add(destination)) throw new InvalidDataException("Cyclic Merge Armature trace");
                destination = next;
            }
            string occurrence = models.GetValueOrDefault(slots[i]);
            string guid = occurrence == null ? null : avatar.FindFbx(occurrence)?.OriginalGuid ?? occurrence;
            string action = removed.Contains(i) ? "merged" : redirects.ContainsKey(i) ? "retained" :
                moved.Contains(i) ? "reparented" : "descendant";
            entries.Add(new(i, PathOf(i), occurrence, guid, action, PathOf(destination), slots[destination]));
        }
    }

    public void Write(Slot root, string package)
    {
        // Resolve the same Slot objects after hierarchy cleanup, IK insertion and
        // final sibling ordering. An absent node must never resolve by its name.
        var targets = entries.Select(e => e.Target).ToHashSet();
        var ids = new Dictionary<Slot, string>();
        void Visit(Slot parent, string id)
        {
            if (targets.Contains(parent)) ids.Add(parent, id);
            int index = 0;
            foreach (Slot child in parent.Children) Visit(child, id + "/" + index++);
        }
        if (targets.Count != 0) Visit(root, "r");
        string[] SavedPath(Slot slot)
        {
            if (!ids.ContainsKey(slot)) return null;
            var path = new Stack<string>();
            for (; slot != root; slot = slot.Parent) path.Push(slot.Name ?? "");
            return path.ToArray();
        }
        using var input = File.OpenRead(package);
        using var output = new FileStream(package + ".merges.json", FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(output, new
        {
            format = "resopon.modular-avatar-merges", schemaVersion = 1,
            packageSha256 = Convert.ToHexStringLower(SHA256.HashData(input)), warnings,
            entries = entries.Select(e => new
            {
                e.Index, e.SourcePath, e.Occurrence, e.SourceGuid, e.Action, e.DestinationPath,
                target = ids.GetValueOrDefault(e.Target), targetPath = SavedPath(e.Target)
            })
        }, JsonSerializerOptions.Web);
    }
}
