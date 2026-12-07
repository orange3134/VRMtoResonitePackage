using System.Diagnostics;
using System.Windows;

namespace VrmToResonitePackage;

internal static class GuiApp
{
    internal static void OpenLogFolder(Window owner)
    {
        try
        {
            string logsDirectory = Path.Combine(AppContext.BaseDirectory, "Logs");
            Directory.CreateDirectory(logsDirectory);
            Process.Start(new ProcessStartInfo(logsDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner,
                AppLocalization.Format("OpenLogFolderFailedMessage", ex.Message),
                AppLocalization.Get("OpenLogFolderFailedTitle"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public static int Run(IReadOnlyList<string> initialFiles)
    {
        var app = new Application
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose
        };
        var window = new MainWindow(initialFiles);
        app.Run(window);
        return 0;
    }

    /// <summary>True for VRM, VRChat .unitypackage, and project .prefab inputs.</summary>
    internal static bool IsSupportedInput(string path)
    {
        string ext = Path.GetExtension(path);
        return string.Equals(ext, ".vrm", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".unitypackage", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".prefab", StringComparison.OrdinalIgnoreCase);
    }
}
