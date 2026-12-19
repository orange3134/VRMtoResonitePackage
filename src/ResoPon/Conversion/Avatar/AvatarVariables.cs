using FrooxEngine;

namespace VrmToResonitePackage;

internal static class AvatarVariables
{
    internal const string Space = "Avatar";
    internal const string Legacy = "modular_avatar";
    internal const string Settings = Legacy + "/AvatarSettingsRoot";
    internal const string Root = Legacy + "/AvatarRoot";
    internal const string Worn = Space + "/AvatarWorn";
    internal const string WornLocal = Space + "/AvatarWornLocal";
    internal const string HeadPose = Space + "/HumanBonePose.head";
    internal const string HeadNode = Space + "/AvatarPoseNode.Head";
    private const string FolderTag = "ResoPon/DV";

    internal static Slot Folder(Slot root) => root.Children.FirstOrDefault(s => s.Tag == FolderTag);

    // Spaces stay on the root so drivers on sibling branches can resolve their paths.
    internal static Slot VariableSlot(Slot root, string path)
    {
        var folder = Folder(root);
        if (folder == null)
        {
            folder = root.AddSlot("<color=#00ffff>DV</color>");
            folder.Tag = FolderTag;
        }
        int separator = path.IndexOf('/');
        string name = path[..separator];
        var space = root.GetComponents<DynamicVariableSpace>().FirstOrDefault(s => s.SpaceName.Value == name)
            ?? root.AttachComponent<DynamicVariableSpace>();
        space.SpaceName.Value = name;
        space.OnlyDirectBinding.Value = true;
        return folder.FindChildOrAdd(name).FindChildOrAdd(path[(separator + 1)..]);
    }

    internal static void Reference(Slot root, string path, Slot target)
    {
        var slot = VariableSlot(root, path);
        if (slot.GetComponent<DynamicReferenceVariable<Slot>>() != null) return;
        var source = slot.AttachComponent<ReferenceField<Slot>>();
        source.Reference.Target = target;
        var variable = slot.AttachComponent<DynamicReferenceVariable<Slot>>();
        variable.VariableName.Value = path;
        variable.Reference.Target = target;
        variable.Reference.DriveFrom(source.Reference);
    }
}
