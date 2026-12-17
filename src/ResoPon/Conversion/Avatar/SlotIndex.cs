using FrooxEngine;

namespace VrmToResonitePackage;

/// <summary>Builds a name -> slot index over an imported hierarchy (first occurrence wins).</summary>
internal static class SlotIndex
{
    public static Dictionary<string, Slot> Build(Slot root)
    {
        var index = new Dictionary<string, Slot>();
        void Walk(Slot slot)
        {
            string name = slot.Name ?? "";
            if (!index.ContainsKey(name))
            {
                index[name] = slot;
            }
            foreach (Slot child in slot.Children)
            {
                Walk(child);
            }
        }
        Walk(root);
        return index;
    }
}
