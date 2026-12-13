using Elements.Core;

namespace VrmToResonitePackage;

/// <summary>Tunable knobs for the avatar setup; defaults match typical VRM avatars.</summary>
internal sealed class AvatarSetupOptions
{
    internal static AvatarSetupOptions From(ConversionOptions options)
    {
        var setup = new AvatarSetupOptions
        {
            FaceTracking = options.FaceTracking,
            Protect = !options.NoProtection,
            DefaultUserScale = options.DefaultUserScale,
            ViewForward = options.ViewForward,
            ViewUp = options.ViewUp,
        };
        if (options.NearClip.HasValue) setup.NearClip = options.NearClip.Value;
        return setup;
    }

    public bool FaceTracking { get; set; }
    public bool Protect { get; set; } = true;

    /// <summary>Forward offset in meters. Null uses the default for the viewpoint source.</summary>
    public float? ViewForward { get; set; }

    /// <summary>Upward offset in meters. Null uses the default for the viewpoint source.</summary>
    public float? ViewUp { get; set; }

    /// <summary>Authored viewpoint in world space. Explicit offsets are added without automatic eye offsets.</summary>
    public float3? ViewPosition { get; set; }
    internal Vrchat.VrchatViewpoint RigViewpoint { get; set; }

    /// <summary>AvatarRenderSettings near clip distance. Zero or negative disables the override.</summary>
    public float NearClip { get; set; } = 0.075f;

    /// <summary>
    /// Attach a DefaultUserScale component so the wearer is shrunk to the avatar's real size
    /// (DefaultScale = AvatarHeight / Resonite's 1.75m default height) instead of the avatar
    /// being stretched up to the player's height.
    /// </summary>
    public bool DefaultUserScale { get; set; }
}
