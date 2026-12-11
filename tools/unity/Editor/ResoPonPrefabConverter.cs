#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

public static class ResoPonPrefabConverter
{
    private const string Menu = "Assets/ResonitePackageへ変換";
    private const string ExePreference = "ResoPon.ConverterExecutable";

    [Serializable]
    private class Input
    {
        public int Version = 1;
        public string PrefabGuid;
        public List<Asset> Assets = new List<Asset>();
    }

    [Serializable]
    private class Asset
    {
        public string Guid, LogicalPath, DiskPath;
    }

    [MenuItem(Menu, true)]
    private static bool CanConvert()
    {
        var path = AssetDatabase.GetAssetPath(Selection.activeObject);
        return Selection.objects.Length == 1 && Selection.activeObject is GameObject
            && path.StartsWith("Assets/", StringComparison.Ordinal)
            && path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase);
    }

    [MenuItem(Menu)]
    private static async void Convert()
    {
        string path = AssetDatabase.GetAssetPath(Selection.activeObject);
        string exe = EditorPrefs.GetString(ExePreference);
        bool chooseExecutable = !File.Exists(exe);
        if (chooseExecutable)
        {
            exe = EditorUtility.OpenFilePanel("ResoPon.exe を選択", "", "exe");
            if (string.IsNullOrEmpty(exe)) return;
        }

        string work = Path.GetFullPath(Path.Combine("Library", "ResoPon", Guid.NewGuid().ToString("N")));
        EditorApplication.LockReloadAssemblies();
        try
        {
            Directory.CreateDirectory(work);
            string input = ExportInput(path, work);
            string output = Path.GetDirectoryName(Path.GetFullPath(path));
            var start = new ProcessStartInfo(exe, $"\"{input}\" -o \"{output}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                RedirectStandardError = true,
                StandardErrorEncoding = System.Text.Encoding.UTF8,
            };
            start.EnvironmentVariables["RESOPON_NOPAUSE"] = "1";
            using (var process = Process.Start(start))
            {
                Debug.Log($"ResoPon で変換中: {path}");
                var messages = process.StandardOutput.ReadToEndAsync();
                var errors = process.StandardError.ReadToEndAsync();
                await Task.Run(() => process.WaitForExit());
                string error = await errors;
                if (process.ExitCode != 0)
                    throw new InvalidOperationException($"ResoPon 終了コード {process.ExitCode}\n{error}");
                const string prefix = "RESOPON_OUTPUT:";
                string result = (await messages).Split('\n').LastOrDefault(line => line.StartsWith(prefix, StringComparison.Ordinal));
                string package = result?.Substring(prefix.Length).Trim();
                if (!File.Exists(package)) throw new IOException("ResoPon の出力ファイルを確認できません。");
                if (chooseExecutable) EditorPrefs.SetString(ExePreference, exe);
                AssetDatabase.Refresh();
                Debug.Log($"ResoPon 変換完了: {package}");
            }
        }
        catch (Exception error)
        {
            Debug.LogException(error);
        }
        finally
        {
            EditorApplication.UnlockReloadAssemblies();
            if (Directory.Exists(work)) Directory.Delete(work, true);
        }
    }

    private static string ExportInput(string source, string work)
    {
        string folderGuid = AssetDatabase.CreateFolder("Assets", "ResoPonExport_" + Guid.NewGuid().ToString("N"));
        string folder = AssetDatabase.GUIDToAssetPath(folderGuid);
        if (string.IsNullOrEmpty(folder)) throw new IOException("一時Prefabのフォルダを作成できません。");
        try
        {
            string staged = folder + "/" + Path.GetFileName(source);
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(source);
                var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                PrefabUtility.SaveAsPrefabAsset(root, staged, out bool saved);
                if (!saved) throw new IOException($"変換用Prefabを保存できません: {source}");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }

            string snapshot = Path.Combine(work, "resolved.prefab");
            File.Copy(staged, snapshot);
            File.Copy(staged + ".meta", snapshot + ".meta");
            var input = new Input { PrefabGuid = AssetDatabase.AssetPathToGUID(staged) };
            foreach (string logical in AssetDatabase.GetDependencies(staged, true))
            {
                if (!logical.StartsWith("Assets/", StringComparison.Ordinal)
                    && !logical.StartsWith("Packages/", StringComparison.Ordinal)) continue;
                if (AssetDatabase.IsValidFolder(logical)) continue;
                input.Assets.Add(new Asset
                {
                    Guid = AssetDatabase.AssetPathToGUID(logical),
                    LogicalPath = logical == staged ? source : logical,
                    DiskPath = logical == staged ? snapshot : Path.GetFullPath(FileUtil.GetPhysicalPath(logical)),
                });
            }
            string manifest = Path.Combine(work, "avatar.resoponinput");
            File.WriteAllText(manifest, JsonUtility.ToJson(input));
            return manifest;
        }
        finally
        {
            AssetDatabase.DeleteAsset(folder);
        }
    }
}
#endif
