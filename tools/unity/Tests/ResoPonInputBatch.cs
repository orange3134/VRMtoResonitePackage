#if UNITY_EDITOR_WIN
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using ResoPon.Contracts;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ResoPonInputBatch
{
    [Serializable] private class Manifest { public Job[] cases; }
    [Serializable] private class Job
    {
        public string id, path, guid, sha256, sceneRoot, output;
    }
    [Serializable] private class Result
    {
        public string id, path, guid, sha256, after, unity, status, error, root, mode;
        public string avatarAsset, avatarGuid;
        public bool autoMapping;
        public int nodes, renderers;
    }

    public static async void Run()
    {
        try
        {
            var args = Environment.GetCommandLineArgs();
            var manifest = File.ReadAllText(args[Array.IndexOf(args, "-resoponInputs") + 1]);
            var jobs = JsonUtility.FromJson<Manifest>(manifest).cases;
            if (jobs == null || jobs.Length == 0) throw new InvalidDataException("No cases");
            foreach (var job in jobs)
            {
                Directory.CreateDirectory(job.output);
                var result = new Result { id = job.id, path = job.path, unity = Application.unityVersion };
                try
                {
                    result.sha256 = Hash(job.path);
                    if (!string.Equals(result.sha256, job.sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Source hash mismatch: " + job.path);
                    using var exporter = new ResoPonAvatarExporter(job.output);
                    AvatarInput data;
#if RESOPON_UNIVRM0
                    result.mode = "UniVRM0";
                    var instance = await VRM.VrmUtility.LoadBytesAsync(job.path, File.ReadAllBytes(job.path));
                    try { data = exporter.ExportScene(instance.gameObject, includeDescriptor: false); }
                    finally { UnityEngine.Object.DestroyImmediate(instance.gameObject); }
#else
                    result.guid = AssetDatabase.AssetPathToGUID(job.path);
                    if (string.IsNullOrEmpty(result.guid) || result.guid != job.guid)
                        throw new InvalidDataException("Unity GUID mismatch: " + job.path);
                    result.mode = ResoPonAvatarExporter.HasNdmf ? "NDMF" : "Direct";
                    void BeforeBake(GameObject root)
                    {
                        var hierarchy = ResoPonAvatarExporter.ReadHierarchy(root, out _, out _);
                        File.WriteAllText(Path.Combine(job.output, "before-bake.json"), JsonUtility.ToJson(hierarchy, true));
                        var animator = root.GetComponent<Animator>();
                        if (!animator || !animator.avatar) return;
                        result.avatarAsset = AssetDatabase.GetAssetPath(animator.avatar);
                        result.avatarGuid = AssetDatabase.AssetPathToGUID(result.avatarAsset);
                        if (AssetImporter.GetAtPath(result.avatarAsset) is ModelImporter model)
                            result.autoMapping = model.autoGenerateAvatarMappingIfUnspecified;
                    }
                    if (string.IsNullOrEmpty(job.sceneRoot))
                        data = exporter.Export(job.path, null, BeforeBake);
                    else
                    {
                        var scene = EditorSceneManager.OpenScene(job.path, OpenSceneMode.Additive);
                        try
                        {
                            var parts = job.sceneRoot.Split('/');
                            var root = scene.GetRootGameObjects().Single(o => o.name == parts[0]).transform;
                            foreach (var part in parts.Skip(1))
                                root = root.Cast<Transform>().Single(t => t.name == part);
                            data = exporter.Export(job.sceneRoot, root.gameObject, BeforeBake);
                        }
                        finally { EditorSceneManager.CloseScene(scene, true); }
                    }
#endif
                    result.root = data.Nodes[0].Name;
                    result.nodes = data.Nodes.Count;
                    result.renderers = data.Renderers.Count;
                    result.after = Hash(job.path);
                    if (result.sha256 != result.after) throw new IOException("Source changed during capture");
                    File.WriteAllText(Path.Combine(job.output, "avatar.json"), JsonUtility.ToJson(data, true));
                    result.status = "captured";
                }
                catch (Exception e)
                {
                    result.status = "failed";
                    result.error = e.ToString();
                    Debug.LogException(e);
                }
                File.WriteAllText(Path.Combine(job.output, "capture.json"), JsonUtility.ToJson(result, true));
                await Task.Yield();
            }
            EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            EditorApplication.Exit(1);
        }
    }

    private static string Hash(string path)
    {
        using var sha = SHA256.Create();
        using var stream = File.OpenRead(path);
        return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }
}
#endif
