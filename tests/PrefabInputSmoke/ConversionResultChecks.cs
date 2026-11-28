using VrmToResonitePackage;

internal static class ConversionResultChecks
{
    internal static void Run(string directory)
    {
        string package = Path.Combine(directory, "変換済み.resonitepackage");
        string failedLog = ConversionRunResult.NewLogPath(directory, "convert");
        string successLog = ConversionRunResult.NewLogPath(directory, "convert");
        File.WriteAllText(package, "existing package");
        File.WriteAllText(failedLog, "first job failed");
        File.WriteAllText(successLog, "another job succeeded");
        string output = ConversionRunResult.OutputPrefix + package;
        var failed = ConversionRunResult.FromChildProcess(1, ConversionRunResult.LogPrefix + failedLog,
            "", 2, directory);
        var success = ConversionRunResult.FromChildProcess(0, ConversionRunResult.LogPrefix + successLog + "\r\n" + output,
            "", 1, directory);
        var partial = ConversionRunResult.FromChildProcess(1, ConversionRunResult.LogPrefix + failedLog + "\n" + output,
            "", 3, directory);
        var batch = ConversionRunResult.Combine([failed, success]);
        if (failed.OutputFiles.Count != 0 || failed.Failures != 2 || batch.LogPath != failedLog ||
            batch.ExitCode != 1 || batch.Failures != 2 || !batch.OutputFiles.SequenceEqual([package]) ||
            partial.Failures != 2 || !partial.OutputFiles.SequenceEqual([package]))
            throw new Exception("Mixed GUI results must keep the failed child's log and only confirmed packages");

        var startupFailure = ConversionRunResult.FromChildProcess(3, "", "early startup error", 1, directory);
        var missing = ConversionRunResult.FromChildProcess(0, output + ".missing", "", 1, directory);
        if (!File.ReadAllText(startupFailure.LogPath).Contains("early startup error") ||
            missing.ExitCode == 0 || missing.OutputFiles.Count != 0 || !File.ReadAllText(missing.LogPath).Contains("found 0") ||
            startupFailure.LogPath == missing.LogPath)
            throw new Exception("Early process failures and missing outputs must have their own diagnostics");
        Console.WriteLine("PASS: Parallel and mixed GUI jobs retain their own logs and confirmed outputs");
    }

    internal static void CheckConcurrentStartup(string root)
    {
        var db = new LocalDbMaintenance(Path.Combine(root, "ResoPon"));
        using var first = db.CreateRunDataDirectory(out string starting);
        string key = Path.Combine(starting, "LocalKey.bin");
        File.WriteAllText(key, "test identity");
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
