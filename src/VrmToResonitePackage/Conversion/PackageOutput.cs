namespace VrmToResonitePackage;

internal sealed class PackageOutput
{
    internal const string BatchFileVariable = "RESOPON_BATCH_OUTPUTS_FILE";
    private readonly HashSet<string> _completed = new(StringComparer.OrdinalIgnoreCase);

    public PackageOutput(string batchFile = null)
    {
        if (batchFile != null) _completed.UnionWith(File.ReadLines(batchFile));
    }

    public async Task<string> WriteAsync(string requestedPath, Func<Stream, Task> write)
    {
        string directory = Path.GetDirectoryName(requestedPath);
        string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        try
        {
            using (stream) await write(stream);
            string path = requestedPath;
            if (_completed.Contains(path))
            {
                string stem = Path.GetFileNameWithoutExtension(path);
                string extension = Path.GetExtension(path);
                for (int suffix = 2; ; suffix++)
                {
                    path = Path.Combine(directory, $"{stem} ({suffix}){extension}");
                    if (_completed.Contains(path) || Directory.Exists(path) || File.Exists(path)) continue;
                    try
                    {
                        File.Move(temporary, path);
                        break;
                    }
                    catch (IOException) when (File.Exists(path) || Directory.Exists(path))
                    {
                        // Another writer claimed this name after the existence check.
                    }
                }
            }
            else
            {
                File.Move(temporary, path, overwrite: true);
            }
            _completed.Add(path);
            return path;
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
