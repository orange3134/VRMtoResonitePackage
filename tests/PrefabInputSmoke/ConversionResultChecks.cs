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

        var launchFailure = ConversionRunResult.RunChildAsync(
            () => new System.Diagnostics.ProcessStartInfo(Path.Combine(directory, "missing-converter.exe")),
            2, directory).GetAwaiter().GetResult();
        var mixed = ConversionRunResult.Combine([success, launchFailure]);
        if (mixed.Failures != 2 || mixed.LogPath != launchFailure.LogPath || !File.Exists(mixed.LogPath) ||
            !mixed.OutputFiles.SequenceEqual([package]))
            throw new Exception("A child that cannot launch must retain the other jobs' outputs");

        CheckPackageWrites(directory).GetAwaiter().GetResult();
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
