using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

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
                AssimpDump.Dump(file);
            }
            return 0;
        }
        if (options.VrchatDump)
        {
            int result = 0;
            foreach (string file in options.InputFiles)
            {
                Console.WriteLine();
                result |= Vrchat.VrchatDump.Dump(file, options.AvatarName, options.AvatarId);
            }
            return result;
        }
        return (options.BatchCheckpoint == null
            ? ConversionProcess.RunBatch(options, resonitePath, Console.Out, Console.Error)
            : Converter.Run(options, resonitePath)).GetAwaiter().GetResult();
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

[JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
internal sealed class CliOptions
{
    public List<string> InputFiles { get; } = new();
    public string OutputDirectory { get; set; }
    public string ResonitePath { get; set; }
    public bool ShowHelp { get; set; }
    public bool NoAvatar { get; set; }
    public bool FaceTracking { get; set; }
    public bool NoProtection { get; set; }
    public bool NoExpressionMenu { get; set; }
    public bool DefaultUserScale { get; set; }
    public bool KeepWorkingFiles { get; set; }
    public float? ViewForward { get; set; }
    public float? ViewUp { get; set; }
    public float? NearClip { get; set; }
    internal const int DefaultImportTimeoutSeconds = 300;
    public double ImportTimeoutSeconds { get; set; } = DefaultImportTimeoutSeconds;
    public HashSet<string> TransparentCutoutMaterials { get; } = new(StringComparer.Ordinal);
    public bool InspectMode { get; set; }
    public bool InspectVerbose { get; set; }
    public bool AssimpDump { get; set; }
    public bool VrchatDump { get; set; }

    /// <summary>Selects a specific avatar by name when a .unitypackage contains several.</summary>
    public string AvatarName { get; set; }
    [JsonInclude]
    internal Vrchat.AvatarCandidateId AvatarId { get; set; }
    internal string BatchCheckpoint { get; set; }

    public static CliOptions Parse(string[] args)
    {
        if (args is ["--batch-worker", var request, var first, var checkpoint, var installation])
            return ConversionProcess.ReadWorkerOptions(request, first, checkpoint, installation);

        var options = new CliOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg.ToLowerInvariant())
            {
                case "-h":
                case "--help":
                case "/?":
                    options.ShowHelp = true;
                    break;
                case "-o":
                case "--output":
                    options.OutputDirectory = Path.GetFullPath(RequireValue(args, ref i, arg));
                    break;
                case "--resonite-path":
                    options.ResonitePath = RequireValue(args, ref i, arg);
                    break;
                case "--no-avatar":
                    options.NoAvatar = true;
                    break;
                case "--face-tracking":
                    options.FaceTracking = true;
                    break;
                case "--no-protection":
                    options.NoProtection = true;
                    break;
                case "--no-expression-menu":
                    options.NoExpressionMenu = true;
                    break;
                case "--default-user-scale":
                    options.DefaultUserScale = true;
                    break;
                case "--inspect":
                    options.InspectMode = true;
                    break;
                case "--inspect-verbose":
                    options.InspectMode = true;
                    options.InspectVerbose = true;
                    break;
                case "--assimp-dump":
                    options.AssimpDump = true;
                    break;
                case "--vrchat-dump":
                    options.VrchatDump = true;
                    break;
                case "--avatar":
                    options.AvatarName = RequireValue(args, ref i, arg);
                    break;
                case "--avatar-id":
                    options.AvatarId = Vrchat.AvatarCandidateId.Parse(RequireValue(args, ref i, arg));
                    break;
                case "--keep-working-files":
                    options.KeepWorkingFiles = true;
                    break;
                case "--view-forward":
                    options.ViewForward = RequireFloat(args, ref i, arg);
                    break;
                case "--view-up":
                    options.ViewUp = RequireFloat(args, ref i, arg);
                    break;
                case "--near-clip":
                    options.NearClip = RequireFloat(args, ref i, arg);
                    break;
                case "--import-timeout":
                    string seconds = RequireValue(args, ref i, arg);
                    if (!double.TryParse(seconds, NumberStyles.Float, CultureInfo.InvariantCulture, out double timeout) ||
                        !IsSupportedImportTimeout(timeout))
                        throw new ArgumentException($"{arg} の値が不正です: {seconds}（0.001～4294967.294 秒）");
                    options.ImportTimeoutSeconds = timeout;
                    break;
                case "--transparent-cutout":
                case "--mtoon-transparent-cutout":
                    options.TransparentCutoutMaterials.Add(RequireValue(args, ref i, arg));
                    break;
                default:
                    if (arg.StartsWith('-'))
                    {
                        throw new ArgumentException($"不明なオプション: {arg}");
                    }
                    if (!File.Exists(arg))
                    {
                        throw new ArgumentException($"ファイルが見つかりません: {arg}");
                    }
                    options.InputFiles.Add(Path.GetFullPath(arg));
                    break;
            }
        }
        return options;
    }

    private static string RequireValue(string[] args, ref int index, string name)
    {
        if (index + 1 >= args.Length)
        {
            throw new ArgumentException($"{name} には値が必要です");
        }
        index++;
        return args[index];
    }

    // The runtime timer uses whole milliseconds and reserves uint.MaxValue for an infinite wait.
    internal static bool IsSupportedImportTimeout(double seconds) =>
        seconds is >= 0.001 and <= ((uint.MaxValue - 1) / 1000d);

    internal static bool TryParseFiniteFloat(string text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

    private static float RequireFloat(string[] args, ref int index, string name)
    {
        string text = RequireValue(args, ref index, name);
        if (!TryParseFiniteFloat(text, out float value))
        {
            throw new ArgumentException($"{name} の値が不正です: {text}");
        }
        return value;
    }

    public static void PrintUsage()
    {
        Console.WriteLine("使い方:");
        Console.WriteLine("  ResoPon.exe <model.vrm|avatar.unitypackage|avatar.prefab> [...] [オプション]");
        Console.WriteLine();
        Console.WriteLine("  VRM / .unitypackage / .prefab をこのexeにドラッグ&ドロップするだけでも変換できます。");
        Console.WriteLine("  .prefab はUnityプロジェクト内のファイルを指定してください（関連アセットと.metaが必要です）。");
        Console.WriteLine("  出力は入力ファイルと同じ場所に <名前>.resonitepackage として保存されます。");
        Console.WriteLine();
        Console.WriteLine("オプション:");
        Console.WriteLine("  -o, --output <dir>       出力先フォルダ");
        Console.WriteLine("  --resonite-path <dir>    Resoniteのインストールフォルダ");
        Console.WriteLine("  --avatar <name>          パッケージ内のアバターを名前で選択");
        Console.WriteLine("  --avatar-id <guid:fileID>  --vrchat-dump に表示された候補IDで選択");
        Console.WriteLine("  --no-avatar              アバターセットアップを行わずモデルのみ変換");
        Console.WriteLine("  --face-tracking          フェイストラッキング用AvatarExpressionDriverを生成");
        Console.WriteLine("  --no-protection          SimpleAvatarProtection（アバター保護）を付けない");
        Console.WriteLine("  --no-expression-menu     表情メニューを生成しない（ハンドサイン・キーボード・APIは有効）");
        Console.WriteLine("  --default-user-scale     DefaultUserScaleを付与し着用者を原寸サイズに縮小（低等身アバターの巨大化を防ぐ）");
        Console.WriteLine("  --view-forward <m>       視点の前方オフセット（VRChatのDescriptorには加算、推定時は既定値を上書き）");
        Console.WriteLine("  --view-up <m>            視点の上方オフセット（VRChatのDescriptorには加算、推定時は既定値を上書き）");
        Console.WriteLine("  --near-clip <m>          AvatarRenderSettingsのNearClip（既定: 0.075、0で無効）");
        Console.WriteLine("  --import-timeout <sec>   モデルごとのインポート待機秒数（小数可、最小0.001、既定300）");
        Console.WriteLine("  --transparent-cutout <name|path|guid>  指定したAlpha材質をCutoutに変換（VRMはMToon材質名）");
        Console.WriteLine("  --mtoon-transparent-cutout <name>  --transparent-cutoutの互換エイリアス");
        Console.WriteLine("  --keep-working-files     作業用一時ファイルを残す（デバッグ用）");
        Console.WriteLine("  -h, --help               このヘルプ");
        Console.WriteLine();
        Console.WriteLine("前提: Resonite（Steam版等）がインストールされていること。");
        Console.WriteLine("      ResoniteのDLLは実行時に読み込まれ、再配布はしません。");
    }
}
