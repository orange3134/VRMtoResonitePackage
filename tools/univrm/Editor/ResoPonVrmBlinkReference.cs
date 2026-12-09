using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UnityEditor;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;
#if RESOPON_VRM1
using UniVRM10;
#else
using VRM;
#endif

public static class ResoPonVrmBlinkReference
{
    [Serializable] private class Job { public string input, output; }
    [Serializable] private class Manifest { public Job[] cases; }
    [Serializable] private class Target { public string path, shape, side; public int index; }
    [Serializable] private class Projection
    {
        public string status = "captured";
        public List<Target> bindings = new List<Target>();
    }
    [Serializable] private class Capture
    {
        public string format = "resopon.univrm-blink";
        public int schemaVersion = 1;
        public string inputSha256, unityVersion, uniVrmVersion;
        public Projection blink = new Projection();
    }

    public static async void Run()
    {
        try
        {
            var args = Environment.GetCommandLineArgs();
            var flag = Array.IndexOf(args, "-resoponVrmBlink");
            if (flag < 0 || flag + 1 == args.Length) throw new ArgumentException("Missing -resoponVrmBlink manifest");
            var manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(args[flag + 1]));
            if (manifest.cases == null || manifest.cases.Length == 0) throw new InvalidDataException("Empty manifest");
            foreach (var job in manifest.cases) await Write(job);
            EditorApplication.Exit(0);
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            EditorApplication.Exit(1);
        }
    }

    private static async Task Write(Job job)
    {
        var bytes = File.ReadAllBytes(job.input);
        var capture = new Capture { unityVersion = Application.unityVersion };
        using (var sha = SHA256.Create())
            capture.inputSha256 = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
#if RESOPON_VRM1
        var package = PackageInfo.FindForAssembly(typeof(Vrm10Instance).Assembly);
        var instance = await Vrm10.LoadBytesAsync(bytes, canLoadVrm0X: false);
#else
        var package = PackageInfo.FindForAssembly(typeof(VRMBlendShapeProxy).Assembly);
        var instance = await VrmUtility.LoadBytesAsync(job.input, bytes);
#endif
        try
        {
            capture.uniVrmVersion = package?.version ?? UniGLTF.PackageVersion.VERSION;
            var root = instance.transform;
            var renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .ToLookup(r => AnimationUtility.CalculateTransformPath(r.transform, root), StringComparer.Ordinal);
            void Add(string side, string path, int index)
            {
                var renderer = renderers[path].Single();
                var mesh = renderer.sharedMesh;
                if (!mesh || index < 0 || index >= mesh.blendShapeCount)
                    throw new InvalidDataException($"Invalid {side} blink channel {path}[{index}]");
                if (!capture.blink.bindings.Any(t => t.side == side && t.path == path && t.index == index))
                    capture.blink.bindings.Add(new Target { path = path, index = index, side = side,
                        shape = mesh.GetBlendShapeName(index) });
            }
#if RESOPON_VRM1
            var expressions = instance.Vrm.Expression;
            void Read(string side, VRM10Expression expression)
            {
                if (!expression) return;
                foreach (var bind in expression.MorphTargetBindings) Add(side, bind.RelativePath, bind.Index);
            }
            Read("Combined", expressions.Blink);
            Read("Left", expressions.BlinkLeft);
            Read("Right", expressions.BlinkRight);
#else
            var proxy = root.GetComponent<VRMBlendShapeProxy>();
            if (!proxy || !proxy.BlendShapeAvatar) throw new InvalidDataException("Missing UniVRM BlendShapeAvatar");
            foreach (var clip in proxy.BlendShapeAvatar.Clips)
            {
                string side;
                switch (clip.Preset)
                {
                    case BlendShapePreset.Blink: side = "Combined"; break;
                    case BlendShapePreset.Blink_L: side = "Left"; break;
                    case BlendShapePreset.Blink_R: side = "Right"; break;
                    default: continue;
                }
                foreach (var bind in clip.Values) Add(side, bind.RelativePath, bind.Index);
            }
#endif
            using (var file = new FileStream(job.output, FileMode.CreateNew, FileAccess.Write))
            using (var writer = new StreamWriter(file)) writer.WriteLine(JsonUtility.ToJson(capture, true));
        }
        finally { UnityEngine.Object.DestroyImmediate(instance.gameObject); }
    }
}
