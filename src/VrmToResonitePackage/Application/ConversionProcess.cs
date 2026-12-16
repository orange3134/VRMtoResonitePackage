using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ResoPon.Contracts;

namespace VrmToResonitePackage;

internal static class ConversionProcess
{
    private const string BatchFileVariable = "RESOPON_BATCH_OUTPUTS_FILE";

    private sealed record WorkerResult(int Processed, IReadOnlyList<string> OutputFiles)
    {
        public bool Completed(int expected) =>
            Processed == expected && OutputFiles?.Count == expected && OutputFiles.All(File.Exists);

        public bool CanResume(int remaining) =>
            Processed > 0 && Processed < remaining && OutputFiles?.Count < Processed;
    }

    internal static void WatchController()
    {
        // The controller keeps its end of stdin open for the entire worker lifetime.
        // A killed CLI or closed GUI releases it even when no cleanup handler can run.
        var monitor = new Thread(() =>
        {
            using var input = Console.OpenStandardInput();
            try { while (input.ReadByte() != -1) { } }
            catch (IOException) { /* The controller's pipe was disconnected. */ }
            Environment.Exit(1);
        }) { IsBackground = true, Name = "Conversion controller monitor" };
        monitor.Start();
    }

    internal static async Task<int> RunWorker(CliOptions options, string resonitePath)
    {
        options.WorkingDirectory = Path.GetDirectoryName(options.BatchCheckpoint);
        options.PreviousOutputsFile = Environment.GetEnvironmentVariable(BatchFileVariable);
        string logDirectory = Environment.GetEnvironmentVariable(ConversionMessage.UnityLogDirectoryVariable)
            ?? Path.Combine(AppContext.BaseDirectory, "Logs");
        string logPath = WorkerOutput.NewLogPath(logDirectory, "convert");
        Console.WriteLine(ConversionMessage.LogPrefix + logPath);
        var result = await Converter.RunAsync(options, resonitePath, AppVersion.Display, logPath,
            output => Console.WriteLine(ConversionMessage.OutputPrefix + output)).ConfigureAwait(false);
        SaveWorkerResult(options.BatchCheckpoint, result);
        return result.ExitCode;
    }

