using System.Text.Json;
using System.Text.Json.Serialization;

namespace VrmToResonitePackage;

internal sealed class GuiSettings
{
    public string Language { get; set; }
    public string OutputDirectory { get; set; }
    public string ResonitePath { get; set; }
    public bool NoAvatar { get; set; }
    public bool FaceTracking { get; set; }
    // Disabling protection requires opting in again on each application launch.
    [JsonIgnore]
    public bool NoProtection { get; set; }
    public bool NoExpressionMenu { get; set; }
    public bool DefaultUserScale { get; set; }
    public bool KeepWorkingFiles { get; set; }
    // Keep the persisted property name so existing users retain their opt-in setting.
    public bool PromptMtoonTransparentBlendMode { get; set; }
    public bool CheckForUpdates { get; set; } = true;
    public float? ViewForward { get; set; }
    public float? ViewUp { get; set; }
    public float? NearClip { get; set; }
    public int ImportTimeoutSeconds { get; set; } = CliOptions.DefaultImportTimeoutSeconds;

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ResoPon",
        "settings.json");

    public static GuiSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                return JsonSerializer.Deserialize<GuiSettings>(File.ReadAllText(SettingsPath)) ?? new GuiSettings();
            }
        }
        catch
        {
        }
        return new GuiSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    public GuiSettings Clone() => new()
    {
        Language = Language,
        OutputDirectory = OutputDirectory,
        ResonitePath = ResonitePath,
        NoAvatar = NoAvatar,
        FaceTracking = FaceTracking,
        NoProtection = NoProtection,
        NoExpressionMenu = NoExpressionMenu,
        DefaultUserScale = DefaultUserScale,
        KeepWorkingFiles = KeepWorkingFiles,
        PromptMtoonTransparentBlendMode = PromptMtoonTransparentBlendMode,
        CheckForUpdates = CheckForUpdates,
        ViewForward = ViewForward,
        ViewUp = ViewUp,
        NearClip = NearClip,
        ImportTimeoutSeconds = ImportTimeoutSeconds
    };

    public void CopyFrom(GuiSettings other)
    {
        Language = other.Language;
        OutputDirectory = other.OutputDirectory;
        ResonitePath = other.ResonitePath;
        NoAvatar = other.NoAvatar;
        FaceTracking = other.FaceTracking;
        NoProtection = other.NoProtection;
        NoExpressionMenu = other.NoExpressionMenu;
        DefaultUserScale = other.DefaultUserScale;
        KeepWorkingFiles = other.KeepWorkingFiles;
        PromptMtoonTransparentBlendMode = other.PromptMtoonTransparentBlendMode;
        CheckForUpdates = other.CheckForUpdates;
        ViewForward = other.ViewForward;
        ViewUp = other.ViewUp;
        NearClip = other.NearClip;
        ImportTimeoutSeconds = other.ImportTimeoutSeconds;
    }

    internal void ApplyConversionDefaults(CliOptions options)
    {
        options.ResonitePath ??= ResonitePath;
        options.NoAvatar |= NoAvatar;
        options.FaceTracking |= FaceTracking;
        options.NoExpressionMenu |= NoExpressionMenu;
        options.DefaultUserScale |= DefaultUserScale;
        options.ViewForward ??= ViewForward;
        options.ViewUp ??= ViewUp;
        options.NearClip ??= NearClip;
        if (CliOptions.IsSupportedImportTimeout(ImportTimeoutSeconds))
            options.ImportTimeoutSeconds = ImportTimeoutSeconds;
    }

    public CliOptions ToCliOptions(IEnumerable<string> files)
    {
        var options = new CliOptions
        {
            OutputDirectory = string.IsNullOrWhiteSpace(OutputDirectory) ? null : Path.GetFullPath(OutputDirectory),
            NoProtection = NoProtection,
            KeepWorkingFiles = KeepWorkingFiles
        };
        ApplyConversionDefaults(options);
        foreach (string file in files)
        {
            options.InputFiles.Add(Path.GetFullPath(file));
        }
        return options;
    }
}
