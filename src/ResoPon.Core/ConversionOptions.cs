namespace VrmToResonitePackage;

/// <summary>Inputs and settings for one conversion batch, independent of the caller's user interface.</summary>
public class ConversionOptions
{
    public const int DefaultImportTimeoutSeconds = 300;
    public List<string> InputFiles { get; } = new();
    public string OutputDirectory { get; set; }
    public string WorkingDirectory { get; set; }
    public string PreviousOutputsFile { get; set; }
    public bool NoAvatar { get; set; }
    public bool FaceTracking { get; set; }
    public bool NoProtection { get; set; }
    public bool NoExpressionMenu { get; set; }
    public bool DefaultUserScale { get; set; }
    public bool KeepWorkingFiles { get; set; }
    public float? ViewForward { get; set; }
    public float? ViewUp { get; set; }
    public float? NearClip { get; set; }
    public double ImportTimeoutSeconds { get; set; } = DefaultImportTimeoutSeconds;
    public HashSet<string> TransparentCutoutMaterials { get; } = new(StringComparer.Ordinal);
    public HashSet<int> EditorCutoutMaterialIndices { get; } = new();
    public string AvatarName { get; set; }
    public Vrchat.AvatarCandidateId AvatarId { get; set; }
}
