namespace VrmToResonitePackage.Vrchat;

internal readonly record struct VrchatLipSync(int Mode, string[] Shapes)
{
    internal bool UsesBlendShapes => Mode == 3;
    internal bool ParameterDriven => Mode == 4;
}

internal sealed record AuthoredFaceRenderer(VrchatBoneTarget Target, string Name, string BindingPath = null);

internal sealed record VrchatFaceDescriptor(
    VrchatLipSync LipSync, AuthoredFaceRenderer Mouth, AuthoredFaceRenderer Eyelids,
    VrchatBoneTarget LeftEye, VrchatBoneTarget RightEye, int BlinkIndex, string BlinkShape)
{
    internal bool UseMouthForExpressions => LipSync.UsesBlendShapes && Mouth != null;
    internal bool IsExpressionVisemeRenderer(bool sharedRenderer) =>
        Mouth != null && (UseMouthForExpressions || sharedRenderer);

    internal void Apply(VrchatAvatar avatar)
    {
        avatar.LeftEyeBoneTarget = LeftEye;
        avatar.RightEyeBoneTarget = RightEye;
        avatar.LeftEyeBoneName = LeftEye?.Name;
        avatar.RightEyeBoneName = RightEye?.Name;

        // FaceEmo prefers the viseme mesh, then the eyelid mesh, then the direct Body child.
        var face = UseMouthForExpressions ? Mouth : Eyelids;
        avatar.ExpressionFaceTarget = face?.Target;
        avatar.ExpressionFacePath = face == null ? "Body" : face.BindingPath;
        avatar.VisemeRendererName = Mouth?.Name;

        if (Eyelids != null && BlinkIndex >= 0)
            avatar.Blink = new VrchatBlink
            {
                MeshTarget = Eyelids.Target,
                MeshGameObjectName = Eyelids.Name,
                MeshGameObjectPath = Eyelids.BindingPath,
                BlendShapeIndex = BlinkIndex,
                BlendShapeName = BlinkShape,
            };

        // Parameter-driven FX can leave individual phonemes neutral. Keep explicit bindings for them.
        if (Mouth == null) return;
        bool namedFallback = LipSync.ParameterDriven && (Mouth.Target != null || !string.IsNullOrEmpty(Mouth.Name));
        if (!LipSync.UsesBlendShapes && !namedFallback) return;
        foreach (var (preset, index) in VrchatConstants.VisemeToVrcSlot())
        {
            var shape = LipSync.Shapes.ElementAtOrDefault(index);
            if (string.IsNullOrEmpty(shape) || shape == "-none-") continue;
            avatar.Visemes.Add(new VrchatViseme
            {
                ResonitePreset = preset,
                BlendShapeName = shape,
                MeshGameObjectName = Mouth.Name,
                MeshGameObjectPath = Mouth.BindingPath,
                MeshTarget = Mouth.Target,
                RequireNamedRenderer = namedFallback && Mouth.Target == null,
            });
        }
    }
}
