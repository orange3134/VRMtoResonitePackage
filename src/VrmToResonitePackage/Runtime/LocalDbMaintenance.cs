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
        // The shared data directory used by older versions is no longer needed.
        string legacy = Path.Combine(_root, "Data");
        if (Directory.Exists(legacy)) TryDeleteDirectory(legacy);
        foreach (string directory in Directory.GetDirectories(_root, "Data-*"))
        {
            // Earlier releases used just the first eight hex digits of the run GUID.
            string suffix = Path.GetFileName(directory)["Data-".Length..];
            if (suffix.Length is 8 or 32 && suffix.All(char.IsAsciiHexDigit))
                TryDeleteDirectory(directory);
        }
    }

    public bool PreserveRunIdentity(string directory)
    {
        try
        {
            string keyFile = Path.Combine(directory, "LocalKey.bin");
            if (File.Exists(SharedLocalKeyFile)) return true;
            // Publish only a complete key. Concurrent first runs keep the first published identity.
            string temporary = Path.Combine(directory, $"LocalKey-{Guid.NewGuid():N}.tmp");
            try
            {
                File.Copy(keyFile, temporary);
                try { File.Move(temporary, SharedLocalKeyFile); }
                catch (IOException) when (File.Exists(SharedLocalKeyFile)) { }
            }
            catch (FileNotFoundException) when (!File.Exists(keyFile))
            {
                // The engine can exit before generating a key.
            }
            finally
            {
                File.Delete(temporary);
            }
            return true;
        }
        catch (Exception ex)
        {
            UniLog.Warning("LocalKeyの保存に失敗しました: " + ex.Message);
            return false;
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
            if (!string.Equals(Path.GetDirectoryName(fullPath), _root, StringComparison.OrdinalIgnoreCase) ||
                (File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
            {
                return;
            }
            using var runLock = OpenRunLock(fullPath, FileMode.OpenOrCreate);
            if (!PreserveRunIdentity(fullPath)) return;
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
