using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace VrmToResonitePackage;

internal static class ConversionProcess
{
    // Only a worker that stopped after an unfinished import writes a continuation.
    private sealed record Continuation(int Processed, string[] OutputFiles);
    internal const int RestartAfterTimeout = 4;

    internal static void SaveContinuation(string path, int processed, List<string> outputs) =>
        File.WriteAllText(path, JsonSerializer.Serialize(new Continuation(processed, outputs.ToArray())));

    // The controller owns the batch, not the engine. Normally one worker handles every input.
    // Wait for its process to exit before starting the suffix after a timeout.
    internal static async Task<int> RunBatch(CliOptions options, string resonitePath)
    {
        string directory = Directory.CreateTempSubdirectory("ResoPon-batch-").FullName;
        string manifest = Path.Combine(directory, "outputs.txt");
        try
        {
            string inherited = Environment.GetEnvironmentVariable(PackageOutput.BatchFileVariable);
            if (inherited != null) File.Copy(inherited, manifest);
            else File.WriteAllText(manifest, "");
            int next = 0;
            while (next < options.InputFiles.Count)
            {
                string workerDirectory = Directory.CreateDirectory(Path.Combine(directory, $"worker-{next}")).FullName;
                string checkpoint = Path.Combine(workerDirectory, "continuation.json");
                var start = CreateStartInfo(options, resonitePath, options.InputFiles.Skip(next));
                start.ArgumentList.Add("--batch-worker");
                start.ArgumentList.Add(checkpoint);
                start.Environment[PackageOutput.BatchFileVariable] = manifest;
                using var worker = Process.Start(start);
                await Task.WhenAll(Forward(worker.StandardOutput, Console.Out), Forward(worker.StandardError, Console.Error),
                    worker.WaitForExitAsync());
                if (worker.ExitCode != RestartAfterTimeout)
                    return next == 0 ? worker.ExitCode : 1;
                var resume = JsonSerializer.Deserialize<Continuation>(File.ReadAllText(checkpoint));
                if (resume == null || resume.Processed <= 0 || resume.Processed >= options.InputFiles.Count - next)
                    throw new InvalidDataException("Invalid conversion batch continuation.");
                File.AppendAllLines(manifest, resume.OutputFiles);
                DeleteWorkingDirectory(workerDirectory);
                next += resume.Processed;
            }
            return 1;
        }
        finally
        {
            DeleteWorkingDirectory(directory);
        }
    }

    private static void DeleteWorkingDirectory(string directory)
    {
        try { Directory.Delete(directory, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"作業フォルダを削除できませんでした: {directory} ({ex.Message})");
        }
    }

    private static async Task Forward(StreamReader reader, TextWriter output)
    {
        while (await reader.ReadLineAsync() is {} line) await output.WriteLineAsync(line);
    }

    internal static ProcessStartInfo CreateStartInfo(CliOptions options, string resonitePath, IEnumerable<string> files)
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
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.StandardOutputEncoding = Encoding.UTF8;
        startInfo.StandardErrorEncoding = Encoding.UTF8;
        startInfo.CreateNoWindow = true;
        startInfo.WorkingDirectory = AppContext.BaseDirectory;
        startInfo.Environment["RESOPON_NOPAUSE"] = "1";
        AddCliArguments(startInfo.ArgumentList, options, resonitePath, files);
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

    internal static void AddCliArguments(Collection<string> arguments, CliOptions options, string resonitePath, IEnumerable<string> files)
    {
        arguments.Add("--resonite-path");
        arguments.Add(resonitePath);
        if (!string.IsNullOrWhiteSpace(options.OutputDirectory))
        {
            arguments.Add("--output");
            arguments.Add(options.OutputDirectory);
        }
        if (options.AvatarId is {} id)
        {
            arguments.Add("--avatar-id");
            arguments.Add(id.ToString());
        }
        else if (!string.IsNullOrWhiteSpace(options.AvatarName))
        {
            arguments.Add("--avatar");
            arguments.Add(options.AvatarName);
        }
        if (options.NoAvatar)
        {
            arguments.Add("--no-avatar");
        }
        if (options.FaceTracking)
        {
            arguments.Add("--face-tracking");
        }
        if (options.NoProtection)
        {
            arguments.Add("--no-protection");
        }
        if (options.NoExpressionMenu)
        {
            arguments.Add("--no-expression-menu");
        }
        if (options.DefaultUserScale)
        {
            arguments.Add("--default-user-scale");
        }
        if (options.KeepWorkingFiles)
        {
            arguments.Add("--keep-working-files");
        }
        AddNullableFloat(arguments, "--view-forward", options.ViewForward);
        AddNullableFloat(arguments, "--view-up", options.ViewUp);
        AddNullableFloat(arguments, "--near-clip", options.NearClip);
        arguments.Add("--import-timeout");
        arguments.Add(options.ImportTimeoutSeconds.ToString(CultureInfo.InvariantCulture));
        foreach (string material in options.TransparentCutoutMaterials)
        {
            arguments.Add("--transparent-cutout");
            arguments.Add(material);
        }
        foreach (string file in files)
        {
            arguments.Add(file);
        }
    }

    private static void AddNullableFloat(Collection<string> arguments, string name, float? value)
    {
        if (!value.HasValue)
        {
            return;
        }

        arguments.Add(name);
        arguments.Add(value.Value.ToString(CultureInfo.InvariantCulture));
    }
}
