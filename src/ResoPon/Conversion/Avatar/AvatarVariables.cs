using System.Runtime.CompilerServices;
using FrooxEngine;

namespace VrmToResonitePackage;

internal static class AvatarVariables
{
    internal const string Space = "Avatar";
    internal const string Legacy = "modular_avatar";
    internal const string Root = Space + "/Root";
    internal const string HasUser = Space + "/HasUser";
    internal const string HasLocalUser = Space + "/HasLocalUser";
    internal const string HeadPose = Space + "/HumanBonePose.head";
    internal const string HeadProxy = Space + "/Proxy.Head";
    internal const string Systems = Space + "/Systems";
    internal const string Settings = Space + "/Settings";

    private static readonly ConditionalWeakTable<Slot, Slot> Folders = new();

    internal static Slot Folder(Slot root) => Folders.TryGetValue(root, out var folder) ? folder : null;

    internal static Slot FindReference(Slot root, string path) =>
        Folder(root)?.GetComponentInChildren((DynamicReferenceVariable<Slot> v) => v.VariableName.Value == path)
            ?.Reference.Target;

    // Spaces stay on the root so drivers on sibling branches can resolve their paths.
    internal static Slot VariableSlot(Slot root, string path)
    {
        var folder = Folders.GetValue(root, static avatar => avatar.AddSlot("<color=#00ffff>DV</color>"));
        int separator = path.IndexOf('/');
        string name = path[..separator];
        var space = root.GetComponents<DynamicVariableSpace>().FirstOrDefault(s => s.SpaceName.Value == name)
            ?? root.AttachComponent<DynamicVariableSpace>();
        space.SpaceName.Value = name;
        space.OnlyDirectBinding.Value = true;
        return folder.FindChildOrAdd(name).FindChildOrAdd(path[(separator + 1)..]);
    }

    internal static DynamicValueVariable<T> PublishValue<T>(Slot root, string path, T value)
    {
        var variable = VariableSlot(root, path).AttachComponent<DynamicValueVariable<T>>();
        variable.Value.Value = value;
        variable.VariableName.Value = path;
        return variable;
    }

    internal static DynamicField<T> Alias<T>(Slot slot, DynamicValueVariable<T> variable)
    {
        var alias = slot.AttachComponent<DynamicField<T>>();
        alias.OverrideOnLink.Value = true;
        alias.TargetField.Target = variable.Value;
        return alias;
    }

    internal static void Reference(Slot root, string path, Slot target, string legacyPath = null)
    {
        var slot = VariableSlot(root, path);
        if (slot.GetComponent<DynamicReferenceVariable<Slot>>() != null) return;
        var source = slot.AttachComponent<ReferenceField<Slot>>();
        source.Reference.Target = target;
        var variable = slot.AttachComponent<DynamicReferenceVariable<Slot>>();
        variable.VariableName.Value = path;
        variable.Reference.Target = target;
        variable.Reference.DriveFrom(source.Reference);

        if (legacyPath == null) return;
        var alias = VariableSlot(root, legacyPath).AttachComponent<DynamicReference<Slot>>();
        alias.OverrideOnLink.Value = true;
        alias.TargetReference.Target = variable.Reference;
        alias.VariableName.Value = legacyPath;
    }
}
