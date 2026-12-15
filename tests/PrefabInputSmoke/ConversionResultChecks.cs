using ResoPon.Contracts;
using VrmToResonitePackage;

internal static class ConversionResultChecks
{
    internal static void Run(string directory)
    {
        CheckProgress();
        CheckConversionDefaults(directory);
        CheckNumericOptions();
        CheckWorkerRequest(directory);
        string package = Path.Combine(directory, "変換済み.resonitepackage");
        string failedLog = WorkerOutput.NewLogPath(directory, "convert");
        string successLog = WorkerOutput.NewLogPath(directory, "convert");
        File.WriteAllText(package, "existing package");
        File.WriteAllText(failedLog, "first job failed");
        File.WriteAllText(successLog, "another job succeeded");
        string output = ConversionMessage.OutputPrefix + package;
        var failed = WorkerOutput.FromChildProcess(1, ConversionMessage.LogPrefix + failedLog,
            "", 2, directory);
        var success = WorkerOutput.FromChildProcess(0, ConversionMessage.LogPrefix + successLog + "\r\n" + output,
            "", 1, directory);
        var partial = WorkerOutput.FromChildProcess(1, ConversionMessage.LogPrefix + failedLog + "\n" + output,
            "", 3, directory);
        var batch = WorkerOutput.Combine([failed, success]);
        if (failed.OutputFiles.Count != 0 || failed.Failures != 2 || batch.LogPath != failedLog ||
            batch.ExitCode != 1 || batch.Failures != 2 || !batch.OutputFiles.SequenceEqual([package]) ||
            partial.Failures != 2 || !partial.OutputFiles.SequenceEqual([package]))
            throw new Exception("Mixed GUI results must keep the failed child's log and only confirmed packages");

        var startupFailure = WorkerOutput.FromChildProcess(3, "", "early startup error", 1, directory);
        var missing = WorkerOutput.FromChildProcess(0, output + ".missing", "", 1, directory);
        if (!File.ReadAllText(startupFailure.LogPath).Contains("early startup error") ||
            missing.ExitCode == 0 || missing.OutputFiles.Count != 0 || !File.ReadAllText(missing.LogPath).Contains("found 0") ||
            startupFailure.LogPath == missing.LogPath)
            throw new Exception("Early process failures and missing outputs must have their own diagnostics");
        Console.WriteLine("PASS: Parallel and mixed GUI jobs retain their own logs and confirmed outputs");

        var launchFailure = WorkerOutput.CaptureAsync((_, _) =>
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(directory, "missing-converter.exe")));
                throw new Exception("Expected a worker launch error");
            },
            2, directory).GetAwaiter().GetResult();
        var mixed = WorkerOutput.Combine([success, launchFailure]);
        if (mixed.Failures != 2 || mixed.LogPath != launchFailure.LogPath || !File.Exists(mixed.LogPath) ||
            !mixed.OutputFiles.SequenceEqual([package]))
            throw new Exception("A child that cannot launch must retain the other jobs' outputs");

        CheckPackageWrites(directory).GetAwaiter().GetResult();
    }

    private static void CheckConversionDefaults(string directory)
    {
        var settings = new GuiSettings
        {
            ResonitePath = "custom", OutputDirectory = directory, NoAvatar = true, FaceTracking = true,
            NoProtection = true, NoExpressionMenu = true, DefaultUserScale = true, KeepWorkingFiles = true,
            ViewForward = 0.1f, ViewUp = -0.02f, NearClip = 0.075f, ImportTimeoutSeconds = 120
        };
        var gui = settings.ToCliOptions([]);
        var editor = new CliOptions();
        settings.ApplyConversionDefaults(editor);
        if (editor.OutputDirectory != null || editor.NoAvatar || editor.NoProtection || editor.KeepWorkingFiles ||
            !gui.NoAvatar || !gui.NoProtection || !gui.KeepWorkingFiles || gui.OutputDirectory != Path.GetFullPath(directory) ||
            editor.ResonitePath != gui.ResonitePath || !editor.FaceTracking ||
            !editor.NoExpressionMenu || !editor.DefaultUserScale || editor.ImportTimeoutSeconds != 120 ||
            editor.ViewForward != gui.ViewForward || editor.ViewUp != gui.ViewUp || editor.NearClip != gui.NearClip)
            throw new Exception("Shared conversion settings must leave output, protection and cleanup to the caller");
        var cli = CliOptions.Parse(["--near-clip", "0", "--import-timeout", "0.25", "--use-settings",
            "--resonite-path", "other", "-o", directory]);
        if (cli.NearClip != 0 || cli.ResonitePath != "other" || cli.OutputDirectory != Path.GetFullPath(directory) ||
            cli.ImportTimeoutSeconds != 0.25 || cli.NoAvatar || cli.NoProtection || cli.KeepWorkingFiles)
            throw new Exception("Explicit CLI values must override shared settings");
        var disabled = CliOptions.Parse(["--face-tracking", "--no-expression-menu", "--default-user-scale",
            "--no-face-tracking", "--expression-menu", "--no-default-user-scale", "--use-settings"]);
        var enabled = CliOptions.Parse(["--use-settings", "--face-tracking", "--no-expression-menu", "--default-user-scale",
            "--view-forward", "-0.02", "--view-up", "0", "--near-clip", "0.04"]);
        if (disabled.FaceTracking || disabled.NoExpressionMenu || disabled.DefaultUserScale ||
            !enabled.FaceTracking || !enabled.NoExpressionMenu || !enabled.DefaultUserScale ||
            enabled.ViewForward != -0.02f || enabled.ViewUp != 0 || enabled.NearClip != 0.04f)
            throw new Exception("Explicit Unity options must override the saved settings in either direction");
        Console.WriteLine("PASS: GUI and editor share conversion defaults and retain caller-specific options");
    }

    private static void CheckProgress()
    {
        foreach (var stage in Enum.GetValues<ConversionStage>())
        {
            if (!ConversionMessage.TryReadStage("RESOPON_PROGRESS:" + stage, out var parsed) || parsed != stage)
                throw new Exception($"Cannot read conversion stage {stage}");
            if (AppLocalization.Get("Stage" + stage) == "Stage" + stage)
                throw new Exception($"Missing conversion stage label for {stage}");
        }
        foreach (string line in new[] { "アバターをセットアップ中...", "RESOPON_PROGRESS:0",
            "RESOPON_PROGRESS:FutureStage", "RESOPON_OUTPUT:LoadingMeshes", "log RESOPON_PROGRESS:BuildingRig" })
            if (ConversionMessage.TryReadStage(line, out _))
                throw new Exception($"Unexpected progress notification for {line}");
        Console.WriteLine("PASS: Conversion progress uses named stages independent of log wording");
    }

    private static void CheckWorkerRequest(string directory)
    {
        string editorInput = Path.Combine(directory, "editor-input.json");
        File.WriteAllText(editorInput, "{}");
        if (!CliOptions.Parse([editorInput, "--prompt-editor-materials"]).PromptEditorMaterials)
            throw new Exception("Missing Unity material selection request");
        try
        {
            CliOptions.Parse([editorInput, editorInput, "--prompt-editor-materials"]);
            throw new Exception("Material indices must only apply to one Unity input");
        }
        catch (ArgumentException) { }
        string request = Path.Combine(directory, "batch-request.json");
        string checkpoint = Path.Combine(directory, "continuation.json");
        var options = new CliOptions
        {
            OutputDirectory = directory, AvatarName = "Avatar", AvatarId = new(new string('a', 32), -42),
            FaceTracking = true, NoAvatar = true, NoExpressionMenu = true, NoProtection = true,
            DefaultUserScale = true, KeepWorkingFiles = true, NearClip = 0, ViewUp = -.01f, ImportTimeoutSeconds = .25
        };
        options.TransparentCutoutMaterials.UnionWith(["素材 A", "material", "Material", "line\nbreak"]);
        options.EditorCutoutMaterialIndices.UnionWith([0, 3]);
        options.InputFiles.AddRange(Enumerable.Range(0, 1500).Select(i => Path.Combine(directory, $"Avatar {i}.vrm")));
        options.InputFiles.Add(options.InputFiles[0]);
        ConversionProcess.WriteRequest(request, options);
        var start = ConversionProcess.CreateWorkerStartInfo(request, 2, checkpoint, directory);
        string[] arguments = start.ArgumentList.ToArray();
        var worker = CliOptions.Parse(arguments[0].EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? arguments[1..] : arguments);
        if (arguments.Sum(a => a.Length + 1) >= 32767 || options.InputFiles.Sum(p => p.Length + 1) <= 32767 ||
            !worker.InputFiles.SequenceEqual(options.InputFiles.Skip(2)) || worker.ResonitePath != directory ||
            worker.BatchCheckpoint != checkpoint || worker.OutputDirectory != directory || worker.AvatarName != options.AvatarName ||
            worker.AvatarId != options.AvatarId || !worker.FaceTracking || !worker.NoAvatar || !worker.NoExpressionMenu ||
            !worker.NoProtection || !worker.DefaultUserScale || !worker.KeepWorkingFiles ||
            worker.NearClip != 0 || worker.ViewForward != null || worker.ViewUp != -.01f || worker.ImportTimeoutSeconds != .25 ||
            !worker.TransparentCutoutMaterials.SetEquals(options.TransparentCutoutMaterials) ||
            !worker.EditorCutoutMaterialIndices.SetEquals(options.EditorCutoutMaterialIndices))
            throw new Exception("Worker launch must preserve the input suffix, duplicates, and all conversion options");
        Console.WriteLine("PASS: A batch larger than the Windows command line fits in one worker request and resumes in order");
        start.ArgumentList.Add("--test-controller-pipe");
        using (var process = System.Diagnostics.Process.Start(start))
        {
            try
            {
                if (process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult() != "ready")
                    throw new Exception("Worker did not start with the controller pipe open");
                process.StandardInput.Close();
                if (!process.WaitForExit(5000) || process.ExitCode != 1)
                    throw new Exception("A worker continued after its controller disconnected");
            }
            finally
            {
                if (!process.HasExited) process.Kill();
            }
        }
        Console.WriteLine("PASS: A disconnected controller stops the worker");
        using var error = new StringWriter();
        int exitCode = ConversionProcess.RunBatch(options, directory, TextWriter.Null, error).GetAwaiter().GetResult();
        if (exitCode == 0 || error.ToString().Length == 0)
            throw new Exception("A worker that exits with zero before reporting any outputs must fail the batch");
        Console.WriteLine("PASS: Early worker exit cannot report a successful conversion");
    }

    private static void CheckNumericOptions()
    {
        var options = CliOptions.Parse(["--import-timeout", "0.25", "--view-forward", "-0.025", "--near-clip", "0"]);
        if (options.ImportTimeoutSeconds != 0.25 || options.ViewForward != -0.025f || options.NearClip != 0)
            throw new Exception("Fractional import timeouts, signed viewpoint offsets and zero near clip must survive parsing");
        foreach (var (flag, value) in new[] { ("--view-forward", "NaN"), ("--view-up", "-Infinity"),
                     ("--near-clip", "1e100"), ("--import-timeout", "Infinity"), ("--import-timeout", "0.0001"),
                     ("--import-timeout", "0"), ("--import-timeout", "4294967.295") })
        {
            try { CliOptions.Parse([flag, value]); }
            catch (ArgumentException) { continue; }
            throw new Exception($"Invalid conversion option accepted: {flag} {value}");
        }
        if (CliOptions.Parse(["--import-timeout", "4294967.294"]).ImportTimeoutSeconds != 4294967.294 ||
            new GuiSettings { ImportTimeoutSeconds = 17 }.ToCliOptions([]).ImportTimeoutSeconds != 17 ||
            new GuiSettings { ImportTimeoutSeconds = int.MaxValue }.ToCliOptions([]).ImportTimeoutSeconds != 300)
            throw new Exception("CLI timer limit or compatibility with persisted GUI timeout values changed");
    }

    private static async Task CheckPackageWrites(string directory)
    {
        string requested = Path.Combine(directory, "Avatar.resonitepackage");
        string reserved = Path.Combine(directory, "Avatar (2).resonitepackage");
        File.WriteAllBytes(requested, [1]);
        File.WriteAllBytes(reserved, [2]);
        var batch = new PackageOutput();
        try
        {
            await batch.WriteAsync(requested, stream =>
            {
                stream.WriteByte(0);
                throw new IOException("simulated write failure");
            });
            throw new Exception("Expected write failure");
        }
        catch (IOException ex) when (ex.Message == "simulated write failure") { }
        if (File.ReadAllBytes(requested).Single() != 1 || Directory.EnumerateFiles(directory, "*.tmp").Any())
            throw new Exception("Failed export damaged the existing package or leaked a temporary file");

        Task Write(Stream stream) => stream.WriteAsync(new byte[] { 3 }).AsTask();
        string first = await batch.WriteAsync(requested, Write);
        string second = await batch.WriteAsync(requested, Write);
        string manifest = Path.Combine(directory, "batch.txt");
        File.WriteAllLines(manifest, [first, second]);
        string third = await new PackageOutput(manifest).WriteAsync(requested, Write);
        if (first != requested || second != Path.Combine(directory, "Avatar (3).resonitepackage") ||
            third != Path.Combine(directory, "Avatar (4).resonitepackage") || File.ReadAllBytes(reserved).Single() != 2 ||
            !new[] { first, second, third }.All(p => File.ReadAllBytes(p).Single() == 3))
            throw new Exception("A batch must retain each package across child processes and skip occupied suffixes");
        Console.WriteLine("PASS: Failed writes preserve prior packages and batch filename collisions keep every output");
    }

    internal static void CheckConcurrentStartup(string root)
    {
        string managed = Path.Combine(root, "ResoPon");
        var db = new LocalDbMaintenance(managed);
        string backupFile = Path.Combine(managed, "Data-backup", "saved.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(backupFile));
        File.WriteAllText(backupFile, "user backup");
        string interrupted;
        using (db.CreateRunDataDirectory(out interrupted))
            File.WriteAllText(Path.Combine(interrupted, "LocalKey.bin"), "test identity");
        using (File.Open(Path.Combine(interrupted, "LocalKey.bin"), FileMode.Open, FileAccess.Read, FileShare.None))
        using (db.CreateRunDataDirectory(out _))
            if (!Directory.Exists(interrupted) || File.Exists(Path.Combine(managed, "LocalKey.bin")))
                throw new Exception("A locked orphan identity must be retained for the next cleanup");
        string oldRun = Path.Combine(managed, "Data-aef013bc");
        Directory.CreateDirectory(oldRun);
        using var first = db.CreateRunDataDirectory(out string starting);
        string key = Path.Combine(starting, "LocalKey.bin");
        if (!File.Exists(key) || File.ReadAllText(key) != "test identity" || !File.Exists(backupFile) ||
            Directory.Exists(interrupted) || Directory.Exists(oldRun))
            throw new Exception("Cleanup must recover the identity after interruption and preserve Data-backup");
        string second;
        using (db.CreateRunDataDirectory(out second))
        {
            if (!File.Exists(key) || !Directory.Exists(second))
                throw new Exception("Parallel cleanup removed a starting engine's data");
            db.PreserveRunIdentity(starting);
        }
        using (File.Create(Path.Combine(starting, "Instance.lock")))
        {
            first.Dispose();
            using var third = db.CreateRunDataDirectory(out string current);
            if (!File.Exists(key) || File.ReadAllText(Path.Combine(current, "LocalKey.bin")) != "test identity" ||
                Directory.Exists(second))
                throw new Exception("Cleanup must retain engine-locked data, sweep orphans and preserve identity");
        }
        using var next = db.CreateRunDataDirectory(out _);
        if (Directory.Exists(starting) || File.Exists(starting + ".lock"))
            throw new Exception("An ended run was not swept");
        Console.WriteLine("PASS: Parallel LocalDB startup protects data before and after engine lock acquisition");
    }
}
