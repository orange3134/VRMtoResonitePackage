using FrooxEngine;

namespace VrmToResonitePackage;

internal static class VrmMetadataSetup
{
    private const string VrmMetadataNamespace = "vrm";
    private const string VrmMetaVariable = VrmMetadataNamespace + "/meta";

    public static void Apply(Slot root, AvatarModel vrm)
    {
        if (string.IsNullOrWhiteSpace(vrm.MetaJson))
        {
            return;
        }

        License license = root.GetComponent<License>() ?? root.AttachComponent<License>();
        license.RequireCredit.Value = true;
        license.CreditString.Value = vrm.MetaJson;
        license.CanExport.Value = false;

        Slot metadataSlot = AvatarVariables.VariableSlot(root, VrmMetaVariable);
        DynamicField<string> variable = metadataSlot.GetComponents<DynamicField<string>>()
            .FirstOrDefault(v => string.Equals(v.VariableName.Value, VrmMetaVariable, StringComparison.Ordinal))
            ?? metadataSlot.AttachComponent<DynamicField<string>>();
        variable.VariableName.Value = VrmMetaVariable;
        variable.TargetField.Target = license.CreditString;
        variable.OverrideOnLink.Value = true;
    }
}