    internal static void SaveWorkerResult(string path, ConversionRunResult result)
    {
        var report = new WorkerResult(result.OutputFiles.Count + result.Failures, result.OutputFiles);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(report));
        File.Move(path + ".tmp", path);
    }

    // The controller owns the batch, not the engine. Normally one worker handles every input.
    // Wait for its process to exit before starting the suffix after a timeout.
    internal static async Task<int> RunBatch(CliOptions options, string resonitePath, TextWriter output, TextWriter error,
        string previousOutputs = null, IProgress<ConversionStage> progress = null)
    {
        string directory = Directory.CreateTempSubdirectory("ResoPon-batch-").FullName;
        string manifest = Path.Combine(directory, "outputs.txt");
        try
        {
            string request = Path.Combine(directory, "request.json");
            WriteRequest(request, options);
            string inherited = previousOutputs ?? Environment.GetEnvironmentVariable(BatchFileVariable);
            if (inherited != null) File.Copy(inherited, manifest);
            else File.WriteAllText(manifest, "");
            int next = 0;
            while (next < options.InputFiles.Count)
            {
                string workerDirectory = Directory.CreateDirectory(Path.Combine(directory, $"worker-{next}")).FullName;
                string checkpoint = Path.Combine(workerDirectory, "result.json");
                var start = CreateWorkerStartInfo(request, next, checkpoint, resonitePath);
                start.Environment[BatchFileVariable] = manifest;
                using var worker = Process.Start(start);
                await Task.WhenAll(Forward(worker.StandardOutput, output, progress), Forward(worker.StandardError, error),
                    worker.WaitForExitAsync());
                if (worker.ExitCode is not (0 or ConversionRunResult.RestartAfterTimeout))
                    return next == 0 ? worker.ExitCode : 1;
                var result = File.Exists(checkpoint) ? JsonSerializer.Deserialize<WorkerResult>(File.ReadAllText(checkpoint)) : null;
                int remaining = options.InputFiles.Count - next;
                bool confirmed = worker.ExitCode == 0 ? result?.Completed(remaining) == true : result?.CanResume(remaining) == true;
                if (!confirmed)
                {
                    error.WriteLine("変換ワーカーが終了しましたが、処理件数と出力パッケージを確認できませんでした。");
                    return 1;
                }
                if (worker.ExitCode == 0) return next == 0 ? 0 : 1;
                File.AppendAllLines(manifest, result.OutputFiles);
                DeleteWorkingDirectory(workerDirectory, error);
                next += result.Processed;
            }
            return 1;
        }
        finally
        {
            DeleteWorkingDirectory(directory, error);
        }
    }

    private static void DeleteWorkingDirectory(string directory, TextWriter error)
    {
        try { Directory.Delete(directory, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"作業フォルダを削除できませんでした: {directory} ({ex.Message})");
        }
    }

    private static async Task Forward(StreamReader reader, TextWriter output, IProgress<ConversionStage> progress = null)
    {
        while (await reader.ReadLineAsync() is {} line)
        {
            if (progress != null && ConversionMessage.TryReadStage(line, out var stage)) progress.Report(stage);
            await output.WriteLineAsync(line);
        }
    }

    internal static void WriteRequest(string path, CliOptions options)
    {
        using var stream = File.Create(path);
        JsonSerializer.Serialize(stream, options);
    }

    internal static CliOptions ReadWorkerOptions(string request, string firstInput, string checkpoint, string resonitePath)
    {
        using var stream = File.OpenRead(request);
        var options = JsonSerializer.Deserialize<CliOptions>(stream);
        if (options == null || !int.TryParse(firstInput, NumberStyles.None, CultureInfo.InvariantCulture, out int first)
            || first >= options.InputFiles.Count)
            throw new InvalidDataException("Invalid conversion batch input index.");
        options.InputFiles.RemoveRange(0, first);
        options.BatchCheckpoint = checkpoint;
        options.ResonitePath = resonitePath;
        return options;
    }

    internal static ProcessStartInfo CreateWorkerStartInfo(string request, int first, string checkpoint, string resonitePath)
    {
        string processPath = Environment.ProcessPath;
        string commandPath = Environment.GetCommandLineArgs().FirstOrDefault();
        ProcessStartInfo startInfo;
        if (IsDotNetHost(processPath) && !string.IsNullOrWhiteSpace(commandPath) && File.Exists(commandPath))
        {
            startInfo = new ProcessStartInfo(processPath);
            startInfo.ArgumentList.Add(Path.GetFullPath(commandPath));
        }
        else if (!string.IsNullOrWhiteSpace(processPath) && File.Exists(processPath))
        {
            startInfo = new ProcessStartInfo(processPath);
        }
        else if (!string.IsNullOrWhiteSpace(commandPath) && File.Exists(commandPath))
        {
            startInfo = new ProcessStartInfo(Path.GetFullPath(commandPath));
        }
        else
        {
            throw new InvalidOperationException(AppLocalization.Get("ExecutablePathUnavailable"));
        }

        startInfo.UseShellExecute = false;
        startInfo.RedirectStandardInput = true;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.StandardOutputEncoding = Encoding.UTF8;
        startInfo.StandardErrorEncoding = Encoding.UTF8;
        startInfo.CreateNoWindow = true;
        startInfo.WorkingDirectory = AppContext.BaseDirectory;
        startInfo.Environment["RESOPON_NOPAUSE"] = "1";
        startInfo.ArgumentList.Add("--batch-worker");
        startInfo.ArgumentList.Add(request);
        startInfo.ArgumentList.Add(first.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(checkpoint);
        startInfo.ArgumentList.Add(resonitePath);
        return startInfo;
    }

    private static bool IsDotNetHost(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return string.Equals(Path.GetFileNameWithoutExtension(path), "dotnet", StringComparison.OrdinalIgnoreCase);
    }
}
