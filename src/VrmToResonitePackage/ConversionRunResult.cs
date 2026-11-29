using System.ComponentModel;
using System.Diagnostics;

namespace VrmToResonitePackage;

internal sealed record ConversionRunResult(int ExitCode, IReadOnlyList<string> OutputFiles, string LogPath, int Failures)
{
    internal const string LogPrefix = "RESOPON_LOG:";
    internal const string OutputPrefix = "RESOPON_OUTPUT:";

    internal static string NewLogPath(string directory, string prefix) =>
        Path.Combine(directory, $"{prefix}_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}.log");

    internal static async Task<ConversionRunResult> RunChildAsync(Func<ProcessStartInfo> createStartInfo,
        int inputCount, string logsDirectory)
    {
        int exitCode;
        string stdout, stderr;
        try
        {
            var result = await Process.RunAndCaptureTextAsync(createStartInfo());
            (exitCode, stdout, stderr) = (result.ExitStatus.ExitCode, result.StandardOutput, result.StandardError);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return FromChildProcess(1, "", ex.ToString(), inputCount, logsDirectory);
        }
        return FromChildProcess(exitCode, stdout, stderr, inputCount, logsDirectory);
    }

    internal static ConversionRunResult FromChildProcess(int exitCode, string stdout, string stderr,
        int inputCount, string logsDirectory)
    {
        string[] lines = stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<string> ReportedFiles(string prefix) => lines
            .Where(line => line.StartsWith(prefix, StringComparison.Ordinal))
            .Select(line => line[prefix.Length..])
            .Where(File.Exists);

        string[] outputs = ReportedFiles(OutputPrefix).ToArray();
        string logPath = ReportedFiles(LogPrefix).FirstOrDefault();
        if (exitCode == 0 && outputs.Length != inputCount)
        {
            stderr += $"{Environment.NewLine}Expected {inputCount} output package(s), found {outputs.Length}.";
            exitCode = 1;
            logPath = null;
        }
        if (exitCode != 0 && logPath == null)
        {
            Directory.CreateDirectory(logsDirectory);
            logPath = NewLogPath(logsDirectory, "gui_process");
            File.WriteAllText(logPath, stdout + Environment.NewLine + stderr);
        }
        return new(exitCode, outputs, logPath, exitCode == 0 ? 0 : Math.Max(1, inputCount - outputs.Length));
    }

    internal static ConversionRunResult Combine(IReadOnlyList<ConversionRunResult> jobs)
    {
        var representative = jobs.FirstOrDefault(job => job.ExitCode != 0) ?? jobs[^1];
        return new(representative.ExitCode, jobs.SelectMany(job => job.OutputFiles).ToArray(),
            representative.LogPath, jobs.Sum(job => job.Failures));
    }
}
