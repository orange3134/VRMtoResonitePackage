using Elements.Core;

namespace VrmToResonitePackage;

/// <summary>
/// FrooxEngine's LocalDB (an encrypted LiteDB in the data directory) is strictly
/// single-process; concurrent converter instances (GUI children, CLI runs) sharing
/// one directory corrupt it, which surfaces as "LiteDB.LiteException: Invalid
/// password" on the next start. Every engine run therefore gets its own throwaway
/// data directory, swept on the next start after the owning process releases its lock.
/// Only LocalKey.bin (the machine identity) is shared between runs.
/// </summary>
internal sealed class LocalDbMaintenance(string managedDataRoot)
{
    public static LocalDbMaintenance CurrentUser { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ResoPon"));

    private readonly string _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(managedDataRoot));
    private string SharedLocalKeyFile => Path.Combine(_root, "LocalKey.bin");

    /// <summary>Keep the returned lock open while starting and running the engine.</summary>
    public FileStream CreateRunDataDirectory(out string directory)
    {
        Directory.CreateDirectory(_root);
        CleanupOrphans();
        directory = Path.Combine(_root, "Data-" + Guid.NewGuid().ToString("N"));
        // Claim the name before publishing the directory to other processes' sweeps.
        var runLock = OpenRunLock(directory, FileMode.CreateNew);
        try
        {
            Directory.CreateDirectory(directory);
            if (File.Exists(SharedLocalKeyFile))
                File.Copy(SharedLocalKeyFile, Path.Combine(directory, "LocalKey.bin"));
            return runLock;
        }
        catch
        {
            runLock.Dispose();
            throw;
        }
    }

    private static FileStream OpenRunLock(string directory, FileMode mode) =>
        new(directory + ".lock", mode, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);

    private void CleanupOrphans()
    {
        foreach (string directory in Directory.GetDirectories(_root, "Data-*"))
        {
            TryDeleteDirectory(directory);
        }
        // The shared data directory used by older versions is no longer needed.
        string legacy = Path.Combine(_root, "Data");
        if (Directory.Exists(legacy))
        {
            PreserveRunIdentity(legacy);
            TryDeleteDirectory(legacy);
        }
    }

    public void PreserveRunIdentity(string directory)
    {
        try
        {
            string keyFile = Path.Combine(directory, "LocalKey.bin");
            if (File.Exists(keyFile) && !File.Exists(SharedLocalKeyFile))
            {
                File.Copy(keyFile, SharedLocalKeyFile);
            }
        }
        catch (Exception ex)
        {
            UniLog.Warning("LocalKeyの保存に失敗しました: " + ex.Message);
        }
    }

    /// <summary>
    /// Deletes a per-run data directory unless another (live) converter process still
    /// holds the startup lock or the engine's Instance.lock.
    /// </summary>
    private void TryDeleteDirectory(string directory)
    {
        try
        {
            // Never operate outside the managed root.
            string fullPath = Path.GetFullPath(directory);
            if (!string.Equals(Path.GetDirectoryName(fullPath), _root, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            using var runLock = OpenRunLock(fullPath, FileMode.OpenOrCreate);
            string instanceLock = Path.Combine(fullPath, "Instance.lock");
            if (File.Exists(instanceLock))
            {
                // Engine holds this open with FileShare.None while running.
                using FileStream probe = File.Open(instanceLock, FileMode.Open, FileAccess.Write, FileShare.None);
            }
            Directory.Delete(fullPath, recursive: true);
        }
        catch
        {
            // In use by a live run (or transiently locked) — the next start retries.
        }
    }
}
