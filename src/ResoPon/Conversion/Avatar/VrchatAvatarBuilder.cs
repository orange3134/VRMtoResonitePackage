using Elements.Core;
using FrooxEngine;
using VrmToResonitePackage.Expressions;
using VrmToResonitePackage.Vrchat;
using ResoPon.Contracts;

namespace VrmToResonitePackage;

internal sealed class VrchatAvatarBuilder
{
    private readonly Slot root;
    private readonly Slot assets;
    private readonly AvatarModel model;
    private readonly IReadOnlyDictionary<int, Slot> nodes;
    private readonly BlendshapeResolver resolver;
    private readonly Dictionary<ExpressionBinding, float> initial;
    private readonly float3? viewPosition;

    internal VrchatAvatarBuilder(Slot root, Slot assets, AvatarModel model, IReadOnlyDictionary<int, Slot> nodes,
        float3? viewPosition, BlendshapeResolver resolver)
    {
        this.root = root;
        this.assets = assets;
        this.model = model;
        this.nodes = nodes;
        this.viewPosition = viewPosition;
        this.resolver = resolver;
        initial = resolver.ApplyBaseExpressionDefaults(model.BaseExpressionInitialValues);
        foreach (var entry in model.BlinkInitialValues) initial[entry.Key] = entry.Value;
        resolver.ApplyInitialOverrides(model.BlinkInitialValues, updateBaseline: true);
    }

    internal async Task BuildAsync(ConversionOptions options, Func<MaterialInput> projectMaterials, Action applySceneState,
        Func<Slot, float> metersPerUnit = null, IReadOnlyDictionary<Slot, IReadOnlyList<Slot>> childOrder = null,
        ConversionProfile profile = null)
    {
        var attach = SpringBoneSetup.Prepare(root, model, nodes, metersPerUnit, childOrder);
        if (!options.NoAvatar)
        {
            Converter.Report(ConversionStage.BuildingRig);
            Console.WriteLine("アバターをセットアップ中...");
            var setup = AvatarSetupOptions.From(options);
            setup.ViewPosition = viewPosition;
            setup.RigViewpoint = model.RigViewpoint;
            AvatarSetup.Build(root, assets, model, setup, resolver, nodes);
            profile?.Mark("avatar-setup");
        }
        Converter.Report(ConversionStage.ConvertingMaterials);
        using (var materials = projectMaterials())
            await VrchatMaterialBuilder.Apply(root, assets, materials, options.TransparentCutoutMaterials,
                options.EditorCutoutMaterialIndices);
        profile?.Mark("materials");
        if (!options.NoAvatar)
        {
            await AvatarSetup.ApplyFirstPersonAutoAsync(root, assets, model, nodes);
            profile?.Mark("first-person");
        }
        applySceneState();
        Converter.Report(ConversionStage.BuildingPhysics);
        attach();
        resolver.ApplyInitialOverrides(initial);
        profile?.Mark("physics-and-scene-state");

        if (!options.NoAvatar)
        {
            Converter.Report(ConversionStage.BuildingExpressions);
            var fx = model.FxExpressions;
            VrchatExpressionDetection.FilterFaceCurves(fx,
                resolver.ExpressionFaceValues(fx.Clips.SelectMany(c => c.Curves).Select(c => c.Binding)));
            await ExpressionSystemSetup.BuildAsync(root, fx, resolver.ResolveExpression,
                !options.NoExpressionMenu, resolver.InitialWeight);
        }
        profile?.Mark("expressions");
    }
}
