#if UNITY_EDITOR
// Synthetic Unity-authored fixtures; no third-party avatar data.
// Copy to Assets/Editor with the Unity exporter scripts, then invoke Run in batch mode.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class ResoPonResolvedReferenceSmoke
{
    [Serializable] private class Snapshot { public int schemaVersion; public Sections sections; }
    [Serializable] private class Sections { public Record[] transforms, renderers, physBones, colliders; }
    [Serializable] private class Record
    {
        public string id, path, name, root;
        public bool activeInHierarchy;
        public Vector3 localScale;
        public Asset[] materials;
        public string[] colliders;
    }
    [Serializable] private class Asset { public string guid; }

    public static void Run()
    {
        try { Test(); Debug.Log("ResoPon resolved smoke PASS"); EditorApplication.Exit(0); }
        catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
    }

    private static void Test()
    {
        string output = Environment.GetEnvironmentVariable("RESOPON_REFERENCE_SMOKE_OUT");
        if (string.IsNullOrEmpty(output)) throw new InvalidOperationException("Set RESOPON_REFERENCE_SMOKE_OUT.");
        Directory.CreateDirectory(output);
        string directory = "Assets/ResoPonReferenceSmoke_" + Guid.NewGuid().ToString("N");
        AssetDatabase.CreateFolder("Assets", directory.Substring("Assets/".Length));
        var mesh = new Mesh { name = "Synthetic triangle" };
        mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
        mesh.triangles = new[] { 0, 1, 2 };
        AssetDatabase.CreateAsset(mesh, directory + "/mesh.asset");
        var a = new Material(Shader.Find("Standard"));
        var b = new Material(Shader.Find("Standard"));
        AssetDatabase.CreateAsset(a, directory + "/a.mat");
        AssetDatabase.CreateAsset(b, directory + "/b.mat");
        Type boneType = FindType("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone");
        Type colliderType = FindType("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBoneCollider");
        var source = new GameObject("Base");
        AddRenderer(source.transform, "Face", mesh, a, b);
        AddRenderer(source.transform, "RemoveRenderer", mesh, a);
        new GameObject("Removed").transform.SetParent(source.transform, false);
        var collision = new GameObject("Collision");
        collision.transform.SetParent(source.transform, false);
        Component collider = collision.AddComponent(colliderType);
        Component bone = source.AddComponent(boneType);
        SetCollider(bone, collider);
        string basePath = directory + "/base.prefab";
        var prefab = PrefabUtility.SaveAsPrefabAsset(source, basePath);
        UnityEngine.Object.DestroyImmediate(source);
        var variant = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        variant.transform.localScale = Vector3.one * 2;
        var face = variant.transform.Find("Face").GetComponent<MeshRenderer>();
        face.enabled = false;
        face.sharedMaterials = new[] { b, a };
        PrefabUtility.RecordPrefabInstancePropertyModifications(face);
        PrefabUtility.RecordPrefabInstancePropertyModifications(variant.transform);
        UnityEngine.Object.DestroyImmediate(variant.transform.Find("Removed").gameObject);
        UnityEngine.Object.DestroyImmediate(variant.transform.Find("RemoveRenderer").GetComponent<MeshRenderer>());
        AddRenderer(variant.transform, "Added", mesh, b);
        GameObject first = null;
        for (int i = 0; i < 2; ++i)
        {
            var nested = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            nested.name = "Twin";
            nested.transform.SetParent(variant.transform, false);
            if (i == 0) first = nested;
            if (i == 1) nested.SetActive(false);
        }
        SetCollider(variant.GetComponent(boneType), first.transform.Find("Collision").GetComponent(colliderType));
        string variantPath = directory + "/variant.prefab";
        var saved = PrefabUtility.SaveAsPrefabAsset(variant, variantPath);
        UnityEngine.Object.DestroyImmediate(variant);
        Check(PrefabUtility.GetPrefabAssetType(saved) == PrefabAssetType.Variant, "Fixture must be a Variant");
        byte[] before = File.ReadAllBytes(variantPath);
        string one = Path.Combine(output, "first.json"), two = Path.Combine(output, "second.json");
        ResoPonReferenceExporter.Export(variantPath, one, "resolved");
        ResoPonReferenceExporter.Export(variantPath, two, "resolved");
        Check(File.ReadAllText(one) == File.ReadAllText(two), "Repeated instantiations must produce identical snapshots");
        Check(before.SequenceEqual(File.ReadAllBytes(variantPath)), "Source prefab was modified");
        var snapshot = JsonUtility.FromJson<Snapshot>(File.ReadAllText(one));
        Check(snapshot.schemaVersion == 2, "Wrong schema");
        var transforms = snapshot.sections.transforms;
        Check(transforms.Single(r => r.id == "r").localScale == Vector3.one * 2, "Root scale override missing");
        Check(!transforms.Any(r => r.path == "Removed"), "Removed object present");
        Check(!snapshot.sections.renderers.Any(r => r.path == "RemoveRenderer"), "Removed component present");
        Check(snapshot.sections.renderers.Any(r => r.path == "Added"), "Added renderer missing");
        var twins = transforms.Where(r => r.path == "Twin").ToArray();
        Check(twins.Length == 2 && twins[0].id != twins[1].id, "Repeated instance identity collision");
        Check(twins.Count(r => !r.activeInHierarchy) == 1, "Inactive nested prefab missing");
        var capturedFace = snapshot.sections.renderers.Single(r => r.path == "Face");
        Check(capturedFace.materials[0].guid == AssetDatabase.AssetPathToGUID(directory + "/b.mat"), "Material order override missing");
        Check(snapshot.sections.physBones.Length == 3 && snapshot.sections.colliders.Length == 3, "Inherited/nested physics missing");
        var rootBone = snapshot.sections.physBones.Single(r => r.path == "");
        Check(rootBone.colliders[0].StartsWith(twins[0].id + "/", StringComparison.Ordinal), "Cross-instance collider override missing");
        bool rejected = false;
        try { ResoPonReferenceExporter.Export(variantPath, Path.Combine(output, "authored.json"), "authored"); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected && !File.Exists(Path.Combine(output, "authored.json")), "Legacy projection must remain strict");
        rejected = false;
        try { ResoPonReferenceExporter.Export(variantPath, one, "resolved"); }
        catch (IOException) { rejected = true; }
        Check(rejected && File.ReadAllText(one) == File.ReadAllText(two), "Existing baseline overwritten");
        CheckBlinkNames();
        CheckConnectedBlinkGates();
        CheckExpressionParameterDefaults();
    }

    public static void CheckExpressionParameterDefaults()
    {
        string directory = "Assets/ResoPonBlinkDefaults_" + Guid.NewGuid().ToString("N");
        AssetDatabase.CreateFolder("Assets", directory.Substring("Assets/".Length));
        var avatar = new GameObject("Avatar", typeof(Animator));
        var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, triangles = new[] { 0, 1, 2 } };
        var expressionParameters = ScriptableObject.CreateInstance(FindType("VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionParameters"));
        try
        {
            var body = new GameObject("Body", typeof(SkinnedMeshRenderer));
            body.transform.SetParent(avatar.transform, false);
            var skin = body.GetComponent<SkinnedMeshRenderer>();
            mesh.AddBlendShapeFrame("Blink", 100, new[] { Vector3.up, Vector3.zero, Vector3.zero },
                new Vector3[3], new Vector3[3]);
            skin.sharedMesh = mesh;
            var clip = new AnimationClip();
            var binding = EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "blendShape.Blink");
            AnimationUtility.SetEditorCurve(clip, binding,
                new AnimationCurve(new Keyframe(0, 0), new Keyframe(.25f, 100), new Keyframe(.35f, 100), new Keyframe(.5f, 0)));
            AssetDatabase.CreateAsset(clip, directory + "/Blink.anim");
            var fx = AnimatorController.CreateAnimatorControllerAtPath(directory + "/Defaults.controller");
            var machine = fx.layers[0].stateMachine;
            var idle = machine.AddState("Idle");
            var blinking = machine.AddState("Blinking");
            blinking.motion = clip;
            var transition = idle.AddTransition(blinking);
            transition.hasExitTime = false;
            transition.duration = 0;
            transition.AddCondition(AnimatorConditionMode.Equals, 2, "FaceSet");
            transition.AddCondition(AnimatorConditionMode.If, 0, "AnimateFace");
            transition.AddCondition(AnimatorConditionMode.Greater, 0.25f, "BlinkAmount");
            fx.AddParameter("FaceSet", AnimatorControllerParameterType.Int);
            fx.AddParameter("AnimateFace", AnimatorControllerParameterType.Bool);
            fx.AddParameter("BlinkAmount", AnimatorControllerParameterType.Float);

            var data = new SerializedObject(expressionParameters);
            var parameters = data.FindProperty("parameters");
            parameters.arraySize = 3;
            SetDefault(0, "FaceSet", "Int", 2);
            SetDefault(1, "AnimateFace", "Bool", 1);
            SetDefault(2, "BlinkAmount", "Float", 0.5f);
            data.ApplyModifiedPropertiesWithoutUndo();

            var capture = CaptureBlinkFx(avatar, skin, fx, expressionParameters);
            Check(capture.status == "captured" && capture.bindings.Count == 1 &&
                capture.bindings.Exists(b => b.path == "Body" && b.shape == "Blink" && b.index == 0 && b.side == "Combined"),
                "Expression parameter defaults did not start blink: " + capture.status + " " + capture.reason);
            Check(CaptureBlinkFx(avatar, skin, fx, expressionParameters, false).bindings.Count == 0,
                "Expression parameter defaults were applied with custom expressions disabled");
            Debug.Log("Expression parameter defaults PASS");

            void SetDefault(int index, string name, string valueType, float value)
            {
                var parameter = parameters.GetArrayElementAtIndex(index);
                parameter.FindPropertyRelative("name").stringValue = name;
                var type = parameter.FindPropertyRelative("valueType");
                type.enumValueIndex = Array.IndexOf(type.enumNames, valueType);
                parameter.FindPropertyRelative("defaultValue").floatValue = value;
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(avatar);
            UnityEngine.Object.DestroyImmediate(mesh);
            UnityEngine.Object.DestroyImmediate(expressionParameters);
            AssetDatabase.DeleteAsset(directory);
        }
    }

    public static void CheckConnectedBlinkGates()
    {
        string directory = "Assets/ResoPonBlinkGates_" + Guid.NewGuid().ToString("N");
        AssetDatabase.CreateFolder("Assets", directory.Substring("Assets/".Length));
        var avatar = new GameObject("Avatar", typeof(Animator));
        var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up }, triangles = new[] { 0, 1, 2 } };
        try
        {
            var body = new GameObject("Body", typeof(SkinnedMeshRenderer));
            body.transform.SetParent(avatar.transform, false);
            var skin = body.GetComponent<SkinnedMeshRenderer>();
            skin.sharedMesh = mesh;
            var fx = AnimatorController.CreateAnimatorControllerAtPath(directory + "/Gated.controller");
            fx.layers[0].stateMachine.AddState("Idle").writeDefaultValues = false;
            AddLoop("BlinkA", "GateA", true, 1);
            AddLoop("BlinkB", "GateB", false, 1);
            AddLoop("BlinkC", "GateC", true, 0);
            AssetDatabase.SaveAssets();
            var capture = CaptureBlinkFx(avatar, skin, fx);
            var observed = capture.bindings.Select(b => b.path + "/" + b.shape).OrderBy(s => s).ToArray();
            Check(capture.status == "captured" && observed.SequenceEqual(new[] { "Body/BlinkA", "Body/BlinkB" }),
                "Connected blink gates: " + capture.status + " " + capture.reason + " [" + string.Join(", ", observed) + "]");
            Debug.Log("Connected blink gates PASS");

            void AddLoop(string shape, string gate, bool active, float weight)
            {
                mesh.AddBlendShapeFrame(shape, 100, new[] { Vector3.up, Vector3.zero, Vector3.zero },
                    new Vector3[3], new Vector3[3]);
                fx.AddParameter(new AnimatorControllerParameter { name = gate, type = AnimatorControllerParameterType.Bool, defaultBool = !active });
                fx.AddLayer(gate);
                var configured = fx.layers;
                var layerGraph = configured[configured.Length - 1];
                layerGraph.defaultWeight = weight;
                fx.layers = configured;
                var state = layerGraph.stateMachine;
                var idle = state.AddState("Startup");
                var closed = state.AddState("Blinking");
                var opened = state.AddState("Reopened");
                idle.writeDefaultValues = closed.writeDefaultValues = opened.writeDefaultValues = false;
                closed.motion = Pose("Closed", 100);
                opened.motion = Pose("Open", 0);
                Edge(idle, closed, active);
                Edge(closed, opened, active);
                Edge(opened, closed, active);
                Edge(opened, idle, !active);

                AnimationClip Pose(string suffix, float value)
                {
                    var clip = new AnimationClip();
                    var binding = EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "blendShape." + shape);
                    AnimationUtility.SetEditorCurve(clip, binding, AnimationCurve.Constant(0, 1, value));
                    AssetDatabase.CreateAsset(clip, directory + "/" + gate + suffix + ".anim");
                    return clip;
                }
                void Edge(AnimatorState from, AnimatorState to, bool enabled)
                {
                    var edge = from.AddTransition(to);
                    edge.hasExitTime = false;
                    edge.hasFixedDuration = true;
                    edge.duration = .1f;
                    edge.AddCondition(enabled ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0, gate);
                }
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(avatar);
            UnityEngine.Object.DestroyImmediate(mesh);
            AssetDatabase.DeleteAsset(directory);
        }
    }

    public static void CheckBlinkNames()
    {
        string directory = "Assets/ResoPonBlinkNames_" + Guid.NewGuid().ToString("N");
        AssetDatabase.CreateFolder("Assets", directory.Substring("Assets/".Length));
        try
        {
            Sample("Japanese", new[] { "瞬目" }, new[] { "Combined" });
            Sample("Lashes", new[] { "blink_L_lash", "blink_R_lash" }, new[] { "Left", "Right" });
            Sample("Eyelids", new[] { "Eyelid_L", "Eyelid_R" }, new[] { "Left", "Right" });
            Sample("JapaneseLids", new[] { "目閉じ_左", "目閉じ_右" }, new[] { "Left", "Right" });
            Sample("UnrelatedLids", new[] { "Eyelid_L", "EyeCloseUpper_R" }, Array.Empty<string>());
        }
        finally { AssetDatabase.DeleteAsset(directory); }

        void Sample(string label, string[] shapes, string[] sides)
        {
            var avatar = new GameObject("Avatar", typeof(Animator));
            var mesh = new Mesh { vertices = new[] { Vector3.zero, Vector3.right, Vector3.up },
                triangles = new[] { 0, 1, 2 } };
            try
            {
                var body = new GameObject("Body", typeof(SkinnedMeshRenderer));
                body.transform.SetParent(avatar.transform, false);
                var skin = body.GetComponent<SkinnedMeshRenderer>();
                var clip = new AnimationClip();
                var pulse = new AnimationCurve(new Keyframe(0, 0), new Keyframe(.25f, 100), new Keyframe(.5f, 0), new Keyframe(1, 0));
                foreach (string shape in shapes)
                {
                    mesh.AddBlendShapeFrame(shape, 100, new[] { Vector3.up, Vector3.zero, Vector3.zero },
                        new Vector3[3], new Vector3[3]);
                    var binding = EditorCurveBinding.FloatCurve("Body", typeof(SkinnedMeshRenderer), "blendShape." + shape);
                    AnimationUtility.SetEditorCurve(clip, binding, pulse);
                }
                skin.sharedMesh = mesh;
                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                settings.loopTime = true;
                AnimationUtility.SetAnimationClipSettings(clip, settings);
                AssetDatabase.CreateAsset(clip, directory + "/" + label + ".anim");
                var fx = AnimatorController.CreateAnimatorControllerAtPathWithClip(directory + "/" + label + ".controller", clip);

                var capture = CaptureBlinkFx(avatar, skin, fx);
                if (sides.Length == 0)
                {
                    Check(capture.status == "unverified" && capture.bindings.Count == 0, label + " was accepted as a pair");
                    return;
                }
                Check(capture.status == "captured" && capture.bindings.Count == shapes.Length,
                    label + " blink capture: " + capture.status + " " + capture.reason);
                for (int i = 0; i < shapes.Length; i++)
                    Check(capture.bindings.Any(b => b.path == "Body" && b.shape == shapes[i] && b.index == i && b.side == sides[i]),
                        "Missing " + sides[i] + " blink binding for " + shapes[i]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(avatar);
                UnityEngine.Object.DestroyImmediate(mesh);
            }
        }
    }

    private static ResoPonBlinkReference CaptureBlinkFx(GameObject avatar, SkinnedMeshRenderer skin, AnimatorController fx,
        ScriptableObject expressionParameters = null, bool customExpressions = true)
    {
        var descriptorType = FindType("VRC.SDK3.Avatars.Components.VRCAvatarDescriptor");
        var descriptor = avatar.GetComponent(descriptorType) ?? avatar.AddComponent(descriptorType);
        var data = new SerializedObject(descriptor);
        data.FindProperty("enableEyeLook").boolValue = false;
        data.FindProperty("VisemeSkinnedMesh").objectReferenceValue = skin;
        data.FindProperty("customExpressions").boolValue = expressionParameters != null && customExpressions;
        data.FindProperty("expressionParameters").objectReferenceValue = expressionParameters;
        data.FindProperty("customizeAnimationLayers").boolValue = true;
        var layers = data.FindProperty("baseAnimationLayers");
        layers.arraySize = 1;
        var layer = layers.GetArrayElementAtIndex(0);
        var type = layer.FindPropertyRelative("type");
        type.enumValueIndex = Array.IndexOf(type.enumNames, "FX");
        layer.FindPropertyRelative("isDefault").boolValue = false;
        layer.FindPropertyRelative("animatorController").objectReferenceValue = fx;
        data.ApplyModifiedPropertiesWithoutUndo();
        return ResoPonBlinkReference.Capture(avatar.transform, new List<Component> { descriptor });
    }

    private static void AddRenderer(Transform parent, string name, Mesh mesh, params Material[] materials)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterials = materials;
    }
    private static Type FindType(string name)
    {
        return AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).First(t => t != null);
    }
    private static void SetCollider(Component bone, Component collider)
    {
        var serialized = new SerializedObject(bone);
        var refs = serialized.FindProperty("colliders");
        refs.arraySize = 1;
        refs.GetArrayElementAtIndex(0).objectReferenceValue = collider;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif
