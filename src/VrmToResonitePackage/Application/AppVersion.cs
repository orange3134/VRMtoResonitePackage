using System.Reflection;

namespace VrmToResonitePackage;

/// <summary>
/// SemVer shared by the console, conversion log, GUI and Unity release.
/// </summary>
internal static class AppVersion
{
    public static string Display { get; } = Resolve();

    private static string Resolve()
    {
        Assembly assembly = Assembly.GetExecutingAssembly();
        string informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrEmpty(informational))
        {
            // Strip any build-metadata suffix (e.g. "+<commit>") to keep just the release version.
            int plus = informational.IndexOf('+');
            return plus >= 0 ? informational[..plus] : informational;
        }
        return assembly.GetName().Version?.ToString() ?? "unknown";
    }
}
