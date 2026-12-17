using System.Runtime.CompilerServices;

namespace VrmToResonitePackage;

/// <summary>
/// Entry point. Keeps all FrooxEngine types out of Main so the assembly resolver
/// can be installed before anything touches Resonite's DLLs.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (AutoUpdater.TryRunUpdateHelper(args, out int updateExitCode))
        {
            return updateExitCode;
        }
        args = AutoUpdater.CleanupUpdateHelper(args);

        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (ShouldLaunchGui(args))
        {
            return GuiApp.Run(args.Where(File.Exists).Select(Path.GetFullPath).ToArray());
        }

        CliOptions options;
        try
        {
            options = CliOptions.Parse(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"引数エラー: {ex.Message}");
            CliOptions.PrintUsage();
            PauseIfInteractive();
            return 2;
        }

        if (options.BatchCheckpoint == null)
        {
            Console.WriteLine("ResoPon");
            Console.WriteLine($"バージョン: {AppVersion.Display}");
            Console.WriteLine();
        }
        else
        {
            ConversionProcess.WatchController();
        }
        if (options.ShowHelp || options.InputFiles.Count == 0)
        {
            CliOptions.PrintUsage();
            PauseIfInteractive();
            return options.ShowHelp ? 0 : 2;
        }

        string resonitePath;
        try
        {
            resonitePath = ResoniteLocator.Locate(options.ResonitePath);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            Console.Error.WriteLine();
            Console.Error.WriteLine("Resoniteのインストールフォルダが見つかりませんでした。");
            Console.Error.WriteLine("  --resonite-path \"C:\\path\\to\\Resonite\" で指定するか、");
            Console.Error.WriteLine("  環境変数 RESONITE_PATH を設定してください。");
            PauseIfInteractive();
            return 3;
        }

        if (options.BatchCheckpoint == null) Console.WriteLine($"Resonite: {resonitePath}");
        ResoniteLocator.InstallAssemblyResolver(resonitePath);

        // Child processes (LocalDB probe) reuse the resolved installation.
        Environment.SetEnvironmentVariable("RESONITE_PATH", resonitePath);

        // FrooxEngine's initializer locates ProtoFlux assemblies relative to the
        // current directory, exactly like the official client launched from its folder.
        Environment.CurrentDirectory = resonitePath;

        try
        {
            int result = RunConverter(options, resonitePath);
            PauseIfInteractive();
            // The engine belongs to this conversion process. Exports and logs are complete;
            // terminate its foreground loop without racing asynchronous engine disposal.
            Environment.Exit(result);
            return result;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine($"変換中にエラーが発生しました: {ex}");
            PauseIfInteractive();
            Environment.Exit(1);
            return 1;
        }
    }

    private static bool ShouldLaunchGui(string[] args)
    {
        if (args.Length == 0)
        {
            return true;
        }
        // Drag & drop of supported files (VRM / VRChat .unitypackage) onto the exe opens the GUI;
        // anything with a flag argument stays on the CLI.
        return args.All(arg => File.Exists(arg) && GuiApp.IsSupportedInput(arg));
    }

    // NoInlining keeps FrooxEngine types from being JIT-resolved before the resolver is installed.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunConverter(CliOptions options, string resonitePath)
    {
        if (options.InspectMode)
        {
            int result = 0;
            foreach (string file in options.InputFiles)
            {
                Console.WriteLine();
                Console.WriteLine($"### {file}");
                result |= PackageInspector.Inspect(file, options.InspectVerbose);
            }
            return result;
        }
        if (options.AssimpDump)
        {
            foreach (string file in options.InputFiles)
            {
                AssimpMorphTargetReport.Write(file);
            }
            return 0;
        }
        if (options.VrchatDump)
        {
            int result = 0;
            foreach (string file in options.InputFiles)
            {
                Console.WriteLine();
                result |= Vrchat.VrchatAvatarReport.Write(file, options.AvatarName, options.AvatarId);
            }
            return result;
        }
        if (options.PromptEditorMaterials)
        {
            var choices = ConversionPreview.ListEditorTransparentMaterials(options.InputFiles.Single());
            if (choices.Count > 0)
            {
                AppLocalization.Initialize(GuiSettings.Load().Language);
                var dialog = new TransparentModeWindow(choices.Keys.ToArray())
                {
                    WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen
                };
                if (dialog.ShowDialog() != true) return 4;
                options.EditorCutoutMaterialIndices.UnionWith(dialog.CutoutMaterials.Select(label => choices[label]));
            }
        }
        return (options.BatchCheckpoint == null
            ? ConversionProcess.RunBatch(options, resonitePath, Console.Out, Console.Error)
            : ConversionProcess.RunWorker(options, resonitePath)).GetAwaiter().GetResult();
    }

    /// <summary>
    /// When launched by drag &amp; drop (no console parent that survives), keep the window
    /// open so the user can read the result.
    /// </summary>
    private static void PauseIfInteractive()
    {
        if (Environment.GetEnvironmentVariable("RESOPON_NOPAUSE") == "1")
        {
            return;
        }
        if (!Console.IsInputRedirected && !Console.IsOutputRedirected)
        {
            Console.WriteLine();
            Console.WriteLine("何かキーを押すと終了します...");
            try
            {
                Console.ReadKey(intercept: true);
            }
            catch (InvalidOperationException)
            {
                // No interactive console available.
            }
        }
    }
}
