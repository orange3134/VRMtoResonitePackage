using System.Globalization;
using System.Text.Json.Serialization;

namespace VrmToResonitePackage;

[JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
internal sealed class CliOptions : ConversionOptions
{
    public string ResonitePath { get; set; }
    public bool ShowHelp { get; set; }
    public bool InspectMode { get; set; }
    public bool InspectVerbose { get; set; }
    public bool AssimpDump { get; set; }
    public bool VrchatDump { get; set; }

    internal string BatchCheckpoint { get; set; }
    internal bool PromptEditorMaterials { get; set; }

    public static CliOptions Parse(string[] args)
    {
        if (args is ["--batch-worker", var request, var first, var checkpoint, var installation])
            return ConversionProcess.ReadWorkerOptions(request, first, checkpoint, installation);

        var options = new CliOptions();
        bool useSettings = false;
        bool? faceTracking = null, noExpressionMenu = null, defaultUserScale = null;
        double? explicitTimeout = null;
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
                case "--use-settings":
                    useSettings = true;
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
                    faceTracking = true;
                    break;
                case "--no-face-tracking":
                    faceTracking = false;
                    break;
                case "--no-protection":
                    options.NoProtection = true;
                    break;
                case "--no-expression-menu":
                    noExpressionMenu = true;
                    break;
                case "--expression-menu":
                    noExpressionMenu = false;
                    break;
                case "--default-user-scale":
                    defaultUserScale = true;
                    break;
                case "--no-default-user-scale":
                    defaultUserScale = false;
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
                    explicitTimeout = timeout;
                    break;
                case "--prompt-editor-materials":
                    options.PromptEditorMaterials = true;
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
        if (options.PromptEditorMaterials && (options.InputFiles.Count != 1 ||
            !Path.GetExtension(options.InputFiles[0]).Equals(".json", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("--prompt-editor-materials には Unity の avatar.json を 1 件指定してください。");
        if (useSettings) GuiSettings.Load().ApplyConversionDefaults(options);
        options.FaceTracking = faceTracking ?? options.FaceTracking;
        options.NoExpressionMenu = noExpressionMenu ?? options.NoExpressionMenu;
        options.DefaultUserScale = defaultUserScale ?? options.DefaultUserScale;
        if (explicitTimeout.HasValue) options.ImportTimeoutSeconds = explicitTimeout.Value;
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
        Console.WriteLine("  --use-settings           GUI の変換設定を使用（出力先・セットアップ省略・保護の無効化・作業ファイル保持は除く。引数を優先）");
        Console.WriteLine("  --resonite-path <dir>    Resoniteのインストールフォルダ");
        Console.WriteLine("  --avatar <name>          パッケージ内のアバターを名前で選択");
        Console.WriteLine("  --avatar-id <guid:fileID>  --vrchat-dump に表示された候補IDで選択");
        Console.WriteLine("  --no-avatar              アバターセットアップを行わずモデルのみ変換");
        Console.WriteLine("  --face-tracking          フェイストラッキング用AvatarExpressionDriverを生成");
        Console.WriteLine("  --no-face-tracking       フェイストラッキングを無効化");
        Console.WriteLine("  --no-protection          SimpleAvatarProtection（アバター保護）を付けない");
        Console.WriteLine("  --no-expression-menu     表情メニューを生成しない（ハンドサイン・キーボード・APIは有効）");
        Console.WriteLine("  --expression-menu        表情メニューの生成を有効化");
        Console.WriteLine("  --default-user-scale     DefaultUserScaleを付与し着用者を原寸サイズに縮小（低等身アバターの巨大化を防ぐ）");
        Console.WriteLine("  --no-default-user-scale  DefaultUserScaleを付与しない");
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
