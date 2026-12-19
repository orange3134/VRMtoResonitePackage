using Elements.Core;
using FrooxEngine;
using FrooxEngine.CommonAvatar;
using Renderite.Shared;

// Portions adapted from modular-avatar-resonite; see THIRD-PARTY-NOTICES.md.
namespace VrmToResonitePackage;

/// <summary>
/// Keeps imported renderers hidden until all of their meshes are available on the client.
/// A head-tracked thumbnail remains visible while the assets are loading.
/// </summary>
internal static class MeshLoadingSetup
{
    private const string MeshNotLoadedVariable = AvatarVariables.Space + "/MeshNotLoaded";
    public static async Task Apply(Slot root)
    {
        List<MeshRenderer> renderers = root.GetComponentsInChildren<MeshRenderer>()
            .Where(renderer => renderer.Mesh.Target != null &&
                !IsSystemVoiceRangeVisual(renderer))
            .ToList();
        if (renderers.Count == 0)
        {
            return;
        }

        AvatarSetup.EnsureAvatarSettingsRoot(root);
        PublishHeadPose(root);

        Slot system = AvatarSetup.EnsureAvatarSystemRoot(root);
        Slot loadCheck = system.AddSlot("Mesh loaded check");
        MeshRendererLoadStatus loadStatus = loadCheck.AttachComponent<MeshRendererLoadStatus>();
        DynamicValueVariable<bool> loadVariable = AvatarVariables.VariableSlot(root, MeshNotLoadedVariable)
            .AttachComponent<DynamicValueVariable<bool>>();
        loadVariable.Value.Value = false;

        string legacyPath = AvatarVariables.LegacyPath(MeshNotLoadedVariable);
        var alias = AvatarVariables.Alias(AvatarVariables.VariableSlot(root, legacyPath), loadVariable);
        PublishWhileLoading(loadCheck, MeshNotLoadedVariable, loadVariable.VariableName);
        PublishWhileLoading(alias.Slot, legacyPath, alias.VariableName);

        void PublishWhileLoading(Slot host, string path, IField<string> name)
        {
            var driver = host.AttachComponent<BooleanValueDriver<string>>();
            driver.FalseValue.Value = path;
            driver.TrueValue.Value = null;
            driver.TargetField.Target = name;
            driver.State.DriveFrom(loadStatus.IsLoaded);
        }

        Slot loadingDisplay = system.AddSlot("Avatar Loading Display");
        Slot standIn = await LoadingStandInSetup.BuildAsync(loadingDisplay);

        foreach (MeshRenderer renderer in renderers)
        {
            loadStatus.Renderers.Add().Target = renderer;
            if (renderer.EnabledField.IsDriven) continue;
            DynamicValueVariableDriver<bool> driver = renderer.Slot.AttachComponent<DynamicValueVariableDriver<bool>>();
            driver.VariableName.Value = MeshNotLoadedVariable;
            driver.DefaultValue.Value = renderer.Enabled;
            driver.Target.Target = renderer.EnabledField;
        }

        DynamicValueVariableDriver<bool> standInDriver = loadingDisplay.AttachComponent<DynamicValueVariableDriver<bool>>();
        BooleanValueDriver<bool> invertDriver = loadingDisplay.AttachComponent<BooleanValueDriver<bool>>();
        invertDriver.TargetField.Target = standIn.ActiveSelf_Field;
        invertDriver.FalseValue.Value = true;
        invertDriver.TrueValue.Value = false;
        standInDriver.VariableName.Value = MeshNotLoadedVariable;
        standInDriver.Target.Target = invertDriver.State;
        standInDriver.DefaultValue.Value = true;
    }

    private static bool IsSystemVoiceRangeVisual(MeshRenderer renderer)
    {
        AvatarVoiceRangeVisualizer visualizer =
            renderer.Slot.Parent?.GetComponent<AvatarVoiceRangeVisualizer>();
        return visualizer?.VisualRoot.Target == renderer.Slot;
    }

    private static void PublishHeadPose(Slot root)
    {
        BipedRig rig = root.GetComponentsInChildren<BipedRig>()
            .FirstOrDefault(candidate => candidate.IsBiped && candidate[BodyNode.Head] != null);
        Slot head = rig?[BodyNode.Head];
        if (head == null)
        {
            UniLog.Warning($"{AvatarVariables.HeadBone} and {AvatarVariables.HeadPose} could not be configured because the head bone was not found.");
            return;
        }

        AvatarVariables.Reference(root, AvatarVariables.HeadBone, head);
        string legacyBone = AvatarVariables.LegacyPath(AvatarVariables.HeadBone);
        DynamicReferenceVariable<Slot> bone = AvatarVariables.VariableSlot(root, legacyBone)
            .AttachComponent<DynamicReferenceVariable<Slot>>();
        bone.VariableName.Value = legacyBone;
        bone.OverrideOnLink.Value = true;
        bone.Reference.Target = head;

        var pose = AvatarVariables.PublishValue(root, AvatarVariables.HeadPose, head.LocalToGlobal);
        pose.OverrideOnLink.Value = true;

        AvatarPoseNode poseNode = root.GetComponentsInChildren<AvatarPoseNode>()
            .FirstOrDefault(candidate => candidate.Node.Value == BodyNode.Head);
        if (poseNode != null)
        {
            AvatarVariables.Reference(root, AvatarVariables.HeadProxy, poseNode.Slot);
            AvatarVariables.Reference(root, AvatarVariables.LegacyPath(AvatarVariables.HeadProxy), poseNode.Slot);
        }
    }
}
