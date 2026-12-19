using FrooxEngine;

namespace VrmToResonitePackage;

internal static class AvatarVariables
{
    internal const string Space = "Avatar";
    internal const string Legacy = "modular_avatar";
    internal const string Settings = Legacy + "/AvatarSettingsRoot";
    internal const string Root = Space + "/Root";
    internal const string User = Space + "/User";
    internal const string HasUser = Space + "/HasUser";
    internal const string WornLocal = Space + "/AvatarWornLocal";
    internal const string HeadPose = Space + "/HumanBonePose.head";
    internal const string HeadBone = Space + "/BodyNode.Head";
    internal const string HeadProxy = Space + "/Proxy.Head";
    internal const string FolderTag = "ResoPon/DV";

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

    internal static string LegacyPath(string path) => path switch
    {
        Root => Legacy + "/AvatarRoot",
        HasUser => Legacy + "/AvatarWorn",
        HeadBone => Legacy + "/HumanBone.head",
        HeadProxy => Legacy + "/AvatarPoseNode.Head",
        _ => Legacy + path[Space.Length..]
    };

    internal static DynamicValueVariable<T> PublishValue<T>(Slot root, string path, T value)
    {
        var variable = VariableSlot(root, path).AttachComponent<DynamicValueVariable<T>>();
        variable.Value.Value = value;
        variable.VariableName.Value = path;
        string legacyPath = LegacyPath(path);
        Alias(VariableSlot(root, legacyPath), variable).VariableName.Value = legacyPath;
        return variable;
    }

    internal static DynamicField<T> Alias<T>(Slot slot, DynamicValueVariable<T> variable)
    {
        var alias = slot.AttachComponent<DynamicField<T>>();
        alias.OverrideOnLink.Value = true;
        alias.TargetField.Target = variable.Value;
        return alias;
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

        if (path is not (Root or HeadBone or HeadProxy)) return;
        string legacyPath = LegacyPath(path);
        var alias = VariableSlot(root, legacyPath).AttachComponent<DynamicReference<Slot>>();
        alias.OverrideOnLink.Value = true;
        alias.TargetReference.Target = variable.Reference;
        alias.VariableName.Value = legacyPath;
    }
}
