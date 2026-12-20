using FrooxEngine;
using VrmToResonitePackage;

// Keep the IWorldElement generic constraint off the top-level Program type.
// Program must load before Main can register the external Resonite DLL resolver.
internal static class ExpressionTestFields
{
    public static Slot AvatarSystem(this Slot avatar) =>
        avatar.GetComponentInChildren((DynamicReferenceVariable<Slot> v) =>
            v.VariableName.Value == "Avatar/Systems" && v.Reference.Target?.Parent == avatar)
            ?.Reference.Target ?? throw new InvalidOperationException("Missing Avatar/Systems reference");

    public static Slot FindExpressionRoot(this Slot avatar) => avatar.AvatarSystem().FindChild("Expressions");

    public static (int Left, int Right) Gestures(Slot slot)
    {
        int Read(string hand) => slot.ExpressionVariables<DynamicValueVariable<int>>()
            .Single(v => v.VariableName.Value == VariablePath(slot, "State.Gesture." + hand)).Value.Value;
        return (Read("Left"), Read("Right"));
    }

    public static bool HandGesturesAllowed(Slot slot, string hand) => slot.ExpressionVariables<DynamicValueVariable<bool>>()
        .Single(v => v.VariableName.Value == VariablePath(slot, "Config.AllowHandGesture." + hand)).Value.Value;
    public static bool BothHandsAllowed(Slot slot) => HandGesturesAllowed(slot, "Left") && HandGesturesAllowed(slot, "Right");
    public static bool NoHandsAllowed(Slot slot) => !HandGesturesAllowed(slot, "Left") && !HandGesturesAllowed(slot, "Right");
    public static bool ContextMenuSelected(Slot slot) => slot.ExpressionVariables<DynamicValueVariable<bool>>()
        .Single(v => v.VariableName.Value == "ExpressionSystem/State.ContextMenuSelected").Value.Value;

    // Prepare permissions without depending on removed public setter APIs.
    // The standard space write also updates bound Dynamic Inputs synchronously.
    public static void SetHandGesturesAllowed(Slot slot, bool value, string hand = null)
    {
        var space = slot.GetComponentInParents<DynamicVariableSpace>();
        foreach (string side in hand == null ? new[] { "Left", "Right" } : new[] { hand })
            if (space.TryWriteValue("Config.AllowHandGesture." + side, value) != DynamicVariableWriteResult.Success)
                throw new InvalidOperationException("Permission variable not writable: " + side);
    }

    // Parenting below UserRoot alone is not equip. Exercise the identification's real equip hook.
    public static void EquipAvatar(Slot avatar)
    {
        var equipSlot = avatar.GetComponent<FrooxEngine.CommonAvatar.AvatarObjectSlot>()
            ?? avatar.AttachComponent<FrooxEngine.CommonAvatar.AvatarObjectSlot>();
        avatar.AvatarSystem().FindChild("Avatar Root Identification")
            .GetComponent<FrooxEngine.CommonAvatar.AvatarUserReferenceAssigner>().OnEquip(equipSlot);
    }

    public static string VariablePath(Slot slot, string name)
    {
        var space = slot.GetComponentInParents<DynamicVariableSpace>();
        if (slot.Parent == space.Slot.FindChild("DV") && slot.Name == "GestureTable")
            return space.SpaceName.Value + "/GestureTable." + name;
        return space.SpaceName.Value + "/" + name;
    }

    public static List<T> ExpressionVariables<T>(this Slot context) where T : Component
    {
        var space = context.GetComponentInParents<DynamicVariableSpace>();
        var variables = space.Slot.FindChild("DV").GetComponentsInChildren<T>();
        string prefix = VariablePath(context, "");
        return variables.Where(variable =>
            ((IField<string>)variable.GetType().GetField("VariableName").GetValue(variable))
                .Value.StartsWith(prefix, StringComparison.Ordinal)).ToList();
    }

    public static IField<float> OutputTarget(Slot output)
    {
        var result = output.ExpressionVariables<DynamicField<float>>()
            .Single(v => v.VariableName.Value == VariablePath(output, "Result")).TargetField.Target;
        if (result.Parent is SmoothValue<float> smooth) result = smooth.Value.Target;
        return result.Parent is DynamicBlendShapeDriver.BlendShape shape ? shape._drive.Target : result;
    }

    public static DynamicValueVariable<float> BindingVariable(Slot bindings, Slot output)
    {
        string id = output.ExpressionVariables<DynamicValueVariable<string>>()
            .Single(v => v.VariableName.Value == VariablePath(output, "Id")).Value.Value;
        return bindings.ExpressionVariables<DynamicValueVariable<float>>()
            .Single(v => v.VariableName.Value == VariablePath(bindings, id));
    }

    public static bool TryReadSelectedValue(Slot output, out float value)
    {
        value = 0;
        var current = Reference<Slot>(output.Parent.Parent.FindChild("API").FindChild("Internal"), "State.CurrentExpression");
        if (current == null) return false;
        string id = output.ExpressionVariables<DynamicValueVariable<string>>()
            .Single(v => v.VariableName.Value == VariablePath(output, "Id")).Value.Value;
        return current.GetComponent<DynamicVariableSpace>().TryReadValue(id, out value);
    }

    public static float? NeutralDefault(Slot output) => output.ExpressionVariables<DynamicValueVariable<float>>()
        .SingleOrDefault(v => v.VariableName.Value == VariablePath(output, "Default"))?.Value.Value;
    public static float FallbackValue(Slot output) => NeutralDefault(output) ??
        output.ExpressionVariables<DynamicValueVariable<float>>()
            .Single(v => v.VariableName.Value == VariablePath(output, "Base")).Value.Value;
    public static float SelectedValue(Slot output) => TryReadSelectedValue(output, out float value) ? value : FallbackValue(output);
    public static T Reference<T>(Slot slot, string name) where T : class, IWorldElement =>
        slot.ExpressionVariables<DynamicReferenceVariable<T>>()
            .Single(v => v.VariableName.Value == ExpressionTestFields.VariablePath(slot, name)).Reference.Target;
}
