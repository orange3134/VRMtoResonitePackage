using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using VrmToResonitePackage.Unity;
using static AvatarInputSnapshot;

internal static class AvatarInputParity
{
    private sealed record Manifest(Job[] Cases);
    private sealed record Job(string Id, string Input, string[] Arguments, string Output, string InputHash,
        string Path, string Guid, string Sha256, string SceneRoot, string Error, Dictionary<string, string> Files,
        bool DependenciesVerified);
    private sealed record Capture(string Id, string Status, string Path, string Guid, string Sha256, string After,
        string Mode, string Root, string Error);
    private sealed record Difference(string Path, JsonNode Unity, JsonNode Standalone);
    private sealed record Result(string Id, string Mode, string Status, string[] Compared, string[] Different,
        int Differences, string Error, string HierarchyOrigin = null);
    private sealed record BakeChange(string Origin, JsonNode Before, JsonNode After, JsonNode Standalone);

    internal static string Hash(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(file));
    }

    internal static int Run(string manifest, string output, Action<UnityPackage, string> supplement)
    {
        var cases = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(manifest), Json).Cases;
        if (cases.Length == 0 || cases.Select(c => c.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != cases.Length)
            throw new InvalidDataException("Expected non-empty, unique case IDs.");
        if (Directory.Exists(output)) throw new IOException($"Output exists: {output}");
        Directory.CreateDirectory(output);
        var results = new List<Result>();
        foreach (var c in cases)
        {
            Result result;
            try
            {
                if (c.Error != null) throw new InvalidDataException(c.Error);
                if (string.IsNullOrWhiteSpace(c.Id) || c.Id is "." or ".." || c.Id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new InvalidDataException("Invalid case ID");
                result = Compare(c, Path.Combine(output, c.Id), supplement);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine($"{c.Id}: {error}");
                result = new(c.Id, null, "unverified", [], [], 0, error.Message);
            }
            Console.WriteLine($"{result.Id}: {result.Status} ({result.Differences}) {result.Error}");
            results.Add(result);
        }
        Write(output, "summary.json", results);
        foreach (var group in results.GroupBy(r => r.Status)) Console.WriteLine($"{group.Key}: {group.Count()}");
        if (results.Any(r => r.Status is "partial" or "unverified")) return 2;
        return results.Any(r => r.Differences > 0) ? 1 : 0;
    }

    private static Result Compare(Job job, string output, Action<UnityPackage, string> supplement)
    {
        if (job.Input.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase) &&
            (!job.DependenciesVerified || job.Files is not { Count: > 0 }))
            throw new InvalidDataException("Recapture the unitypackage to verify its imported dependencies.");

        void VerifyDependencies()
        {
            if (!job.Input.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) return;
            if (job.Files is not { Count: > 0 }) throw new InvalidDataException("Recapture prefab with dependency hashes.");
            foreach (var (path, digest) in job.Files)
                if (!string.Equals(File.Exists(path) ? Hash(path) : null, digest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Prefab dependency changed: {path}");
        }
        string Read(string file) => File.ReadAllText(Path.Combine(job.Output, file));
        var capture = JsonSerializer.Deserialize<Capture>(Read("capture.json"), Json);
        if (capture.Status != "captured") throw new InvalidDataException(capture.Error ?? "Capture failed");
        bool vrm = job.Input.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase);
        if (capture.Id != job.Id || capture.Path != job.Path || capture.Sha256 != job.Sha256 ||
            capture.After != job.Sha256 || job.InputHash != Hash(job.Input) ||
            (vrm ? job.Sha256 != job.InputHash || capture.Mode != "UniVRM0" :
                capture.Guid != job.Guid || capture.Mode is not ("NDMF" or "Direct")))
            throw new InvalidDataException("Capture and standalone input identities differ.");
        var name = job.Arguments switch
        {
            null or [] or [null] => null,
            ["--avatar", var avatar] => avatar,
            _ => throw new InvalidDataException("Unsupported selection arguments: " + string.Join(" ", job.Arguments))
        };
        Directory.CreateDirectory(output);
        VerifyDependencies();
        var editor = Editor(job.Output, vrm);
        Write(output, "unity.json", editor);
        var standalone = Standalone(job.Input, name, job.Guid, job.Sha256, job.SceneRoot,
            supplement == null ? null : package => supplement(package, job.Id), out string error);
        Write(output, "standalone.json", standalone);
        if (Hash(job.Input) != job.InputHash) throw new IOException("Source changed during comparison");
        VerifyDependencies();
        var compared = editor.Keys.Intersect(standalone.Keys).Order(StringComparer.Ordinal).ToArray();
        if (!editor.Keys.ToHashSet().SetEquals(standalone.Keys) || compared.Length == 0)
            error ??= "Incomplete projection";
        var differences = new Dictionary<string, List<Difference>>();
        foreach (string key in compared)
        {
            var changes = new List<Difference>();
            Diff("", JsonSerializer.SerializeToNode(editor[key], Json), JsonSerializer.SerializeToNode(standalone[key], Json), changes);
            if (changes.Count > 0) differences[key] = changes;
        }
        Write(output, "diff.json", differences);
        string beforeFile = Path.Combine(job.Output, "before-bake.json");
        string origin = capture.Mode == "NDMF" && File.Exists(beforeFile)
            ? CompareBake(output, BeforeBake(beforeFile), editor, standalone) : null;
        string status = error != null ? "partial" : differences.Count == 0 ? "matched" : "different";
        return new(job.Id, supplement == null ? capture.Mode : capture.Mode + "+dependencies", status, compared, differences.Keys.ToArray(), differences.Values.Sum(x => x.Count), error, origin);
    }

    private static string CompareBake(string output, Dictionary<string, object> before,
        Dictionary<string, object> after, Dictionary<string, object> standalone)
    {
        var report = new Dictionary<string, SortedDictionary<string, BakeChange>>();
        foreach (var (section, value) in before)
        {
            var original = JsonSerializer.SerializeToNode(value, Json).AsObject();
            var baked = JsonSerializer.SerializeToNode(after[section], Json).AsObject();
            var saved = standalone.TryGetValue(section, out var data) ? JsonSerializer.SerializeToNode(data, Json).AsObject() : null;
            var changes = report[section] = new(StringComparer.Ordinal);
            foreach (var key in original.Select(p => p.Key).Union(baked.Select(p => p.Key)).Union(saved?.Select(p => p.Key) ?? []))
            {
                var a = original[key];
                var b = baked[key];
                var s = saved?[key];
                bool changed = !Same(a, b);
                if (!changed && (saved == null || Same(b, s))) continue;
                string origin = saved == null ? "unverified" :
                    Same(b, s) ? "resolved" : !changed ? "preExisting" : Same(a, s) ? "bakeOnly" : "mixed";
                changes.Add(key, new(origin, a, b, s));
            }
        }
        Write(output, "bake.json", report);
        if (!standalone.ContainsKey("transforms")) return "unverified";
        var origins = report["transforms"].Values.Select(c => c.Origin).Where(o => o != "resolved").Distinct().ToArray();
        return origins.Length switch { 0 => "matched", 1 => origins[0], _ => "mixed" };

        static bool Same(JsonNode a, JsonNode b)
        {
            var changes = new List<Difference>();
            Diff("", a, b, changes);
            return changes.Count == 0;
        }
    }

    private static void Write(string directory, string file, object value)
    {
        using var stream = new FileStream(Path.Combine(directory, file), FileMode.CreateNew);
        JsonSerializer.Serialize(stream, value, new JsonSerializerOptions(Json) { WriteIndented = true });
    }

    private static void Diff(string path, JsonNode a, JsonNode b, List<Difference> changes)
    {
        if (a is JsonObject left && b is JsonObject right)
        {
            foreach (string key in left.Select(k => k.Key).Union(right.Select(k => k.Key)).Order(StringComparer.Ordinal))
            {
                string child = path + "/" + key.Replace("~", "~0").Replace("/", "~1");
                if (!left.ContainsKey(key) || !right.ContainsKey(key)) changes.Add(new(child, left[key], right[key]));
                else Diff(child, left[key], right[key], changes);
            }
        }
        else if (a is JsonArray x && b is JsonArray y)
        {
            for (int i = 0; i < Math.Max(x.Count, y.Count); i++)
            {
                if (i >= x.Count || i >= y.Count) changes.Add(new($"{path}/{i}", x.ElementAtOrDefault(i), y.ElementAtOrDefault(i)));
                else Diff($"{path}/{i}", x[i], y[i], changes);
            }
        }
        else if (a?.GetValueKind() == JsonValueKind.Number && b?.GetValueKind() == JsonValueKind.Number)
        {
            if (Math.Abs(a.GetValue<double>() - b.GetValue<double>()) > 1e-5) changes.Add(new(path, a, b));
        }
        else if (!JsonNode.DeepEquals(a, b)) changes.Add(new(path, a, b));
    }
}
