using System.Reflection;

namespace VrmToResonitePackage;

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
            int plus = informational.IndexOf('+');
            return plus >= 0 ? informational[..plus] : informational;
        }
        return assembly.GetName().Version?.ToString() ?? "unknown";
    }
}
