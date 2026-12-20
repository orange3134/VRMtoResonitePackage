using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Formats.Tar;
using System.IO.Compression;
using VrmToResonitePackage;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;
using VrmToResonitePackage.Vrm;

// CheckWorkerRequest uses this executable to exercise the controller without starting an engine.
if (args is ["--batch-worker", _, _, _, _, "--test-controller-pipe"])
{
    ConversionProcess.WatchController();
    Console.WriteLine("ready");
    Thread.Sleep(TimeSpan.FromSeconds(15));
    return 0;
}
if (args is ["--batch-worker", _, _, _, _]) return 0;

string resonite = Environment.GetEnvironmentVariable("RESONITE_PATH")
    ?? @"C:\Program Files (x86)\Steam\steamapps\common\Resonite";
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
    string path = Path.Combine(resonite, name.Name + ".dll");
    return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
};
try
{
    Run();
    return 0;
}
catch (Exception error)
{
    // Regression reproduction deliberately fails assertions. Report a failing test
    // without handing an unhandled CLR exception to Windows Error Reporting.
    Console.Error.WriteLine("Prefab input smoke checks failed.");
    Console.Error.WriteLine(error);
    return 1;
}

[MethodImpl(MethodImplOptions.NoInlining)]
static void Run()
{
    Check(AutoUpdater.IsNewerStableRelease("1.0.0", "v1.0.1"), "Offer a newer stable release");
    Check(AutoUpdater.IsNewerStableRelease("1.1.0-rc.1", "v1.1.0"), "Offer the final release to RC users");
    Check(!AutoUpdater.IsNewerStableRelease("1.1.0-rc.1", "v1.0.9"), "Do not downgrade an RC");
    foreach (string tag in new[] { "v1.0.0", "v2026.12.11.0151", "v2.0", "v2.00.0", "v2.0.0-beta.1" })
        Check(!AutoUpdater.IsNewerStableRelease("1.0.0", tag), $"Do not offer {tag} to stable users");

    HumanoidSkeletonNameChecks.Run();
    HumanoidSkeletonMappingChecks.Run();
    SkinBoneIndexChecks.Run();
    MaterialBakePlanChecks.Run();
    CheckUnityChanMainTexture();
    VrmToResonitePackage.ResoniteLocator.InstallAssemblyResolver(
        Environment.GetEnvironmentVariable("RESONITE_PATH") ?? @"C:\Program Files (x86)\Steam\steamapps\common\Resonite");
    CheckCapsuleEndpoints();
    EditorMaterialChecks.Run();
    MaterialEquivalenceChecks.Run();
    MaterialBakeResolutionChecks.Run();
    System.Runtime.InteropServices.NativeLibrary.Load(Path.Combine(
        Environment.GetEnvironmentVariable("RESONITE_PATH") ?? @"C:\Program Files (x86)\Steam\steamapps\common\Resonite",
        "runtimes", "win-x64", "native", "assimp.dll"));
    FbxMorphSeamChecks.Run();
    ModelHierarchyChecks.Run();
    UnpackedViewpointChecks.Run();
    BlendShapeNormalChecks.Run();
    OutlineExclusionChecks.Run();
    NativeAssetChecks.Run();
    EditorMeshChecks.Run();
    Console.WriteLine("PASS: FBX morph seams survive vertex welding (7400/7500, compressed arrays, existing colors)");
    var rootResolver = new UnityModelFileIdResolver(null);
    Check(rootResolver.ResolveName(919132149155446097L) == "RootNode" &&
          rootResolver.ResolveName(-8679921383154817045L) == "RootNode",
        "Unity synthetic root IDs cannot resolve to an arbitrary clothing or armature node");
    // Keep fixtures for inspection; never recursively delete a computed directory.
    string root = Path.Combine(Path.GetTempPath(), "ResoPonPrefabSmoke", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(Path.Combine(root, "ProjectSettings"));
    ConversionResultChecks.Run(root);
    ConversionResultChecks.CheckConcurrentStartup(root);
    var signedIds = UnityScene.Parse("--- !u!1102 &-9223372036854775808\nAnimatorState:\n  m_Name: Negative\n--- !u!1102 &42\nAnimatorState:\n  m_Name: Positive\n");
    Check(signedIds.Doc(long.MinValue)?.Root["m_Name"]?.AsString() == "Negative" && signedIds.Doc(42) != null,
        "Signed 64-bit YAML document IDs remain distinct");
    string selectedGuid = new('a', 32);
    string otherGuid = new('b', 32);
    string materialGuid = new('c', 32);
    string selected = Asset("Assets/Selected.prefab", selectedGuid, Avatar("Selected"));
    CheckSceneInput(Path.Combine(root, "avatar.json"));
    string descriptorWithAudio = Asset("Assets/DescriptorWithAudio.prefab", "acd00000000000000000000000000001",
        Avatar("DescriptorWithAudio").Replace("fileID: 11500000", "fileID: 542108242") + """

--- !u!1 &10
GameObject:
  m_Name: Audio_CommonIndicator
--- !u!4 &11
Transform:
  m_GameObject: {fileID: 10}
  m_Father: {fileID: 2}
--- !u!114 &12
MonoBehaviour:
  m_GameObject: {fileID: 10}
  m_Script: {fileID: 1610797297, guid: 67cc4cb7839cd3741b63733d5adf0442, type: 3}
  Gain: 10
  EnableSpatialization: 1
""");
    using (var package = UnityPackage.Open(descriptorWithAudio))
        Check(VrchatAvatarParser.ListAvatars(package).Single().Name == "DescriptorWithAudio",
            "SDK DLL GUID shared by avatar and audio components must identify only the descriptor type");
    PrefabGraphChecks.Run(Asset);
    ConversionPerformanceChecks.Run(Asset);
    HumanoidSkeletonMappingChecks.CheckParser(Asset);
    AvatarInputChecks.Run(Asset);
    ExpressionAnimationRootChecks.Run(Asset);
    Asset("Assets/Other.prefab", otherGuid, Avatar("Other"));
    Asset("Library/PackageCache/com.example.materials@123/Surface.mat", materialGuid,
        "--- !u!21 &2100000\nMaterial:\n  m_Name: Surface\n");
    Asset("Library/PackageCache/com.example.materials@stale/Surface.mat", materialGuid, "STALE");
    string embeddedGuid = "abababababababababababababababab";
    Asset("Packages/com.example.embedded/Embedded.mat", embeddedGuid, "Material:\n");
    using (var package = UnityPackage.Open(selected))
    {
        Check(package.ByGuid(materialGuid) == null && VrchatAvatarParser.ListAvatars(package).Single().Name == "Selected",
            "Missing package lock ignores all stale cache versions and preserves Assets-only prefab input");
        Check(package.ByGuid(embeddedGuid)?.HasContent == true, "Embedded packages remain available without a lock");
    }
    string lockFile = Path.Combine(root, "Packages", "packages-lock.json");
    File.WriteAllText(lockFile, """{"dependencies":{"com.example.materials":{"version":"123","source":"registry"}}}""");
    string controllerGuid = new('e', 32);
    var controller = new System.Text.StringBuilder("--- !u!91 &91\nAnimatorController:\n  m_AnimatorLayers:\n  - m_StateMachine: {fileID: -100}\n--- !u!1107 &-100\nAnimatorStateMachine:\n  m_EntryTransitions:\n");
    for (int i = 1; i <= 15; i++) controller.Append($"  - {{fileID: {-100 - i}}}\n");
    for (int i = 0; i < 15; i++)
    {
        string clipGuid = i.ToString("x32");
        Asset($"Assets/Face{i}.anim", clipGuid, $$"""
--- !u!74 &7400000
AnimationClip:
  m_FloatCurves:
  - curve:
      m_Curve:
      - value: 100
      - value: 100
    attribute: blendShape.face{{i}}
    path: Branch{{i}}/Body
    classID: 137
""");
        int entry = i == 0 ? 15 : i;
        controller.Append($"--- !u!1109 &{-100 - entry}\nAnimatorTransition:\n");
        controller.Append(i == 0 ? "  m_Conditions: []\n" : $"  m_Conditions:\n  - m_ConditionMode: 6\n    m_ConditionEvent: Viseme\n    m_EventTreshold: {i}\n");
        controller.Append($"  m_DstState: {{fileID: {-200 - i}}}\n--- !u!1102 &{-200 - i}\nAnimatorState:\n  m_Motion: {{fileID: 7400000, guid: {clipGuid}}}\n");
    }
    Asset("Assets/Face.controller", controllerGuid, controller.ToString());
    AnimatorFaceConflictChecks.Run(Asset, selected);
    VoiceVisemeChecks.Run();
    BlinkLoopChecks.Run(Asset, selected);
    ExpressionDefaultBlinkChecks.Run(Asset, selected);
    TimedBlinkChecks.Run(Asset, selected);
    PairedBlinkChecks.Run(Asset, selected);
    ConnectedBlinkChecks.Run(Asset, selected);
    ExpressionDefaultChecks.Run(Asset, selected);
    ModularArmatureChecks.Run(Asset);
    ModularAvatarPlanChecks.Run();
    CheckAnimatorBlink(Asset, selected);
    CheckFbxDefaultOccurrences();
    AnimatorReachabilityChecks.Run(Asset, selected);
    string soloViseme = controller.ToString().Replace("--- !u!1109 &-101\nAnimatorTransition:\n",
        "--- !u!1109 &-101\nAnimatorTransition:\n  m_Solo: 1\n");
    Asset("Assets/Face.controller", controllerGuid, soloViseme);
    using (var package = UnityPackage.Open(selected))
    {
        var face = new VrchatAvatar();
        VrchatAnimatorFaceParser.Apply(package, UnityYaml.ParseFlatDocument($"lipSync: 4\nbaseAnimationLayers:\n- type: 5\n  animatorController: {{guid: {controllerGuid}}}\n"), face);
        Check(face.Visemes.Count == 1 && face.Visemes.Single().ResonitePreset == "PP",
            "Solo viseme entry suppresses non-solo phonemes and the silence fallback");
    }
    Asset("Assets/Face.controller", controllerGuid, soloViseme.Replace("m_Solo: 1", "m_Solo: 1\n  m_Mute: 1"));
    using (var package = UnityPackage.Open(selected))
    {
        var face = new VrchatAvatar();
        VrchatAnimatorFaceParser.Apply(package, UnityYaml.ParseFlatDocument($"lipSync: 4\nbaseAnimationLayers:\n- type: 5\n  animatorController: {{guid: {controllerGuid}}}\n"), face);
        Check(face.Visemes.Count == 13 && face.Visemes.All(v => v.ResonitePreset != "PP" && v.ResonitePreset != "sil"),
            "Muted solo does not suppress other visemes or count toward the complete silence fallback");
    }
    Asset("Assets/Face.controller", controllerGuid, controller.ToString());
    using (UnityPackage package = UnityPackage.Open(selected))
    {
        var descriptor = UnityYaml.ParseFlatDocument($"lipSync: 4\nbaseAnimationLayers:\n- type: 5\n  isDefault: 0\n  animatorController: {{fileID: 91, guid: {controllerGuid}}}\n");
        var face = new VrchatAvatar();
        face.Visemes.Add(new VrchatViseme { ResonitePreset = "PP", BlendShapeName = "oldPP", MeshGameObjectName = "Body" });
        VrchatAnimatorFaceParser.Apply(package, descriptor, face);
        Check(face.Visemes.Count == 15 && face.Visemes.All(v => v.MeshGameObjectName == "Body"),
            "Animator visemes resolve all fifteen shapes through negative state and transition IDs");
        foreach (var (preset, slot) in new[] { "sil", "PP", "FF", "TH", "DD", "kk", "CH", "SS", "nn", "RR", "aa", "E", "ih", "oh", "ou" }.Select((p, i) => (p, i)))
            Check(face.Visemes.Single(v => v.ResonitePreset == preset).BlendShapeName == $"face{slot}", "Animator mapping " + preset);
        face.Blink = new VrchatBlink { MeshGameObjectName = "Body", BlendShapeIndex = 0 };
        face.FbxBlendShapeNames["Body"] = new List<string> { "blink" };
        var model = VrchatModelAdapter.ToAvatarModel(face);
        Check(face.Visemes.Select(v => v.MeshGameObjectPath).Distinct().Count() == 15 &&
              model.MeshBindingPaths.Values.ToHashSet().SetEquals(Enumerable.Range(0, 15).Select(i => $"Branch{i}/Body")),
            "Same-named Animator renderers retain full distinct binding paths through adaptation");
        var blinkBind = model.Expressions.Single(e => e.Preset == "blink").Binds.Single();
        Check(blinkBind.Target is MorphTarget.Named("blink"),
            "Blink index does not alias the first synthetic viseme on Body");
        face.HumanBones["leftEye"] = "HumanoidEye";
        face.LeftEyeBoneName = "DescriptorEye.L";
        face.RightEyeBoneName = "DescriptorEye.R";
        var eyes = VrchatModelAdapter.ToAvatarModel(face);
        Check(eyes.GetNodeName(eyes.HumanBones["leftEye"]) == "DescriptorEye.L" &&
              eyes.GetNodeName(eyes.HumanBones["rightEye"]) == "DescriptorEye.R",
            "Descriptor eye references override and supplement humanoid eye mappings");
        var ordinary = new VrchatAvatar();
        VrchatAnimatorFaceParser.Apply(package, UnityYaml.ParseFlatDocument($"lipSync: 3\nbaseAnimationLayers:\n- type: 5\n  animatorController: {{guid: {controllerGuid}}}\n"), ordinary);
        Check(ordinary.Visemes.Count == 0, "Animator inference preserves descriptor-driven lip sync");
    }
    // A supported binding must not hide a conflicting binding that cannot be represented.
    string rootClipPath = Path.Combine(root, "Assets/Face1.anim");
    string rootClip = File.ReadAllText(rootClipPath);
    foreach (string keys in new[]
    {
        "- value: 100\n      - value: 0",
        "- value: 0\n      - value: 100",
        "- value: 100\n        outSlope: 10\n      - value: 100",
    })
    {
        File.WriteAllText(rootClipPath, rootClip.Replace("- value: 100\n      - value: 100", keys));
        using var package = UnityPackage.Open(selected);
        var face = new VrchatAvatar();
        VrchatAnimatorFaceParser.Apply(package, UnityYaml.ParseFlatDocument($"lipSync: 4\nbaseAnimationLayers:\n- type: 5\n  animatorController: {{guid: {controllerGuid}}}\n"), face);
        Check(face.Visemes.Count == 14 && face.Visemes.All(v => v.ResonitePreset != "PP"),
            "Time-varying viseme curves cannot become permanent full-weight drivers: " + keys);
    }
    File.WriteAllText(rootClipPath, rootClip);
    foreach (string rootPath in new[] { "", "\"\"" })
    {
        File.WriteAllText(rootClipPath, rootClip.Replace("path: Branch1/Body", "path: " + rootPath));
        using var package = UnityPackage.Open(selected);
        var face = new VrchatAvatar();
        VrchatAnimatorFaceParser.Apply(package, UnityYaml.ParseFlatDocument($"lipSync: 4\nbaseAnimationLayers:\n- type: 5\n  animatorController: {{guid: {controllerGuid}}}\n"), face);
        var model = VrchatModelAdapter.ToAvatarModel(face);
        Check(face.Visemes.Single(v => v.ResonitePreset == "PP").MeshGameObjectPath == "" &&
              model.MeshBindingPaths[model.Expressions.Single(e => e.Preset == "PP").Binds.Single().MeshIndex] == "",
            "Empty Animator curve path preserves the root viseme through adaptation");
    }
    File.WriteAllText(rootClipPath, rootClip);
    string conflictGuid = "aa001122334455667788990011223344";
    string conflictClip = File.ReadAllText(Path.Combine(root, "Assets/Face1.anim"))
        + "\n  - curve:\n      m_Curve:\n      - value: 100\n    attribute: blendShape.second\n    path: Body\n    classID: 137\n";
    Asset("Assets/Conflict.anim", conflictGuid, conflictClip);
    string conflictingController = controller.ToString().Replace("  m_EntryTransitions:\n",
        "  m_AnyStateTransitions:\n  - {fileID: -501}\n  m_EntryTransitions:\n") + $$"""

--- !u!1109 &-501
AnimatorTransition:
  m_Conditions:
  - m_ConditionMode: 6
    m_ConditionEvent: Viseme
    m_EventTreshold: 1
  m_DstState: {fileID: -502}
--- !u!1102 &-502
AnimatorState:
  m_Motion: {fileID: 7400000, guid: {{conflictGuid}}}
""";
    Asset("Assets/Face.controller", controllerGuid, conflictingController);
    using (UnityPackage package = UnityPackage.Open(selected))
    {
        var face = new VrchatAvatar();
        VrchatAnimatorFaceParser.Apply(package, UnityYaml.ParseFlatDocument($"lipSync: 4\nbaseAnimationLayers:\n- type: 5\n  animatorController: {{guid: {controllerGuid}}}\n"), face);
        Check(face.Visemes.All(v => v.ResonitePreset != "PP"), "Unsupported competing viseme binding does not select a misleading single shape");
        Check(face.Visemes.Count == 14, "Conflicting viseme does not discard unrelated phonemes");
    }
    Asset("Assets/Face.controller", controllerGuid, controller.ToString());
    Asset("Assets/Conflict.anim", conflictGuid, File.ReadAllText(Path.Combine(root, "Assets/Face1.anim"))
        .Replace("Branch1/Body", "Other/Body"));
    Asset("Assets/Face.controller", controllerGuid, conflictingController);
    using (UnityPackage package = UnityPackage.Open(selected))
    {
        var face = new VrchatAvatar();
        VrchatAnimatorFaceParser.Apply(package, UnityYaml.ParseFlatDocument($"lipSync: 4\nbaseAnimationLayers:\n- type: 5\n  animatorController: {{guid: {controllerGuid}}}\n"), face);
        Check(face.Visemes.Count == 14 && face.Visemes.All(v => v.ResonitePreset != "PP"),
            "Same-named shapes on different hierarchy paths cannot collapse into one viseme candidate");
    }
    Asset("Assets/Face.controller", controllerGuid, controller.ToString());
    using (UnityPackage package = UnityPackage.Open(selected))
    {
        Check(package.InputPrefab.Guid == selectedGuid, "Selected prefab GUID");
        Check(package.ByGuid(otherGuid).HasContent, "Other prefab remains available for dependencies");
        Check(package.ByGuid(materialGuid).LogicalPath == "Packages/com.example.materials/Surface.mat", "Package dependency path");
        var choices = VrchatAvatarParser.ListAvatars(package);
        Check(choices.Count == 1 && choices[0].Name == "Selected", "Only selected prefab is an avatar candidate");
    }
    Check(File.ReadAllText(selected) == Avatar("Selected") && File.Exists(selected + ".meta"), "Dispose preserves project files");

    string invalid = Asset("Assets/NoDescriptor.prefab", new string('d', 32), "%YAML 1.1\n");
    using (UnityPackage package = UnityPackage.Open(invalid))
    {
        Check(VrchatAvatarParser.ListAvatars(package).Count == 0, "No fallback to unrelated project avatar");
        ExpectInvalid(() => VrchatAvatarParser.Parse(package));
    }
    string missingMeta = Path.Combine(root, "Assets", "Missing.prefab");
    File.WriteAllText(missingMeta, Avatar("Missing"));
    ExpectInvalid(() => UnityPackage.Open(missingMeta));
    string outside = Path.Combine(root, "..", Guid.NewGuid() + ".prefab");
    File.WriteAllText(outside, Avatar("Outside"));
    ExpectInvalid(() => UnityPackage.Open(outside));

    string archive = Path.Combine(root, "avatar.unitypackage");
    const string indicator = "ff2776afeb0412e4595ffb3207ce4e74";
    const string locker = "a930c82b803f1ab40b03edb55045774a";
    const string example = "0b0f2c8131cf5274c991ca89da14cf4b";
    using (var project = UnityPackage.Open(selected))
        Check(project.ByGuid(indicator) == null, "Project prefabs use only the project's installed dependencies");
    string embeddedMat = Guid.NewGuid().ToString("N"), sharedMat = Guid.NewGuid().ToString("N");
    string missingTexture = Guid.NewGuid().ToString("N");
    using (var gzip = new GZipStream(File.Create(archive), CompressionMode.Compress))
    using (var writer = new TarWriter(gzip))
    {
        Entry(selectedGuid + "/pathname", "Assets/Selected.prefab");
        Entry(selectedGuid + "/asset", Avatar("Selected"));
        Entry(selectedGuid + "/asset.meta", "guid: " + selectedGuid);
        Entry(locker + "/pathname", "Packages/jp.suzuryg.face-emo/FaceEmo_EmoteLocker.prefab");
        Entry(locker + "/asset.meta", "guid: " + locker);
        Entry(example + "/pathname", "Assets/Custom.prefab");
        Entry(example + "/asset", $$"""
            --- !u!1001 &123
            PrefabInstance:
              m_Modification:
                m_Modifications:
                - target: {fileID: 5859188294283514018, guid: {{indicator}}, type: 3}
                  propertyPath: m_Name
                  value: CustomIndicator
              m_SourcePrefab: {fileID: 100100000, guid: {{indicator}}, type: 3}
            """);
        Entry(embeddedMat + "/pathname", "Assets/Embedded.mat");
        Entry(embeddedMat + "/asset", """
            --- !u!21 &2100000
            Material:
              m_SavedProperties:
                m_TexEnvs:
                - _MetallicGlossMap:
                    m_Texture: {fileID: -28}
            --- !u!28 &-28
            Texture2D:
              m_Width: 1
              m_Height: 1
              m_TextureFormat: 4
              _typelessdata: 400000ff
            """);
        Entry(sharedMat + "/pathname", "Assets/Shared.mat");
        Entry(sharedMat + "/asset", $$"""
            --- !u!21 &2100000
            Material:
              m_SavedProperties:
                m_TexEnvs:
                - _MetallicGlossMap:
                    m_Texture: {fileID: -28, guid: {{embeddedMat}}}
                - _SmoothnessTex:
                    m_Texture: {fileID: 28, guid: {{missingTexture}}}
            """);
        Entry(missingTexture + "/pathname", "Assets/MissingTexture.asset");
        Entry(missingTexture + "/asset.meta", "guid: " + missingTexture);
        foreach (var (guid, name) in new[] { (new string('e', 32), "selected"), (new string('f', 32), "Selected") })
        {
            Entry(guid + "/pathname", $"Assets/Variants/{guid}.prefab");
            Entry(guid + "/asset", Avatar(name));
            Entry(guid + "/asset.meta", "guid: " + guid);
        }
        void Entry(string name, string contents)
        {
            using var data = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(contents));
            writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = data });
        }
    }
    string extracted;
    string template;
    using (UnityPackage package = UnityPackage.Open(archive))
    {
        Check(package.InputPrefab == null, "Unitypackage remains unscoped");
        Check(package.ByGuid(example).LogicalPath == "Assets/Custom.prefab" &&
            package.ByGuid(Guid.NewGuid().ToString("N")) == null, "Archive contents win and unknown GUIDs remain unresolved");
        using (var view = UnityPrefabInstances.CreateView(package, example, null))
        {
            Check(view.PrefabGraph.Scene(indicator).GameObjectName(5859188294283514018) == "CustomIndicator",
                "An archive can override objects inside a missing FaceEmo template by fileID");
            Check(view.ReadScene(view.ByGuid(locker)).GameObjectName(4843512441269474242) == "EmoteLocker",
                "A meta-only FaceEmo reference resolves inside a prefab view");
        }
        var sound = package.ByGuid(indicator.ToUpperInvariant());
        template = sound.DiskPath;
        Check(package.ReadScene(sound).GameObjectName(5859188294283514018) == "FaceEmo_IndicatorSound" &&
            !package.AvatarSources.Any(a => a.Guid is indicator or locker),
            "FaceEmo sources retain their original names and are never avatar candidates");
        string MetallicMap(string guid) =>
            LilToonConverter.Parse(package.ReadScene(package.ByGuid(guid)).Doc(2100000)).MetallicMapGuid;
        string embeddedMap = MetallicMap(embeddedMat);
        string sharedMap = MetallicMap(sharedMat);
        Check(embeddedMap == embeddedMat + "@-28" && sharedMap == embeddedMap &&
            package.ByGuid(sharedMap) is { HasContent: true, Extension: ".png" },
            "A .mat's embedded texture resolves to the same PNG locally and from another material with a missing gloss asset");
        var choices = VrchatAvatarParser.ListAvatars(package);
        Check(choices.Count == 3, "Same-named and case-only avatar variants remain selectable");
        Check(VrchatAvatarParser.SelectAvatar(package, "selected").SourceGuid == new string('e', 32)
            && VrchatAvatarParser.SelectAvatar(package, "SELECTED").SourceGuid == selectedGuid,
            "Name selection prefers the requested spelling and retains the case-insensitive fallback");
        foreach (var choice in choices)
        {
            var selection = VrchatAvatarParser.SelectAvatar(package, null, choice.Id);
            Check(package.ByGuid(selection.SourceGuid).LogicalPath == choice.SourcePath,
                "GUI choice selects the displayed source");
        }
        ExpectInvalid(() => VrchatAvatarParser.SelectAvatar(package, "Selected", choices[0].Id with { DescriptorId = 999 }));
        package.SetViewAsset(new UnityAsset { Guid = otherGuid, LogicalPath = "Assets/Other.prefab",
            DiskPath = Path.Combine(root, "Assets", "Other.prefab"), IsReferenceOnly = true });
        Check(package.ByGuid(otherGuid)?.HasContent == true && VrchatAvatarParser.SelectAvatar(package, "Other").SourceGuid == selectedGuid,
            "A captured dependency can supply a prefab but cannot become the selected archive avatar");
        extracted = package.ByGuid(selectedGuid).DiskPath;
    }
    Check(!File.Exists(extracted) && !File.Exists(template) && File.Exists(archive),
        "Extracted and built-in prefab files are cleaned up with the archive");

    // A clothing prefab can include an EditorOnly copy of the avatar's Body. That copy must
    // not exclude the Body renderer in a different FBX, even when the composition loads it last.
    string bodyModel = new('1', 32);
    string clothingModel = new('2', 32);
    string bodyPrefab = new('3', 32);
    string clothingPrefab = new('4', 32);
    Asset("Assets/Body.fbx", bodyModel, "");
    string branchesGuid = "1234567890abcdef1234567890abcdef";
    string branchesFile = Asset("Assets/Branches.fbx", branchesGuid, """
; FBX 7.4.0 project file
FBXHeaderExtension: {
    FBXHeaderVersion: 1003
    FBXVersion: 7400
}
Objects: {
    Model: 1, "Model::Left", "Null" { }
    Model: 2, "Model::Right", "Null" { }
    Model: 3, "Model::Shared", "Null" { }
    Model: 4, "Model::Shared", "Null" { }
    Model: 5, "Model::Body", "Mesh" { }
    Model: 6, "Model::Body", "Mesh" { }
    Model: 8, "Model::RootNode", "Null" { }
    Geometry: 7, "Geometry::Triangle", "Mesh" {
        Vertices: *9 { a: 0,0,0,1,0,0,0,1,0 }
        PolygonVertexIndex: *3 { a: 0,1,-3 }
    }
}
Connections: {
    C: "OO",1,0
    C: "OO",2,0
    C: "OO",3,1
    C: "OO",4,2
    C: "OO",5,3
    C: "OO",6,4
    C: "OO",7,5
    C: "OO",7,6
    C: "OO",8,2
}
""");
    long rightRootId = UnityModelFileIdResolver.Compute("GameObject", "//RootNode/Right/RootNode", 0);
    string rootMetadata = $$"""
ModelImporter:
  fileIDToRecycleName:
    400042: Shared
    400000: //RootNode
    400044: RootNode
  internalIDToNameTable:
  - first: {1: {{rightRootId}}}
    second: RootNode

""";
    File.AppendAllText(branchesFile + ".meta", rootMetadata);
    const string duplicateRootGuid = "65862ddcb9c04d66ada71875ab304eda";
    string duplicateRootFile = Asset("Assets/DuplicateRootNodes.fbx", duplicateRootGuid,
        File.ReadAllText(branchesFile)
            .Replace("Objects: {", "Objects: {\n    Model: 9, \"Model::RootNode\", \"Null\" { }")
            .Replace("Connections: {", "Connections: {\n    C: \"OO\",9,1"));
    File.AppendAllText(duplicateRootFile + ".meta", rootMetadata);
    using (var package = UnityPackage.Open(selected))
    {
        var resolver = new UnityModelFileIdResolver(package.ByGuid(branchesGuid));
        Check(resolver.IsRootFileId(400000) && !resolver.IsRootFileId(400044),
            "A legacy model root marker stays distinct from a child named RootNode");
        Check(resolver.ResolveNodePath(400044) == "RootNode/Right/RootNode" &&
              resolver.ResolveNodePath(400000) == "RootNode",
            "Legacy file IDs resolve the authored RootNode and the synthetic model root separately");
        var duplicateRoots = package.ModelFileIds(duplicateRootGuid);
        Check(duplicateRoots.ResolveNodePath(400044) == null && duplicateRoots.ResolveNodePath(400000) == "RootNode" &&
              duplicateRoots.ResolveNodePath(rightRootId) == "RootNode/Right/RootNode",
            "Two authored RootNode children require a matching path-based ID");
        long leftId = (long)typeof(UnityModelFileIdResolver).GetMethod("Compute",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, new object[] { "GameObject", "//RootNode/Left/Shared", 0 })!;
        var paths = resolver.NodePathsUnder(leftId).ToArray();
        Check(paths.Length == 2 && paths.All(p => p.Contains("/Left/Shared")),
            "File ID subtree lookup isolates one of two same-named branches");
        Check(resolver.RendererPathsUnder(leftId).Single().EndsWith("/Left/Shared/Body"),
            "Renderer subtree lookup retains the full path of a same-named mesh");
        Check(!resolver.IsUniqueNodeName("Body") && !resolver.IsUniqueNodeName("Shared"),
            "Duplicate names cannot become model-wide exclusions");
        long meshId = (long)typeof(UnityModelFileIdResolver).GetMethod("Compute",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, new object[] { "Mesh", "//RootNode/Right/Shared/Body/Mesh", 0 })!;
        string pathCopy = Asset("Assets/PathCopy.prefab", "12340000000000000000000000000003",
            RendererPrefab(branchesGuid, "Untagged").Replace("4300000", meshId.ToString()));
        using var copyPackage = UnityPackage.Open(pathCopy);
        var copyAvatar = ReadFilter(pathCopy);
        typeof(VrchatAvatarParser).GetMethod("ParseRenderers",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object[] { copyPackage, copyPackage.InputPrefab.Guid, copyAvatar });
        Check(copyAvatar.MeshCopies.Single().SourcePath.EndsWith("/Right/Shared/Body"),
            "Copied renderer retains the source path resolved from its mesh file ID");
    }
    string regular = Asset("Assets/Regular.prefab", "abcdefabcdefabcdefabcdefabcdefab",
        Avatar("Regular").Replace("m_Father: {fileID: 0}",
            "m_Father: {fileID: 0}\n  m_Children:\n  - {fileID: 11}\n  - {fileID: 21}") + $$"""

--- !u!1 &10
GameObject:
  m_Name: Body
  m_Component:
  - component: {fileID: 12}
--- !u!4 &11
Transform:
  m_GameObject: {fileID: 10}
  m_Father: {fileID: 2}
--- !u!137 &12
SkinnedMeshRenderer:
  m_GameObject: {fileID: 10}
  m_Mesh: {fileID: 4300000, guid: {{bodyModel}}}
--- !u!1 &20
GameObject:
  m_Name: EditorParent
  m_TagString: EditorOnly
--- !u!4 &21
Transform:
  m_GameObject: {fileID: 20}
  m_Father: {fileID: 2}
  m_Children:
  - {fileID: 31}
--- !u!1 &30
GameObject:
  m_Name: Preview
  m_Component:
  - component: {fileID: 32}
--- !u!4 &31
Transform:
  m_GameObject: {fileID: 30}
  m_Father: {fileID: 21}
--- !u!137 &32
SkinnedMeshRenderer:
  m_GameObject: {fileID: 30}
  m_Mesh: {fileID: 4300000, guid: {{bodyModel}}}
  m_Materials:
  - {fileID: 2100000, guid: {{materialGuid}}}
--- !u!114 &33
MonoBehaviour:
  m_GameObject: {fileID: 30}
  m_Script: {fileID: 1661641543, guid: 2a2c05204084d904aa4945ccff20d8e5}
  rootTransform: {fileID: 31}
""");
    using (var package = UnityPackage.Open(regular))
    {
        var avatar = VrchatAvatarParser.Parse(package);
        Check(avatar.ShouldKeepRenderer(bodyModel, "Body") && !avatar.ShouldKeepRenderer(bodyModel, "Preview"),
            "Regular prefab excludes an EditorOnly descendant while retaining Body");
        Check(avatar.RendererMaterials.All(r => r.RendererGameObjectName != "Preview") && avatar.PhysBones.Count == 0,
            "Regular prefab excludes EditorOnly renderer materials and PhysBones");
    }
    string twin = Asset("Assets/Twin.prefab", "bb003200000000000000000000000001", File.ReadAllText(regular) + """

--- !u!114 &40
MonoBehaviour:
  m_GameObject: {fileID: 10}
  m_Script: {fileID: 11500000, guid: 67cc4cb7839cd3741b63733d5adf0442}
--- !u!114 &41
MonoBehaviour:
  m_GameObject: {fileID: 30}
  m_Script: {fileID: 11500000, guid: 67cc4cb7839cd3741b63733d5adf0442}
""");
    using (var package = UnityPackage.Open(twin))
    {
        foreach (var (name, rootId) in new[] { ("Body", 10L), ("Preview", 30L) })
        {
            var selection = VrchatAvatarParser.SelectAvatar(package, name);
            var choice = VrchatAvatarParser.ListAvatars(package).Single(c => c.Name == name);
            Check(VrchatAvatarParser.SelectAvatar(package, null, choice.Id).PrefabChildId == rootId,
                "Descriptor ID selects the intended child within the same prefab: " + name);
            using var view = selection.CreateView(package);
            Check(selection.PrefabChildId == rootId && view.PrefabGraph.Scene(selection.SourceGuid).GameObjects.Single().FileId == rootId,
                "Unity capture and parser view select the same child: " + name);
        }
    }
    string copySource = Asset("Assets/CopySource.fbx", "88000000000000000000000000000001", "");
    File.AppendAllText(copySource + ".meta", "ModelImporter:\n  internalIDToNameTable:\n  - first:\n      43: -1079801745714767569\n    second: Body_Base\n");
    string copyPrefab = Asset("Assets/Copy.prefab", "99000000000000000000000000000001",
        RendererPrefab("88000000000000000000000000000001", "Untagged").Replace("m_Name: Body", "m_Name: Body_Base_pants")
            .Replace("4300000", "-1079801745714767569") + """

--- !u!4 &31
Transform:
  m_GameObject: {fileID: 1}
  m_Father: {fileID: 33}
  m_LocalPosition: {x: 1, y: 2, z: 3}
  m_LocalRotation: {x: 0, y: 0, z: 1, w: 0}
  m_LocalScale: {x: 2, y: 3, z: 4}
--- !u!1 &32
GameObject:
  m_Name: CopyParent
  m_IsActive: 0
--- !u!4 &33
Transform:
  m_GameObject: {fileID: 32}
  m_Father: {fileID: 0}
  m_LocalPosition: {x: 4, y: 5, z: 6}
""");
    using (UnityPackage package = UnityPackage.Open(copyPrefab))
    {
        var avatar = ReadFilter(copyPrefab);
        typeof(VrchatAvatarParser).GetMethod("ParseRenderers",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object[] { package, package.InputPrefab.Guid, avatar });
        Check(avatar.MeshCopies.Single().SourceName == "Body_Base" && avatar.MeshCopies.Single().Name == "Body_Base_pants",
            "Prefab renderer copy resolves its mesh reference independently of its GameObject name");
        var copy = avatar.MeshCopies.Single();
        Check(!copy.ParentTransforms.Single().Active,
            "Copied mesh retains its inactive prefab-authored parent");
        Check(copy.Transform.LocalPosition.X == 1 && copy.Transform.LocalScale.Z == 4 && copy.Transform.LocalRotation.Z == 1 &&
            copy.ParentTransforms.Single().Name == "CopyParent" && copy.ParentTransforms.Single().LocalPosition.X == 4,
            "Copied renderer retains authored parent, position, rotation and scale");
        avatar.MeshCopies.Clear();
        avatar.PrefabRendererStates[new VrchatGameObjectReference("88000000000000000000000000000001", "Body_Base_pants")] = false;
        typeof(VrchatAvatarParser).GetMethod("ParseRenderers",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object[] { package, package.InputPrefab.Guid, avatar });
        Check(avatar.MeshCopies.Count == 0, "Excluded renderer copies are not recreated");
    }
    string sameNameText = File.ReadAllText(copyPrefab).Replace("Body_Base_pants", "Body_Base");
    string sameNameCopy = Asset("Assets/SameNameCopy.prefab", "12340000000000000000000000000001", sameNameText);
    using (var package = UnityPackage.Open(sameNameCopy))
    {
        var avatar = ReadFilter(sameNameCopy);
        typeof(VrchatAvatarParser).GetMethod("ParseRenderers",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object[] { package, package.InputPrefab.Guid, avatar });
        Check(avatar.MeshCopies.Single().Name == "Body_Base" && avatar.MeshCopies.Single().RendererFileId == 2,
            "An authored renderer with the source mesh name is still collected by component ID");
    }
    string regularCopy = Asset("Assets/RegularCopy.prefab", "12340000000000000000000000000002",
        sameNameText.Replace("m_Name: CopyParent", "m_Name: CopyParent\n  m_Component:\n  - component: {fileID: 34}")
            .Replace("m_GameObject: {fileID: 32}", "m_GameObject: {fileID: 32}\n  m_Children:\n  - {fileID: 31}")
        + "\n--- !u!114 &34\nMonoBehaviour:\n  m_GameObject: {fileID: 32}\n  m_Script: {fileID: 11500000, guid: 67cc4cb7839cd3741b63733d5adf0442}\n");
    using (var package = UnityPackage.Open(regularCopy))
    {
        var avatar = VrchatAvatarParser.Parse(package);
        var copy = avatar.MeshCopies.Single();
        Check(copy.Name == "Body_Base" && copy.Transform.LocalPosition.X == 1 && copy.Transform.LocalScale.Z == 4 &&
              copy.ParentTransforms.Single().Name == "CopyParent" && copy.ReplaceSourceRenderer,
            "Regular descriptor prefab collects authored renderer placement and replaces the imported template");
    }
    ReviewRegressionChecks.Run(Asset, regularCopy, branchesGuid, duplicateRootGuid);
    RendererRemovalChecks.Run(Asset, regularCopy);
    InheritedVariantRemovalChecks.Run(Asset, regularCopy);
    SceneInstanceSelectionChecks.Run(Asset, regularCopy);
    FbxRendererRemovalChecks.Run(Asset, regularCopy, branchesGuid);
    LoggingRegressionChecks.Run();
    CheckCopiedBoneReferences(Asset, branchesGuid, bodyModel);
    CheckDuplicateSourceBones(Asset);
    CheckDuplicateSourceBones(Asset, true);
    CheckDuplicateSourceBones(Asset, false, transformHelpers: true);
    CheckDuplicateSourceBones(Asset, true, transformHelpers: true);
    ShortenedSkinBoneChecks.Run(Asset);
    CheckNestedComponents(Asset, regularCopy);
    CheckDescriptorWrapper(Asset, regularCopy, "88000000000000000000000000000001");
    CheckDescriptorOverrides(Asset, regularCopy, controllerGuid);
    string staticGuid = "14141414141414141414141414141414";
    string staticText = File.ReadAllText(regularCopy)
        .Replace("--- !u!137 &2\nSkinnedMeshRenderer:", "--- !u!23 &2\nMeshRenderer:")
        .Replace("  m_Mesh: {fileID: -1079801745714767569, guid: 88000000000000000000000000000001, type: 3}",
            "  m_Enabled: 0\n  m_Materials:\n  - {fileID: 2100000, guid: " + materialGuid + "}")
        + "\n--- !u!33 &35\nMeshFilter:\n  m_GameObject: {fileID: 1}\n  m_Mesh: {fileID: -1079801745714767569, guid: 88000000000000000000000000000001, type: 3}\n";
    string staticPrefab = Asset("Assets/Static.prefab", staticGuid, staticText);
    using (var package = UnityPackage.Open(staticPrefab))
    {
        var avatar = VrchatAvatarParser.Parse(package);
        var copy = avatar.MeshCopies.Single();
        Check(!copy.IsSkinned && !copy.Enabled && copy.ReplaceSourceRenderer && copy.SourceName == "Body_Base" &&
              copy.Transform.LocalPosition.X == 1 && copy.ParentTransforms.Single().Name == "CopyParent",
            "Regular static renderer uses its own MeshFilter and preserves authored placement and enabled state");
        Check(avatar.RendererMaterials.Single().MaterialGuids.Single() == materialGuid,
            "Regular static renderer retains its material assignment");
    }
    string staticVariant = Asset("Assets/StaticVariant.prefab", "15151515151515151515151515151515", $$"""
--- !u!1001 &99
PrefabInstance:
  m_SourcePrefab: {fileID: 100100000, guid: {{staticGuid}}}
  m_Modification:
    m_Modifications:
    - target: {fileID: 2, guid: {{staticGuid}}}
      propertyPath: m_Enabled
      value: 1
    - target: {fileID: 31, guid: {{staticGuid}}}
      propertyPath: m_LocalPosition.x
      value: 9
""");
    using (var package = UnityPackage.Open(staticVariant))
    {
        var avatar = ReadFilter(staticVariant);
        typeof(VrchatAvatarParser).GetMethod("ParseRenderers",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object[] { package, package.InputPrefab.Guid, avatar });
        Check(!avatar.MeshCopies.Single().IsSkinned && avatar.MeshCopies.Single().Enabled &&
              avatar.MeshCopies.Single().Transform.LocalPosition.X == 9,
            "Variant static renderer applies enabled and transform overrides");
    }
    string extraGuid = "12340000000000000000000000000004";
    string extraFbx = Asset("Assets/Extra.fbx", extraGuid, "");
    File.AppendAllText(extraFbx + ".meta", "ModelImporter:\n  internalIDToNameTable:\n  - first:\n      43: 4300000\n    second: Body\n");
    string multiCopy = Asset("Assets/MultiCopy.prefab", "12340000000000000000000000000005",
        File.ReadAllText(regularCopy).Replace("  - {fileID: 31}", "  - {fileID: 31}\n  - {fileID: 103}") +
        "\n" + RendererPrefab(extraGuid, "Untagged").Replace("&1", "&101").Replace("&2", "&102")
            .Replace("fileID: 1}", "fileID: 101}").Replace("fileID: 2}", "fileID: 102}") +
        "\n--- !u!4 &103\nTransform:\n  m_GameObject: {fileID: 101}\n  m_Father: {fileID: 33}\n");
    using (var package = UnityPackage.Open(multiCopy))
    {
        var avatar = VrchatAvatarParser.Parse(package);
        Check(avatar.MeshCopies.Count == 2 && avatar.AdditionalFbxs.Single().Guid == extraGuid &&
              Path.GetFullPath(avatar.AdditionalFbxs.Single().Path) == Path.GetFullPath(extraFbx),
            "Regular prefab schedules the secondary mesh source FBX for import");
    }
    string staticMulti = Asset("Assets/StaticMulti.prefab", "16161616161616161616161616161616",
        File.ReadAllText(multiCopy).Replace("--- !u!137 &102\nSkinnedMeshRenderer:", "--- !u!23 &102\nMeshRenderer:")
        .Replace("  m_Mesh: {fileID: 4300000, guid: " + extraGuid + ", type: 3}", "")
        + "\n--- !u!33 &104\nMeshFilter:\n  m_GameObject: {fileID: 101}\n  m_Mesh: {fileID: 4300000, guid: " + extraGuid + "}\n");
    using (var package = UnityPackage.Open(staticMulti))
    {
        var avatar = VrchatAvatarParser.Parse(package);
        Check(avatar.AdditionalFbxs.Single().Guid == extraGuid && avatar.MeshCopies.Any(c => !c.IsSkinned && c.FbxGuid == extraGuid),
            "Static accessories schedule their secondary FBX without replacing the primary skinned model");
    }
    File.WriteAllText(staticMulti, File.ReadAllText(staticMulti).Replace("m_Name: Body\n  m_TagString: Untagged",
        "m_Name: Body\n  m_TagString: EditorOnly"));
    using (var package = UnityPackage.Open(staticMulti))
    {
        var avatar = VrchatAvatarParser.Parse(package);
        Check(avatar.AdditionalFbxs.Count == 0 && avatar.MeshCopies.All(c => c.IsSkinned) &&
              avatar.RendererMaterials.All(r => r.RendererGameObjectName != "Body"),
            "EditorOnly static renderer is excluded from source imports, mesh copies and material assignments");
    }
    File.WriteAllText(multiCopy, File.ReadAllText(multiCopy).Replace("m_Name: Body\n  m_TagString: Untagged",
        "m_Name: Body\n  m_TagString: EditorOnly"));
    using (var package = UnityPackage.Open(multiCopy))
    {
        var avatar = VrchatAvatarParser.Parse(package);
        Check(avatar.AdditionalFbxs.Count == 0 && avatar.MeshCopies.Count == 1,
            "EditorOnly renderer does not schedule an unused secondary FBX");
    }
    string movedCopy = Asset("Assets/MovedCopy.prefab", "99112233445566778899001122334455", """
--- !u!1001 &99
PrefabInstance:
  m_SourcePrefab: {fileID: 100100000, guid: 99000000000000000000000000000001}
  m_Modification:
    m_Modifications:
    - target: {fileID: 31, guid: 99000000000000000000000000000001}
      propertyPath: m_LocalPosition.x
      value: 7
    - target: {fileID: 31, guid: 99000000000000000000000000000001}
      propertyPath: m_LocalPosition.x
      value: 9
    - target: {fileID: 31, guid: 99000000000000000000000000000001}
      propertyPath: m_LocalScale.z
      value: 2
    - target: {fileID: 31, guid: 99000000000000000000000000000001}
      propertyPath: m_LocalRotation.w
      value: 0.5
    - target: {fileID: 33, guid: 99000000000000000000000000000001}
      propertyPath: m_LocalPosition.y
      value: 8
    - target: {fileID: 1, guid: 99000000000000000000000000000001}
      propertyPath: m_Name
      value: RenamedBody
    - target: {fileID: 32, guid: 99000000000000000000000000000001}
      propertyPath: m_Name
      value: RenamedFace
    - target: {fileID: 2, guid: 99000000000000000000000000000001}
      propertyPath: m_BlendShapeWeights.Array.data[0]
      value: 100
""");
    using (var package = UnityPackage.Open(movedCopy))
    {
        var avatar = ReadFilter(movedCopy);
        typeof(VrchatAvatarParser).GetMethod("ParseRenderers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, new object[] { package, package.InputPrefab.Guid, avatar });
        Check(avatar.MeshCopies.Single().Transform.LocalPosition.X == 9, "Variant overrides copied renderer position");
        var copy = avatar.MeshCopies.Single();
        Check(copy.Transform.LocalPosition.Y == 2 && copy.Transform.LocalScale.Z == 2 &&
              copy.Transform.LocalRotation.W == 0.5f && copy.ParentTransforms.Single().LocalPosition.Y == 8,
            "Variant overrides rotation, scale and authored parents without changing unrelated axes");
        Check(copy.Name == "RenamedBody" && copy.Transform.Name == "RenamedBody" &&
              copy.ParentTransforms.Single().Name == "RenamedFace" &&
              avatar.RendererMaterials.Single().RendererGameObjectName == "RenamedBody" &&
              avatar.RendererMaterials.Single().InitialBlendShapes.Contains((0, 100)),
            "Variant name overrides preserve the Animator path RenamedFace/RenamedBody and renderer records");
    }
    string originalCopy = File.ReadAllText(copyPrefab);
    foreach (bool initial in new[] { false, true })
    {
        int initialValue = initial ? 1 : 0;
        int overrideValue = initial ? 0 : 1;
        File.WriteAllText(copyPrefab, originalCopy
            .Replace("m_Name: Body_Base_pants", $"m_Name: Body_Base_pants\n  m_IsActive: {initialValue}")
            .Replace("m_Name: CopyParent\n  m_IsActive: 0", $"m_Name: CopyParent\n  m_IsActive: {initialValue}")
            .Replace("SkinnedMeshRenderer:", $"SkinnedMeshRenderer:\n  m_Enabled: {initialValue}")
            + "\n--- !u!114 &45\nMonoBehaviour:\n  m_GameObject: {fileID: 1}\n  m_Enabled: 1\n");
        string stateCopy = Asset("Assets/StateCopy.prefab", "99112233445566778899001122334466", $$"""
--- !u!1001 &99
PrefabInstance:
  m_SourcePrefab: {fileID: 100100000, guid: 99000000000000000000000000000001}
  m_Modification:
    m_Modifications:
    - target: {fileID: 1, guid: 99000000000000000000000000000001}
      propertyPath: m_IsActive
      value: {{overrideValue}}
    - target: {fileID: 2, guid: 99000000000000000000000000000001}
      propertyPath: m_Enabled
      value: {{overrideValue}}
    - target: {fileID: 45, guid: 99000000000000000000000000000001}
      propertyPath: m_Enabled
      value: {{initialValue}}
    - target: {fileID: 32, guid: 99000000000000000000000000000001}
      propertyPath: m_IsActive
      value: {{overrideValue}}
""");
        using var package = UnityPackage.Open(stateCopy);
        var avatar = ReadFilter(stateCopy);
        typeof(VrchatAvatarParser).GetMethod("ParseRenderers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object[] { package, package.InputPrefab.Guid, avatar });
        var copy = avatar.MeshCopies.Single();
        Check(copy.Active == !initial, $"Variant overrides copied GameObject active state {initial} -> {!initial}");
        Check(copy.Enabled == !initial, $"Variant overrides copied renderer enabled state {initial} -> {!initial}");
        Check(copy.ParentTransforms.Single().Active == !initial,
            $"Variant overrides authored parent active state {initial} -> {!initial}");
        Check(copy.Transform.LocalPosition.X == 1 && copy.ParentTransforms.Single().Name == "CopyParent",
            "State overrides preserve copied mesh placement");
    }
    File.WriteAllText(copyPrefab, originalCopy);
    Asset("Assets/Clothing.fbx", clothingModel, "");
    Asset("Assets/Body.prefab", bodyPrefab, RendererPrefab(bodyModel, "Untagged"));
    Asset("Assets/Clothing.prefab", clothingPrefab, RendererPrefab(clothingModel, "EditorOnly"));
    string composed = Asset("Assets/Composed.prefab", new string('5', 32), $$"""
        %YAML 1.1
        --- !u!1001 &10
        PrefabInstance:
          m_SourcePrefab: {fileID: 100100000, guid: {{bodyPrefab}}, type: 3}
        --- !u!1001 &20
        PrefabInstance:
          m_SourcePrefab: {fileID: 100100000, guid: {{clothingPrefab}}, type: 3}
        """);
    using (UnityPackage package = UnityPackage.Open(composed))
    {
        var avatar = new VrchatAvatar();
        typeof(VrchatAvatarParser).GetMethod("CollectPrefabVisibility",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static,
            new[] { typeof(UnityPackage), typeof(string), typeof(VrchatAvatar) })!
            .Invoke(null, new object[] { package, package.InputPrefab.Guid, avatar });
        Check(avatar.ShouldKeepRenderer(bodyModel, "Body"), "Body survives another model's EditorOnly Body");
        Check(!avatar.ShouldKeepRenderer(clothingModel, "Body"), "EditorOnly clothing Body stays excluded");
        Check(!avatar.ShouldKeepRenderer(bodyModel, "Absent"), "Unreferenced meshes stay excluded");
        avatar.PrefabRendererStates.Clear();
        avatar.PrefabGameObjectNames.Clear();
        avatar.PrefabRendererStates[new VrchatGameObjectReference(bodyModel, "Body")] = false;
        Check(!avatar.ShouldKeepRenderer(bodyModel, "Body"), "An all-excluded filter still removes meshes");
        avatar.PrefabRendererStates.Clear();
        avatar.PrefabGameObjectNames.Add("Body");
        Check(avatar.ShouldKeepRenderer(bodyModel, "Body") && !avatar.ShouldKeepRenderer(bodyModel, "Absent"),
            "Regular prefab name filtering remains supported");
    }

    string parentGuid = new('6', 32);
    string nestedGuid = new('7', 32);
    Asset("Assets/Nested.prefab", nestedGuid, RendererPrefab(clothingModel, "Untagged"));
    string parentPath = Asset("Assets/EditorParent.prefab", parentGuid, $$"""
        %YAML 1.1
        --- !u!1 &1
        GameObject:
          m_Name: ClothingRoot
          m_TagString: EditorOnly
        --- !u!4 &10
        Transform:
          m_GameObject: {fileID: 1}
          m_Father: {fileID: 0}
        --- !u!1 &2
        GameObject:
          m_Name: Body
          m_TagString: Untagged
          m_Component:
          - component: {fileID: 3}
        --- !u!4 &20
        Transform:
          m_GameObject: {fileID: 2}
          m_Father: {fileID: 10}
        --- !u!137 &3
        SkinnedMeshRenderer:
          m_GameObject: {fileID: 2}
          m_Mesh: {fileID: 4300000, guid: {{bodyModel}}, type: 3}
        --- !u!1001 &100
        PrefabInstance:
          m_SourcePrefab: {fileID: 100100000, guid: {{nestedGuid}}, type: 3}
          m_Modification:
            m_TransformParent: {fileID: 20}
        --- !u!1 &50
        GameObject:
          m_Name: ClothingRoot
          m_TagString: Untagged
        --- !u!4 &51
        Transform:
          m_GameObject: {fileID: 50}
          m_Father: {fileID: 0}
        """);
    VrchatAvatar excluded = ReadFilter(parentPath);
    Check(!excluded.ShouldKeepRenderer(bodyModel, "Body"), "EditorOnly parent excludes an Untagged child");
    Check(!excluded.ShouldKeepRenderer(clothingModel, "Body"), "EditorOnly parent excludes nested prefab meshes");
    Check(excluded.EditorOnlyFbxGuids.SetEquals(new[] { bodyModel, clothingModel }),
        "Entire EditorOnly models are omitted before importing their armatures");
    Check(excluded.EditorOnlyPrefabObjects[parentGuid].IsSupersetOf(new long[] { 1, 2 }),
        "EditorOnly subtree includes parent and child objects, not only renderers");
    Check(!excluded.EditorOnlyPrefabObjects[parentGuid].Contains(50),
        "Same-named Untagged helper neither clears EditorOnly nor becomes excluded");

    string restoredPath = Asset("Assets/Restored.prefab", new string('8', 32), $$"""
        %YAML 1.1
        --- !u!1001 &100
        PrefabInstance:
          m_SourcePrefab: {fileID: 100100000, guid: {{parentGuid}}, type: 3}
          m_Modification:
            m_Modifications:
            - target: {fileID: 1, guid: {{parentGuid}}, type: 3}
              propertyPath: m_TagString
              value: Untagged
        """);
    VrchatAvatar restored = ReadFilter(restoredPath);
    Check(restored.ShouldKeepRenderer(bodyModel, "Body") && restored.ShouldKeepRenderer(clothingModel, "Body"),
        "Variant Untagged override restores the formerly EditorOnly subtree");
    Check(restored.EditorOnlyFbxGuids.Count == 0 && restored.EditorOnlyPrefabObjects.Count == 0,
        "Restored objects and armatures are eligible for import again");

    string childTaggedPath = Asset("Assets/ChildTagged.prefab", new string('9', 32), $$"""
        %YAML 1.1
        --- !u!1001 &100
        PrefabInstance:
          m_SourcePrefab: {fileID: 100100000, guid: {{parentGuid}}, type: 3}
          m_Modification:
            m_Modifications:
            - target: {fileID: 2, guid: {{parentGuid}}, type: 3}
              propertyPath: m_TagString
              value: Untagged
        """);
    Check(!ReadFilter(childTaggedPath).ShouldKeepRenderer(bodyModel, "Body"),
        "Child tag override cannot escape an EditorOnly ancestor");

    Asset("Library/PackageCache/com.example.materials@old/Surface.mat", materialGuid, "OLD");
    File.WriteAllText(lockFile, """{"dependencies":{"com.example.materials":{"version":"123","source":"registry"}}}""");
    using (var package = UnityPackage.Open(selected))
        Check(package.ByGuid(materialGuid).DiskPath.Contains("@123"), "Lock file selects active version over stale cache");
    File.WriteAllText(lockFile, """{"dependencies":{"com.example.materials":{"version":"missing","source":"registry"}}}""");
    ExpectInvalid(() => UnityPackage.Open(selected));
    File.WriteAllText(lockFile, """{"dependencies":{}}""");
    using (var package = UnityPackage.Open(selected))
        Check(package.ByGuid(materialGuid) == null, "Unused cached packages are ignored");
    Asset("Assets/Duplicate.mat", materialGuid, "Material:\n");
    Asset("Assets/Duplicate2.mat", materialGuid, "Material:\n");
    ExpectInvalid(() => UnityPackage.Open(selected));
    Console.WriteLine("Prefab input smoke checks passed. Fixtures: " + root);

    string Asset(string relative, string guid, string contents)
    {
        string path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
        File.WriteAllText(path + ".meta", "fileFormatVersion: 2\nguid: " + guid + "\n");
        return path;
    }
}

static void CheckDescriptorOverrides(Func<string, string, string, string> asset, string regularCopy, string baseController)
{
    const string baseGuid = "23232323232323232323232323232323";
    const string variantGuid = "24242424242424242424242424242424";
    const string blinkController = "25252525252525252525252525252525";
    const string blinkClip = "26262626262626262626262626262626";
    asset("Assets/DescriptorBase.prefab", baseGuid, File.ReadAllText(regularCopy) +
        $"\n  lipSync: 4\n  baseAnimationLayers:\n  - type: 5\n    isDefault: 0\n    animatorController: {{fileID: 91, guid: {baseController}}}\n");
    asset("Assets/OverrideBlink.anim", blinkClip, """
--- !u!74 &7400000
AnimationClip:
  m_AnimationClipSettings:
    m_LoopTime: 1
  m_FloatCurves:
  - curve:
      m_Curve:
      - value: 0
      - value: 100
    attribute: blendShape.blink
    path: Face/Body
    classID: 137
""");
    asset("Assets/OverrideBlink.controller", blinkController, $$"""
--- !u!91 &91
AnimatorController:
  m_AnimatorLayers:
  - m_StateMachine: {fileID: 10}
--- !u!1107 &10
AnimatorStateMachine:
  m_DefaultState: {fileID: 11}
--- !u!1102 &11
AnimatorState:
  m_Motion: {fileID: 7400000, guid: {{blinkClip}}}
""");
    string variant = $$"""
--- !u!1001 &100
PrefabInstance:
  m_SourcePrefab: {fileID: 100100000, guid: {{baseGuid}}}
  m_Modification:
    m_Modifications:
    - target: {fileID: 34, guid: {{baseGuid}}}
      propertyPath: baseAnimationLayers.Array.data[0].animatorController
      objectReference: {fileID: 91, guid: {{blinkController}}}
    - target: {fileID: 34, guid: unrelated}
      propertyPath: baseAnimationLayers.Array.data[0].animatorController
      objectReference: {fileID: 0}
""";
    VrchatAvatar Read(string text)
    {
        string path = asset("Assets/DescriptorVariant.prefab", variantGuid, text);
        using var package = UnityPackage.Open(path);
        var result = VrchatAvatarParser.Parse(package);
        Check(package.ReadScene(package.ByGuid(baseGuid)).Doc(34).Root["baseAnimationLayers"].Seq[0]["animatorController"].Guid == baseController,
            "Effective descriptor does not mutate the cached base prefab");
        return result;
    }
    var parsed = Read(variant);
    Check(parsed.Visemes.Count == 0 && parsed.Blink?.BlendShapeName == "blink",
        "Inherited descriptor uses the selected Variant FX controller and ignores unrelated component targets");
    foreach (string change in new[] { "isDefault\n      value: 1", "type\n      value: 3" })
        Check(Read(variant + $"\n    - target: {{fileID: 34, guid: {baseGuid}}}\n      propertyPath: baseAnimationLayers.Array.data[0]." + change + "\n").Blink == null,
            "Descriptor layer override disables FX inference: " + change.Split('\n')[0]);
    Check(Read(variant.Replace($"fileID: 91, guid: {blinkController}", "fileID: 0")).Blink == null,
        "Explicit null FX override does not resurrect the base controller");
    Check(Read(variant + $"\n    - target: {{fileID: 34, guid: {baseGuid}}}\n      propertyPath: baseAnimationLayers.Array.size\n      value: 0\n").Blink == null,
        "Shrinking the descriptor layer array removes inherited FX bindings");
    Read(variant);
    string derived = asset("Assets/DescriptorDerived.prefab", "27272727272727272727272727272727", $$"""
--- !u!1001 &200
PrefabInstance:
  m_SourcePrefab: {fileID: 100100000, guid: {{variantGuid}}}
  m_Modification:
    m_Modifications:
    - target: {fileID: {{34 ^ 100}}, guid: {{variantGuid}}}
      propertyPath: baseAnimationLayers.Array.data[0].animatorController
      objectReference: {fileID: 91, guid: {{baseController}}}
""");
    using (var package = UnityPackage.Open(derived))
        Check(VrchatAvatarParser.Parse(package).Visemes.Count == 15,
            "Outer Variant override wins through an omitted stripped descriptor alias");
    asset("Assets/DescriptorVariant.prefab", variantGuid, variant + $$"""

--- !u!114 &99 stripped
MonoBehaviour:
  m_CorrespondingSourceObject: {fileID: 34, guid: {{baseGuid}}}
  m_PrefabInstance: {fileID: 100}
""");
    File.WriteAllText(derived, File.ReadAllText(derived).Replace($"fileID: {34 ^ 100}, guid: {variantGuid}", $"fileID: 99, guid: {variantGuid}"));
    using (var package = UnityPackage.Open(derived))
        Check(VrchatAvatarParser.Parse(package).Visemes.Count == 15,
            "Outer Variant override follows an explicitly serialized stripped descriptor alias");
    File.AppendAllText(derived, $"\n    - target: {{fileID: 34, guid: {baseGuid}}}\n      propertyPath: lipSync\n      value: 0\n");
    using (var package = UnityPackage.Open(derived))
        Check(VrchatAvatarParser.Parse(package).Visemes.Count == 0,
            "Effective lipSync override controls Animator viseme inference");

    string Change(string path, string value, bool reference = false) =>
        $"\n    - target: {{fileID: 34, guid: {baseGuid}}}\n      propertyPath: {path}\n      {(reference ? "objectReference" : "value")}: {value}\n";
    string settings = variant.Replace($"fileID: 91, guid: {blinkController}", "fileID: 0")
        + Change("ViewPosition.x", "0.25") + Change("ViewPosition.y", "1.6") + Change("ViewPosition.z", "-0.1")
        + Change("lipSync", "3") + Change("VisemeBlendShapes.Array.size", "2")
        + Change("VisemeBlendShapes.Array.data[0]", "silence") + Change("VisemeBlendShapes.Array.data[1]", "mouth")
        + Change("VisemeSkinnedMesh", "{fileID: 901}", true)
        + Change("enableEyeLook", "1") + Change("customEyeLookSettings.leftEye", "{fileID: 903}", true)
        + Change("customEyeLookSettings.rightEye", $"{{fileID: 33, guid: {baseGuid}}}", true)
        + Change("customEyeLookSettings.eyelidType", "2")
        + Change("customEyeLookSettings.eyelidsSkinnedMesh", "{fileID: 901}", true)
        + Change("customEyeLookSettings.eyelidsBlendshapes", "000000000100000002000000")
        + Change("customEyeLookSettings.eyelidsBlendshapes.Array.data[0]", "4");
    const string localObjects = """

--- !u!1 &900
GameObject:
  m_Name: VariantFace
--- !u!137 &901
SkinnedMeshRenderer:
  m_GameObject: {fileID: 900}
--- !u!1 &902
GameObject:
  m_Name: VariantEye
--- !u!4 &903
Transform:
  m_GameObject: {fileID: 902}
""";
    var face = Read(settings + localObjects);
    string parameterOnly = settings + Change("lipSync", "4") + Change("VisemeBlendShapes.Array.size", "3")
        + Change("VisemeBlendShapes.Array.data[2]", "-none-");
    var declared = Read(parameterOnly + localObjects).Visemes;
    Check(declared.Count == 2 && declared.All(v => v.MeshGameObjectName == "VariantFace") &&
          declared.Any(v => v.ResonitePreset == "sil" && v.BlendShapeName == "silence") &&
          declared.Any(v => v.ResonitePreset == "PP" && v.BlendShapeName == "mouth"),
        "Parameter-only lip sync preserves assigned channels even without a driven pose");
    Check(Read(parameterOnly + Change("VisemeSkinnedMesh", "{fileID: 0}", true) + localObjects).Visemes.Count == 0,
        "Parameter-only lip sync requires the assigned renderer for descriptor connections");
    Check(face.ViewPosition?.X == 0.25f && face.ViewPosition?.Y == 1.6f && face.ViewPosition?.Z == -0.1f &&
          face.Visemes.Count == 2 && face.Visemes.Single(v => v.ResonitePreset == "PP").BlendShapeName == "mouth" &&
          face.Visemes.All(v => v.MeshGameObjectName == "VariantFace"),
        "Descriptor overrides preserve viewpoint, viseme array and Variant-local mesh references");
    Check(face.LeftEyeBoneName == "VariantEye" && face.RightEyeBoneName == "CopyParent" &&
          face.Blink?.MeshGameObjectName == "VariantFace" && face.Blink.BlendShapeIndex == 4,
        "Descriptor overrides preserve eye settings, external references and packed eyelid array edits");
    Check(face.LeftEyeBoneTarget is { PrefabGuid: variantGuid, TransformFileId: 903 } &&
          face.RightEyeBoneTarget is { PrefabGuid: baseGuid, TransformFileId: 33 },
        "Descriptor eye overrides preserve local and external transform identities");
    var cleared = Read(settings + Change("VisemeBlendShapes.Array.size", "1")
        + Change("VisemeSkinnedMesh", "{fileID: 0}", true)
        + Change("customEyeLookSettings.eyelidsBlendshapes.Array.size", "0") + localObjects);
    Check(cleared.Visemes.Count == 0 && cleared.Blink == null &&
          VrchatModelAdapter.ToAvatarModel(cleared).Expressions.Count == 0,
        "Descriptor arrays can shrink and object references can be explicitly cleared");
    var noBlink = Read(settings
        + Change("customEyeLookSettings.eyelidsBlendshapes", "ffffffff1300000014000000")
        + Change("customEyeLookSettings.eyelidsBlendshapes.Array.data[0]", "-1") + localObjects);
    Check(noBlink.Blink == null && VrchatModelAdapter.ToAvatarModel(noBlink).Expressions.All(e => e.Preset != "blink"),
        "Descriptor Blink=-1 never substitutes LookingUp/LookingDown indices (Plum layout)");
    Check(Read(settings + Change("enableEyeLook", "0") + localObjects).LeftEyeBoneName == null,
        "Variant can disable inherited eye settings");
    var stripped = Read(settings + Change("VisemeSkinnedMesh", "{fileID: 904}", true) + localObjects + $$"""

--- !u!137 &904 stripped
SkinnedMeshRenderer:
  m_CorrespondingSourceObject: {fileID: 2, guid: {{baseGuid}}}
  m_PrefabInstance: {fileID: 100}
""");
    Check(stripped.Visemes.All(viseme => viseme.MeshGameObjectName == "Body_Base"),
        "Descriptor object overrides follow Variant-local stripped renderer references");
    Read(settings + localObjects);
    File.WriteAllText(derived, $$"""
--- !u!1001 &200
PrefabInstance:
  m_SourcePrefab: {fileID: 100100000, guid: {{variantGuid}}}
  m_Modification:
    m_Modifications:
    - target: {fileID: {{34 ^ 100}}, guid: {{variantGuid}}}
      propertyPath: ViewPosition.y
      value: 2
""");
    using (var package = UnityPackage.Open(derived))
    {
        var outer = VrchatAvatarParser.Parse(package);
        Check(outer.ViewPosition?.Y == 2 && outer.LeftEyeBoneName == "VariantEye" && outer.Visemes[0].MeshGameObjectName == "VariantFace",
            "Outer variants retain reference ownership while overriding inherited descriptor scalars");
        Check(package.ReadScene(package.ByGuid(baseGuid)).Doc(34).Root["ViewPosition"] == null,
            "New descriptor field overrides never mutate the base asset");
    }
}

static void CheckNestedComponents(Func<string, string, string, string> asset, string regularCopy)
{
    const string leafGuid = "17171717171717171717171717171717";
    const string wrapperGuid = "18181818181818181818181818181818";
    const string excludedGuid = "19191919191919191919191919191919";
    const string outsideGuid = "20202020202020202020202020202020";
    string leaf = """
--- !u!1 &1
GameObject:
  m_Name: HairRoot
--- !u!4 &2
Transform:
  m_GameObject: {fileID: 1}
  m_Father: {fileID: 0}
  m_Children:
  - {fileID: 9}
  - {fileID: 11}
  m_LocalPosition: {x: 0, y: 2, z: 0}
--- !u!114 &3
MonoBehaviour:
  m_GameObject: {fileID: 1}
  m_Script: {fileID: 1661641543, guid: 2a2c05204084d904aa4945ccff20d8e5}
  rootTransform: {fileID: 2}
  pull: 0.7
  m_Enabled: 0
  endpointPosition: {x: 0, y: 0.1, z: 0}
  radiusCurve:
    m_Curve:
    - {time: 0, value: 0, inSlope: 0, outSlope: 2, weightedMode: 2, outWeight: 0.2}
    - {time: 1, value: 1, inSlope: 1, outSlope: 0, weightedMode: 1, inWeight: 0.6}
  colliders:
  - {fileID: 8}
--- !u!1 &7
GameObject:
  m_Name: Collider
--- !u!4 &9
Transform:
  m_GameObject: {fileID: 7}
  m_Father: {fileID: 2}
  m_LocalPosition: {x: 1, y: 0, z: 0}
  m_LocalScale: {x: 1, y: 1, z: 1}
--- !u!114 &8
MonoBehaviour:
  m_GameObject: {fileID: 7}
  rootTransform: {fileID: 11}
  position: {x: 0, y: 0.25, z: 0}
  radius: 0.1
--- !u!1 &10
GameObject:
  m_Name: OverrideBone
--- !u!4 &11
Transform:
  m_GameObject: {fileID: 10}
  m_Father: {fileID: 2}
--- !u!114 &12
MonoBehaviour:
  m_GameObject: {fileID: 1}
  m_Script: {fileID: 11500000, guid: 42581d8044b64899834d3d515ab3a144}
  subPath: Head
""";
    asset("Assets/PhysicsLeaf.prefab", leafGuid, leaf);
    asset("Assets/PhysicsExcluded.prefab", excludedGuid, leaf.Replace("HairRoot", "ExcludedRoot"));
    asset("Assets/PhysicsOutside.prefab", outsideGuid, leaf.Replace("HairRoot", "OutsideRoot"));
    string Instance(long id, string guid, long parent) => $"\n--- !u!1001 &{id}\nPrefabInstance:\n  m_SourcePrefab: {{fileID: 100100000, guid: {guid}}}\n  m_Modification:\n    m_TransformParent: {{fileID: {parent}}}\n";
    asset("Assets/PhysicsWrapper.prefab", wrapperGuid, Instance(20, leafGuid, 0));
    // Collider 8 is also referenced by the outer PhysBone through instances 20 and 100.
    string rootText = File.ReadAllText(regularCopy).Replace("  - {fileID: 31}", "  - {fileID: 31}\n  - {fileID: 401}") + """

--- !u!114 &300
MonoBehaviour:
  m_GameObject: {fileID: 32}
  m_Script: {fileID: 1661641543, guid: 2a2c05204084d904aa4945ccff20d8e5}
  rootTransform: {fileID: 33}
  endpointPosition: {x: 0, y: 0.1, z: 0}
  limitType: 1
  maxAngleX: 6
  gravity: -0.25
  colliders:
  - {fileID: 120}
--- !u!1 &400
GameObject:
  m_Name: EditorOnlyParent
  m_TagString: EditorOnly
--- !u!4 &401
Transform:
  m_GameObject: {fileID: 400}
  m_Father: {fileID: 33}
""" + Instance(100, wrapperGuid, 33) + Instance(500, excludedGuid, 401) + Instance(600, outsideGuid, 0);
    string input = asset("Assets/NestedPhysics.prefab", "21212121212121212121212121212121", rootText);
    VrchatAvatar Read()
    {
        using var package = UnityPackage.Open(input);
        return VrchatAvatarParser.Parse(package);
    }
    var parsed = Read();
    Check(parsed.PhysBones.Single(p => p.RootBoneName == "CopyParent").AngleSegment is { } segment &&
          segment.EndpointPosition == new System.Numerics.Vector3(0, .1f, 0) &&
          segment.LimitDegrees == 6f && segment.Gravity == -.25f &&
          parsed.PhysBones.Single(p => p.RootBoneName == "HairRoot").AngleSegment == null,
        "Only an authored Angle limit with an explicit endpoint defines a bounded segment");
    foreach (string variant in new[] {
        rootText.Replace("limitType: 1", "limitType: 2"),
        rootText.Replace("maxAngleX: 6", "maxAngleX: 91"),
        rootText.Replace("maxAngleX: 6", "maxAngleX: invalid"),
        rootText.Replace("endpointPosition: {x: 0, y: 0.1, z: 0}", "endpointPosition: {x: 0, y: 0, z: 0}"),
        rootText.Replace("maxAngleX: 6", "maxAngleX: 6\n  limitRotation: {x: 0, y: 20, z: 0}"),
        rootText.Replace("maxAngleX: 6", "maxAngleX: 6\n  maxAngleXCurve:\n    m_Curve:\n    - {time: 0, value: 1}")
    })
    {
        File.WriteAllText(input, variant);
        Check(Read().PhysBones.Single(p => p.RootBoneName == "CopyParent").AngleSegment == null,
            "Other limit shapes, missing endpoints, tilted axes and authored angle curves retain the existing chain");
    }
    foreach (string field in new[] { "gravityFalloff", "maxStretch", "maxSquish", "stretchMotion" })
    {
        string settings = $$"""
            maxAngleX: 6
              {{field}}: 0.5
              {{field}}Curve:
                m_Curve:
                - {time: 0, value: 1}
                - {time: 1, value: 0}
            """;
        File.WriteAllText(input, rootText.Replace("maxAngleX: 6", settings));
        Check(Read().PhysBones.Single(p => p.RootBoneName == "CopyParent").AngleSegment == null,
            $"A keyed {field} curve keeps the existing PhysBone chain");
    }
    File.WriteAllText(input, rootText);
    Check(!parsed.PhysBones.Single(p => p.RootBoneName == "HairRoot").Enabled &&
          parsed.PhysBones.Single(p => p.RootBoneName == "CopyParent").Enabled,
        "A serialized disabled PhysBone stays disabled and an omitted enabled flag defaults to true");
    Check(parsed.PhysBones.Count == 2 && parsed.PhysBones.Single(p => p.RootBoneName == "HairRoot").Pull == 0.7f &&
          parsed.PhysBones.Count(p => p.RootBoneName == "CopyParent") == 1,
        "Regular prefab imports nested PhysBones and local PhysBones exactly once within the selected subtree");
    Check(parsed.PhysBones.Single(p => p.RootBoneName == "HairRoot").RootBoneTarget.FbxGuid == null,
        "Physics-only prefab root must not alias the primary FBX root");
    var explicitCollider = parsed.PhysBones.Single(p => p.RootBoneName == "HairRoot").Colliders.Single();
    Check(explicitCollider.AttachBoneTarget.TransformFileId == 11 && explicitCollider.Offset.Y == 0.25f,
        "Collider with an explicit root keeps the offset in the referenced transform's space");
    Check(parsed.PhysBones.Single(p => p.RootBoneName == "CopyParent").Colliders.Single().AttachBoneTarget == explicitCollider.AttachBoneTarget,
        "A PhysBone in an outer prefab can reference a visible collider in a nested instance");
    var hairPlacement = parsed.PhysicsPlacements.Single(p => p.Transforms.Last().Key == $"{leafGuid}:2");
    Check(hairPlacement.Transforms.Last().LocalPosition.Y == 2 &&
          hairPlacement.Transforms.Any(t => t.Name == "CopyParent") &&
          parsed.PhysicsPlacements.Any(p => p.Transforms.Last().Key == $"{leafGuid}:11"),
        "Physics-only prefab retains its enclosing placement, local transform and chain descendants");
    Check(parsed.ModularBoneProxies.Count == 1 && parsed.ModularBoneProxies[0].SourceName == "HairRoot",
        "Nested Modular Avatar operations are included while EditorOnly and unrelated prefab instances are excluded");
    string excludeCollider = $$"""
    m_Modifications:
    - target: {fileID: 7, guid: {{leafGuid}}}
      propertyPath: m_TagString
      value: EditorOnly
""";
    File.WriteAllText(input, rootText.Replace("    m_TransformParent: {fileID: 33}\n",
        "    m_TransformParent: {fileID: 33}\n" + excludeCollider + "\n"));
    var excludedCollider = Read();
    var hair = excludedCollider.PhysBones.Single(p => p.RootBoneName == "HairRoot");
    Check(excludedCollider.EditorOnlyPrefabObjects[hair.RootBoneTarget.PrefabGuid].Contains(7) &&
          excludedCollider.PhysBones.All(p => p.Colliders.Count == 0) &&
          VrchatModelAdapter.ToAvatarModel(excludedCollider).SpringColliders.Count == 0,
        "A visible bone must not restore a collider whose component owner is EditorOnly");
    string modifications = $$"""
    m_Modifications:
    - target: {fileID: 3, guid: {{leafGuid}}}
      propertyPath: rootTransform
      objectReference: {fileID: 11, guid: {{leafGuid}}}
    - target: {fileID: 3, guid: {{leafGuid}}}
      propertyPath: m_Enabled
      value: 1
    - target: {fileID: 8, guid: {{leafGuid}}}
      propertyPath: rootTransform
      objectReference: {fileID: 0}
""";
    File.WriteAllText(input, rootText.Replace("    m_TransformParent: {fileID: 33}\n",
        "    m_TransformParent: {fileID: 33}\n" + modifications + "\n"));
    parsed = Read();
    var physics = parsed.PhysBones.Single(p => p.RootBoneName == "OverrideBone");
    Check(physics.Enabled, "A nested instance can re-enable a disabled source PhysBone");
    Check(physics.ComponentOwner is { Name: "HairRoot", TransformFileId: 2 } &&
          physics.ComponentOwner.PrefabGuid == leafGuid && physics.ComponentOwnerTemplate == "hair",
        "Nested root override keeps the separate component owner's identity for template selection");
    // Halfway along this weighted Bezier segment after scaling the key times by 3/4.
    Check(Math.Abs(physics.BuildRadiusCurve(3).Sample(.2625f) - .44375f) < .00002f,
        "Virtual endpoint scales key times before evaluating the authored weights and tangents");
    var collider = physics.Colliders.Single();
    Check(collider.AttachBoneName == "Collider" && collider.AttachBoneTarget.TransformFileId == 9 &&
          collider.Offset == new System.Numerics.Vector3(0, 0.25f, 0),
        "Nested PhysBone root override honors external GUID and null collider override restores its local attachment");
    foreach (bool enabled in new[] { false, true })
    {
        string colliderChange = modifications + "\n" + $$"""
    - target: {fileID: 8, guid: {{leafGuid}}}
      propertyPath: m_Enabled
      value: {{(enabled ? 1 : 0)}}
""";
        File.WriteAllText(input, rootText.Replace("    m_TransformParent: {fileID: 33}\n",
            "    m_TransformParent: {fileID: 33}\n" + colliderChange + "\n"));
        var changed = Read();
        var springs = VrchatModelAdapter.ToAvatarModel(changed);
        Check(changed.PhysBones.Single(p => p.RootBoneName == "OverrideBone").Colliders.Single().Enabled == enabled &&
              springs.SpringColliders.Count == (enabled ? 1 : 0) &&
              springs.SpringChains.Single(c => c.Name == "OverrideBone").ColliderIndices.Count == (enabled ? 1 : 0),
            "Collider overrides control both sphere generation and static collider references");
    }
    string Removal(string guid, long id) => $"    m_RemovedComponents:\n    - {{fileID: {id}, guid: {guid}}}\n";
    void RemoveFromWrapper(string removal)
    {
        File.WriteAllText(input, rootText.Replace("    m_TransformParent: {fileID: 33}\n",
            "    m_TransformParent: {fileID: 33}\n" + removal));
    }
    RemoveFromWrapper(Removal(leafGuid, 3));
    Check(Read().PhysBones.Single().RootBoneName == "CopyParent",
        "Removed nested PhysBone stays deleted while local PhysBone is retained");
    RemoveFromWrapper(Removal(leafGuid, 8));
    Check(Read().PhysBones.Single(p => p.RootBoneName == "HairRoot").Colliders.Count == 0,
        "Removed nested collider is not recreated by a surviving PhysBone reference");
    RemoveFromWrapper(Removal(wrapperGuid, 3 ^ 20));
    Check(Read().PhysBones.Single().RootBoneName == "CopyParent",
        "Outer component removal follows an omitted stripped alias through a wrapper");
    asset("Assets/PhysicsWrapper.prefab", wrapperGuid, Instance(20, leafGuid, 0) + $$"""

--- !u!114 &99 stripped
MonoBehaviour:
  m_CorrespondingSourceObject: {fileID: 3, guid: {{leafGuid}}}
  m_PrefabInstance: {fileID: 20}
""");
    RemoveFromWrapper(Removal(wrapperGuid, 99));
    Check(Read().PhysBones.Single().RootBoneName == "CopyParent",
        "Outer component removal follows an explicit stripped component alias");
    asset("Assets/PhysicsWrapper.prefab", wrapperGuid,
        Instance(20, leafGuid, 0) + Removal(leafGuid, 3) + Instance(21, leafGuid, 0));
    File.WriteAllText(input, rootText);
    Check(Read().PhysBones.Count(p => p.RootBoneName == "HairRoot") == 1,
        "Removing a component from one instance preserves another instance of the same prefab");
    asset("Assets/PhysicsWrapper.prefab", wrapperGuid, Instance(20, leafGuid, 0));
    Check(Read().PhysBones.Count == 2, "Component removal never mutates the reusable source scene");
    const string sceneGuid = "22222222222222222222222222222223";
    asset("Assets/PhysicsScene.unity", sceneGuid, leaf);
    using (var package = UnityPackage.Open(input))
    {
        var sceneAvatar = new VrchatAvatar();
        foreach (string method in new[] { "ParsePhysics", "ParseModularAvatarComponents" })
            typeof(VrchatAvatarParser).GetMethod(method, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .Invoke(null, new object?[] { package, sceneGuid, sceneAvatar, null });
        Check(sceneAvatar.PhysBones.Single().RootBoneName == "HairRoot" && sceneAvatar.ModularBoneProxies.Count == 1,
            "Shared component traversal preserves existing Unity scene source support");
    }
}

static void CheckCopiedBoneReferences(Func<string, string, string, string> asset, string modelGuid, string primaryGuid)
{
    const string prefabGuid = "12121212121212121212121212121212";
    string prefab = asset("Assets/BoneReferences.prefab", prefabGuid, """
--- !u!1 &1
GameObject:
  m_Name: Avatar
--- !u!4 &2
Transform:
  m_GameObject: {fileID: 1}
  m_Father: {fileID: 0}
--- !u!1 &3
GameObject:
  m_Name: Left
--- !u!4 &4
Transform:
  m_GameObject: {fileID: 3}
  m_Father: {fileID: 2}
--- !u!1 &5
GameObject:
  m_Name: Hips
--- !u!4 &6
Transform:
  m_GameObject: {fileID: 5}
  m_Father: {fileID: 4}
--- !u!1 &7
GameObject:
  m_Name: Right
--- !u!4 &8
Transform:
  m_GameObject: {fileID: 7}
  m_Father: {fileID: 2}
--- !u!1 &9
GameObject:
  m_Name: Hips
--- !u!4 &10
Transform:
  m_GameObject: {fileID: 9}
  m_Father: {fileID: 8}
""");
    VrchatBoneTarget? Resolve(UnityPackage package, string guid, long id) =>
        VrchatAvatarParser.ResolveCopiedBoneTarget(package, guid, id, primaryGuid);
    using (var package = UnityPackage.Open(prefab))
    {
        var left = Resolve(package, prefabGuid, 6)!;
        var right = Resolve(package, prefabGuid, 10)!;
        Check(left.FbxGuid == primaryGuid && right.FbxGuid == primaryGuid && left.Path == "Left/Hips" && right.Path == "Right/Hips",
            "Local bone references preserve full paths and primary skeleton scope despite duplicate names");
        Check(right.PrefabGuid == prefabGuid && right.TransformFileId == 10,
            "Copied bone retains serialized prefab and transform identity");
        Check(Resolve(package, prefabGuid, 0)?.Name == null, "Explicit null copied bone remains null");
        Check(Resolve(package, prefabGuid, 9) == null, "A GameObject cannot masquerade as a bone transform");
    }
    string originalBones = File.ReadAllText(prefab);
    File.WriteAllText(prefab, originalBones.Replace("m_Name: Hips", "m_Name: Pelvis"));
    using (var package = UnityPackage.Open(prefab))
    {
        var renamed = Resolve(package, prefabGuid, 10)!;
        Check(renamed.Name == "Pelvis" && renamed.Path == "Right/Pelvis" &&
              renamed.PrefabGuid == prefabGuid && renamed.TransformFileId == 10,
            "Renaming an unpacked bone changes its path but retains its serialized transform identity");
    }
    File.WriteAllText(prefab, originalBones);
    const string variantGuid = "13131313131313131313131313131313";
    long modelId = (long)typeof(UnityModelFileIdResolver).GetMethod("Compute",
        System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
        .Invoke(null, new object[] { "Transform", "//RootNode/Right/Shared/Transform", 0 })!;
    string variant = asset("Assets/BoneVariant.prefab", variantGuid, $$"""
--- !u!1001 &100
PrefabInstance:
  m_SourcePrefab: {fileID: 100100000, guid: {{prefabGuid}}}
--- !u!4 &20 stripped
Transform:
  m_CorrespondingSourceObject: {fileID: 10, guid: {{prefabGuid}}}
--- !u!4 &21 stripped
Transform:
  m_CorrespondingSourceObject: {fileID: {{modelId}}, guid: {{modelGuid}}}
""");
    using (var package = UnityPackage.Open(variant))
    {
        Check(Resolve(package, variantGuid, 20)?.Path == "Right/Hips" &&
              Resolve(package, variantGuid, 10 ^ 100)?.Path == "Right/Hips",
            "Explicit and omitted stripped bone references retain the original transform path");
        var target = Resolve(package, variantGuid, 21)!;
        Check(target.FbxGuid == modelGuid && target.Path!.EndsWith("/Right/Shared"),
            "FBX bone aliases retain source model and full path for duplicate node names");
        // Exercise serialized composition rather than a renderer-specific override helper.
        File.AppendAllText(prefab, $"\n--- !u!137 &30\nSkinnedMeshRenderer:\n  m_GameObject: {{fileID: 1}}\n  m_Bones:\n  - {{fileID: 6}}\n  - {{fileID: {modelId}, guid: {modelGuid}}}\n");
        string variantText = File.ReadAllText(variant);
        var targets = new Dictionary<int, VrchatBoneTarget>();
        void Override(long id, string? referenceGuid = null)
        {
            string modification = $"  m_Modification:\n    m_Modifications:\n    - target: {{guid: {prefabGuid}, fileID: 30}}\n      propertyPath: m_Bones.Array.data[0]\n      objectReference: {{fileID: {id}" +
                (referenceGuid == null ? "" : ", guid: " + referenceGuid) + "}\n";
            File.WriteAllText(variant, variantText.Replace("--- !u!4 &20", modification + "--- !u!4 &20"));
            using var input = UnityPackage.Open(variant);
            using var view = (UnityPackage)typeof(UnityPackage).Assembly.GetType("VrmToResonitePackage.Unity.UnityPrefabInstances")!
                .GetMethod("CreateView")!.Invoke(null, new object[] { input, variantGuid, null })!;
            var bones = view.ReadScene(view.ByGuid(prefabGuid)).Doc(30).Root["m_Bones"].Seq;
            for (int i = 0; i < bones.Count; i++) targets[i] = Resolve(view, bones[i].Guid ?? prefabGuid, bones[i].FileID ?? 0)!;
        }
        Override(20);
        Check(targets[0].Path == "Right/Hips" && targets[0].FbxGuid == primaryGuid,
            "Variant bone override resolves local objectReference in the overriding scene");
        Override(modelId, modelGuid);
        Check(targets[0].FbxGuid == modelGuid && targets[0].Path!.EndsWith("/Right/Shared"),
            "Variant bone override preserves explicit external model identity");
        Override(0);
        Check(targets[0].Name == null, "Variant bone override can explicitly clear a binding");
        Override(20);
        Check(targets[0].Path == "Right/Hips" && targets[1] == target,
            "An indexed Variant override leaves another same-named source bone untouched");
    }
}

static void CheckDuplicateSourceBones(Func<string, string, string, string> asset, bool multipleMaterials = false,
    bool transformHelpers = false)
{
    const string guid = "73737373737373737373737373737373";
    string model = asset("Assets/DuplicateBones.fbx", guid, """
; FBX 7.4.0 project file
FBXHeaderExtension: {
    FBXHeaderVersion: 1003
    FBXVersion: 7400
}
Objects: {
    Model: 1, "Model::Left", "Null" { }
    Model: 2, "Model::Right", "Null" { }
    Model: 3, "Model::Shared", "LimbNode" { }
    Model: 4, "Model::Shared", "LimbNode" { }
    Model: 5, "Model::Body", "Mesh" { }
    Geometry: 7, "Geometry::Triangle", "Mesh" {
        Vertices: *9 { a: 0,0,0,1,0,0,0,1,0 }
        PolygonVertexIndex: *3 { a: 0,1,-3 }
    }
    Deformer: 10, "Deformer::Skin", "Skin" { }
    Deformer: 11, "SubDeformer::Left", "Cluster" {
        Indexes: *2 { a: 0,1 }
        Weights: *2 { a: 1,1 }
        Transform: *16 { a: 1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1 }
        TransformLink: *16 { a: 1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1 }
    }
    Deformer: 12, "SubDeformer::Right", "Cluster" {
        Indexes: *1 { a: 2 }
        Weights: *1 { a: 1 }
        Transform: *16 { a: 1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1 }
        TransformLink: *16 { a: 1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1 }
    }
}
Connections: {
    C: "OO",1,0
    C: "OO",2,0
    C: "OO",3,1
    C: "OO",4,2
    C: "OO",5,0
    C: "OO",7,5
    C: "OO",10,7
    C: "OO",11,10
    C: "OO",12,10
    C: "OO",3,11
    C: "OO",4,12
}
""");
    if (multipleMaterials)
    {
        string fbx = File.ReadAllText(model)
            .Replace("PolygonVertexIndex: *3 { a: 0,1,-3 }", """
PolygonVertexIndex: *6 { a: 0,1,-3,0,1,-3 }
        LayerElementMaterial: 0 {
            Version: 101
            MappingInformationType: "ByPolygon"
            ReferenceInformationType: "IndexToDirect"
            Materials: *2 { a: 0,1 }
        }
        Layer: 0 {
            Version: 100
            LayerElement: {
                Type: "LayerElementMaterial"
                TypedIndex: 0
            }
        }
""")
            .Replace("    Deformer: 10,", """
    Material: 20, "Material::First", "" { ShadingModel: "phong" }
    Material: 21, "Material::Second", "" { ShadingModel: "phong" }
    Deformer: 10,
""")
            .Replace("    C: \"OO\",7,5", "    C: \"OO\",20,5\n    C: \"OO\",21,5\n    C: \"OO\",7,5");
        File.WriteAllText(model, fbx);
    }
    if (transformHelpers)
    {
        string fbx = File.ReadAllText(model).Replace("\"Null\" { }", """
"Null" {
        Properties70: {
            P: "PreRotation", "Vector3D", "Vector", "",90,0,0
            P: "Lcl Rotation", "Lcl Rotation", "", "A",0,30,0
        }
    }
""");
        File.WriteAllText(model, fbx);
        using var context = new Assimp.AssimpContext();
        var imported = context.ImportFile(model, Assimp.PostProcessSteps.None);
        Check(imported.RootNode.Children.Any(node => UnityModelPath.IsTransformHelper(node.Name)),
            "Regression FBX generates actual Assimp pre-rotation helper nodes");
    }
    File.AppendAllText(model + ".meta", "ModelImporter:\n  internalIDToNameTable:\n  - first:\n      43: 4300000\n    second: Body\n");
    string prefab = asset("Assets/DuplicateBones.prefab", "74747474747474747474747474747474",
        RendererPrefab(guid, "Untagged") + "\n  m_Bones:\n  - {fileID: 0}\n  - {fileID: 0}\n");
    using var package = UnityPackage.Open(prefab);
    var resolver = new UnityModelFileIdResolver(package.ByGuid(guid));
    if (!multipleMaterials && !transformHelpers) ModelObjectNameChecks.Run(asset, guid);
    if (!multipleMaterials && !transformHelpers) ModelObjectScaleChecks.Run(asset, guid);
    if (!multipleMaterials && !transformHelpers) HierarchyStateChecks.Run(asset, guid);
    if (!multipleMaterials && !transformHelpers) ModelRootPlacementChecks.Run(asset, guid);
    if (transformHelpers)
    {
        long boneId = UnityModelFileIdResolver.Compute("Transform", "//RootNode/Left/Shared/Transform", 0);
        Check(resolver.ResolveNodePath(boneId) == "RootNode/Left/Shared" &&
              resolver.NodePathsUnder(0).All(path => !path.Contains("_$AssimpFbx$_")),
            "Unity model file IDs and skeleton paths exclude generated transform helpers");
    }
    Check(resolver.MeshBoneNames["Body"].SequenceEqual(new[] { "Shared", "Shared" }) &&
          resolver.MeshBoneNamesByPath.Values.Single().Length == 2,
        "FBX source bones retain duplicate names in bone-index order");
    var avatar = new VrchatAvatar { FbxGuid = guid };
    var scene = package.ReadScene(package.InputPrefab);
    VrchatAvatarParser.CollectAuthoredMeshCopy(package, package.InputPrefab.Guid, scene, scene.Doc(2), avatar);
    Check(avatar.MeshCopies.Single().BoneTargets.Count == 2,
        "Authored copied renderer accepts the full bone array without collapsing identical source names");
    // Local unpacked bones must serve both skin bindings and accessory placement.
    string local = "--- !u!1 &100\nGameObject:\n  m_Name: Avatar\n--- !u!4 &101\nTransform:\n  m_GameObject: {fileID: 100}\n  m_Father: {fileID: 0}\n";
    foreach (var (id, name, parent) in new[] { (110, "Left", 101), (120, "Shared", 111),
                 (130, "Right", 101), (140, "Shared", 131), (150, "Attachment", 121) })
        local += $"--- !u!1 &{id}\nGameObject:\n  m_Name: {name}\n--- !u!4 &{id + 1}\nTransform:\n  m_GameObject: {{fileID: {id}}}\n  m_Father: {{fileID: {parent}}}\n";
    local = local.Replace("m_Name: Shared\n", "m_Name: Shared\n  m_IsActive: 0\n");
    local = local.Replace("m_GameObject: {fileID: 110}\n", "m_GameObject: {fileID: 110}\n  m_LocalRotation: {x: 0, y: 0, z: 0.6, w: 0.8}\n")
        .Replace("m_GameObject: {fileID: 120}\n", "m_GameObject: {fileID: 120}\n  m_LocalPosition: {x: 0.12, y: 0.34, z: -0.56}\n  m_LocalScale: {x: 1.15, y: 0.9, z: -1}\n");
    string accessory = RendererPrefab(guid, "Untagged") + "\n  m_Bones:\n  - {fileID: 121}\n  - {fileID: 141}\n" + local;
    accessory += $$"""

--- !u!1 &200
GameObject:
  m_Name: StaticAccessory
--- !u!4 &201
Transform:
  m_GameObject: {fileID: 200}
  m_Father: {fileID: 151}
--- !u!33 &202
MeshFilter:
  m_GameObject: {fileID: 200}
  m_Mesh: {fileID: 4300000, guid: {{guid}}}
--- !u!23 &203
MeshRenderer:
  m_GameObject: {fileID: 200}
""";
    string accessoryFile = asset("Assets/UnpackedAccessory.prefab", "74747474747474747474747474747475", accessory);
    if (!multipleMaterials && !transformHelpers)
    {
        UnpackedModelRootChecks.Run(asset, File.ReadAllText(model), accessory, guid);
        UnpackedFbxAttachmentChecks.Run(asset, File.ReadAllText(model), accessory, guid);
        UnweightedSkeletonChecks.Run(asset, File.ReadAllText(model), accessory, guid);
    }
    using var accessoryPackage = UnityPackage.Open(accessoryFile);
    var accessoryScene = accessoryPackage.ReadScene(accessoryPackage.InputPrefab);
    var placement = new VrchatAvatarParser.FbxPlacement();
    VrchatAvatarParser.CaptureLocalPlacementParents(accessoryPackage, accessoryPackage.InputPrefab.Guid, 151, placement, guid);
    var parents = placement.ParentTransforms;
    Check(parents.Count == 2 && parents[0].ImportedBone?.Path == "Left/Shared" &&
          parents[0].ImportedBone.TransformFileId == 121 && parents[1].Name == "Attachment",
        "Unpacked accessory uses the imported bone path and retains only its authored attachment");
    Check(placement.ParentFbxGuid == guid,
        "Imported bone parent carries its model identity for static import scale correction");
    Check(!parents[0].Active, "Imported bone parent preserves authored inactive state");
    foreach (bool removed in new[] { false, true })
    {
        var skinAvatar = new VrchatAvatar { FbxGuid = guid };
        var skinCopy = new VrchatMeshCopy(guid, "Body", "Clothing", true, true) { RendererRemoved = removed };
        skinCopy.BoneTargets[0] = new(guid, "Attachment", "Left/Shared/Attachment", accessoryPackage.InputPrefab.Guid, 151);
        skinAvatar.MeshCopies.Add(skinCopy); // FBX source, no GeneratedMesh and no PhysBone.
        typeof(VrchatAvatarParser).GetMethod("ParsePhysics", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, new object[] { accessoryPackage, accessoryPackage.InputPrefab.Guid, skinAvatar, null });
        var skinPlacement = skinAvatar.PhysicsPlacements.SingleOrDefault(p =>
            p.Transforms.LastOrDefault()?.Key == $"{accessoryPackage.InputPrefab.Guid}:151");
        Check(removed ? skinPlacement == null : skinPlacement != null &&
              skinPlacement.Transforms.First().ImportedBone?.Path == "Left/Shared" &&
              skinPlacement.Transforms.Last().ImportedBone == null,
            removed ? "Removed FBX renderer does not create otherwise unused skin bones" :
                "FBX skin creates its authored bone below the exact imported parent without physics");
    }
    var authoredAvatar = new VrchatAvatar { FbxGuid = guid };
    typeof(VrchatAvatarParser).GetMethod("ParsePhysics", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
        .Invoke(null, new object[] { accessoryPackage, accessoryPackage.InputPrefab.Guid, authoredAvatar, null });
    var authoredBone = authoredAvatar.AuthoredBoneTransforms.Single(pair => pair.Key.Path == "Left/Shared");
    Check(authoredBone.Value.Position == new System.Numerics.Vector3(.12f, .34f, -.56f) &&
          authoredBone.Value.Scale == new System.Numerics.Vector3(1.15f, .9f, -1) && authoredBone.Value.Rotation == null &&
          authoredAvatar.AuthoredBoneTransforms.Single(pair => pair.Key.Path == "Left").Value.Rotation ==
              new System.Numerics.Quaternion(0, 0, .6f, .8f) &&
          authoredAvatar.AuthoredBoneTransforms.Count == 2,
        "Unpacked bone TRS includes unweighted ancestors without physics, preserves missing fields and full-path identity");
    string physics = accessory;
    foreach (var (id, name, parent) in new[] { (300, "PhysicsHelper", 121), (310, "Tip", 301), (320, "ColliderHelper", 101) })
        physics += $"\n--- !u!1 &{id}\nGameObject:\n  m_Name: {name}\n--- !u!4 &{id + 1}\nTransform:\n  m_GameObject: {{fileID: {id}}}\n  m_Father: {{fileID: {parent}}}\n  m_LocalPosition: {{x: 0, y: 2, z: 0}}\n";
    physics = physics.Replace("m_GameObject: {fileID: 300}\n  m_Father:",
        "m_GameObject: {fileID: 300}\n  m_Children:\n  - {fileID: 311}\n  m_Father:");
    physics += """

--- !u!114 &302
MonoBehaviour:
  m_GameObject: {fileID: 300}
  m_Script: {fileID: 1661641543, guid: 2a2c05204084d904aa4945ccff20d8e5}
  rootTransform: {fileID: 301}
  colliders:
  - {fileID: 322}
--- !u!114 &322
MonoBehaviour:
  m_GameObject: {fileID: 320}
  rootTransform: {fileID: 321}
  radius: 0.1
""";
    string physicsFile = asset("Assets/UnpackedPhysics.prefab", "74747474747474747474747474747477", physics);
    using (var physicsPackage = UnityPackage.Open(physicsFile))
    {
        var physicsAvatar = new VrchatAvatar { FbxGuid = guid };
        typeof(VrchatAvatarParser).GetMethod("ParsePhysics", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, new object[] { physicsPackage, physicsPackage.InputPrefab.Guid, physicsAvatar, null });
        var bone = physicsAvatar.PhysBones.Single();
        Check(bone.RootBoneTarget.FbxGuid == guid && bone.Colliders.Single().AttachBoneTarget.FbxGuid == guid,
            "Unpacked authored physics helpers reproduce inferred FBX identities");
        var transforms = physicsAvatar.PhysicsPlacements.SelectMany(p => p.Transforms).ToList();
        Check(new[] { 301, 311, 321 }.All(id => transforms.Any(t => t.Key == $"{physicsPackage.InputPrefab.Guid}:{id}" &&
                  t.ImportedBone == null && t.LocalPosition.Y == 2)),
            "Inferred FBX identities retain authored physics roots, descendants and colliders");
        Check(transforms.Any(t => t.ImportedBone?.Path == "Left/Shared"),
            "Authored physics helper reuses its verified imported skeleton parent");
    }
    const string extraModelGuid = "73737373737373737373737373737374";
    const string bakedMeshGuid = "73737373737373737373737373737375";
    asset("Assets/BakedMesh.asset", bakedMeshGuid, "--- !u!43 &4300000\nMesh:\n  m_Name: Body\n");
    File.AppendAllText(model + ".meta", "  humanDescription:\n    human:\n    - boneName: Shared\n      humanName: Hips\n");
    string bakedFile = asset("Assets/BakedPhysics.prefab", "74747474747474747474747474747481",
        physics.Replace($"guid: {guid}", $"guid: {bakedMeshGuid}")
            .Replace("m_Name: Avatar\n", "m_Name: Avatar\n  m_Component:\n  - component: {fileID: 102}\n") +
        $"\n--- !u!95 &102\nAnimator:\n  m_GameObject: {{fileID: 100}}\n  m_Avatar: {{fileID: 9000000, guid: {guid}}}\n" +
        "--- !u!4 &3\nTransform:\n  m_GameObject: {fileID: 1}\n  m_Father: {fileID: 101}\n");
    using (var bakedPackage = UnityPackage.Open(bakedFile))
    {
        var bakedScene = bakedPackage.ReadScene(bakedPackage.InputPrefab);
        var bakedAvatar = new VrchatAvatar();
        object InvokeParser(string method, params object[] args) => typeof(VrchatAvatarParser)
            .GetMethod(method, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, args);
        InvokeParser("ResolveFbx", bakedPackage, bakedScene, bakedScene.Doc(100),
            bakedScene.GameObjects.Select(go => go.FileId).ToHashSet(), bakedAvatar);
        Check(bakedAvatar.FbxGuid == guid, "Baked mesh prefab selects its root Animator humanoid FBX");
        InvokeParser("ApplyUnpackedRootPlacement", bakedPackage, bakedPackage.InputPrefab.Guid,
            bakedScene, bakedScene.Doc(100), bakedAvatar);
        Check(bakedAvatar.HasUnpackedRootPlacement &&
              bakedAvatar.FbxParentTransforms.Any(t => t.Key == $"{bakedPackage.InputPrefab.Guid}:101"),
            "Unpacked Animator skeleton retains the authored avatar root as a placement parent");
        InvokeParser("ParsePhysics", bakedPackage, bakedPackage.InputPrefab.Guid, bakedAvatar, null);
        bool importedSkeleton = bakedAvatar.PhysicsPlacements.SelectMany(p => p.Transforms)
            .Any(t => t.ImportedBone is { } bone && bone.FbxGuid == guid && bone.Path == "Left/Shared");
        Console.WriteLine($"Baked physics retains imported skeleton: {importedSkeleton}");
        var descriptor = new YamlDocument { Root = UnityYaml.ParseFlatDocument(
            "lipSync: 3\nVisemeSkinnedMesh: {fileID: 2}\nVisemeBlendShapes: [Blink]\nenableEyeLook: 1\ncustomEyeLookSettings:\n  eyelidType: 2\n  eyelidsSkinnedMesh: {fileID: 2}\n  eyelidsBlendshapes: 00000000\n") };
        InvokeParser("ParseDescriptor", bakedPackage, bakedScene, descriptor, bakedAvatar, bakedPackage.InputPrefab.Guid);
        var adapted = VrchatModelAdapter.ToAvatarModel(bakedAvatar);
        bool authoredFace = adapted.Expressions.Count == 2 && adapted.Expressions.All(e =>
            adapted.NodeTargets[adapted.MeshToNodes[e.Binds.Single().MeshIndex].Single()] is { } target &&
            target.PrefabGuid == bakedPackage.InputPrefab.Guid && target.TransformFileId == 3);
        Console.WriteLine($"Baked descriptor face resolves authored renderer: {authoredFace}");
        Check(importedSkeleton && authoredFace, "Standalone meshes use authored face identity and Animator-selected physics skeleton");
        Check(bakedAvatar.PhysicsPlacements.SelectMany(p => p.Transforms)
                .Any(t => t.Name == "PhysicsHelper" && t.ImportedBone == null && t.LocalPosition.Y == 2),
            "Baked physics preserves authored helpers absent from the selected FBX");
        string missingFile = asset("Assets/BakedMissingFace.prefab", "74747474747474747474747474747482",
            File.ReadAllText(bakedFile).Replace("m_Name: Body\n", "m_Name: MissingFace\n"));
        using var missingPackage = UnityPackage.Open(missingFile);
        var missingAvatar = new VrchatAvatar { FbxGuid = guid };
        InvokeParser("ParseDescriptor", missingPackage, missingPackage.ReadScene(missingPackage.InputPrefab),
            descriptor, missingAvatar, missingPackage.InputPrefab.Guid);
        Check(missingAvatar.Visemes.Single().MeshTarget is { FbxGuid: null, PrefabGuid: not null } &&
              missingAvatar.Blink.MeshTarget is { FbxGuid: null, PrefabGuid: not null },
            "Missing baked face renderers retain strict identity instead of selecting another renderer");
    }
    asset("Assets/PhysicsAccessory.fbx", extraModelGuid, File.ReadAllText(model));
    if (!multipleMaterials && !transformHelpers)
    {
        string composed = asset("Assets/UnpackedWithAccessory.prefab", "ba242424242424242424242424242424",
            File.ReadAllText(bakedFile).Replace(bakedMeshGuid, guid) + $$"""

--- !u!114 &401
MonoBehaviour:
  m_GameObject: {fileID: 100}
  m_Script: {fileID: 542108242, guid: {{VrchatConstants.AvatarDescriptorScriptGuid}}}
--- !u!1001 &402
PrefabInstance:
  m_Modification:
    m_TransformParent: {fileID: 151}
  m_SourcePrefab: {fileID: 100100000, guid: {{extraModelGuid}}}
""");
        using var composedPackage = UnityPackage.Open(composed);
        var parsed = VrchatAvatarParser.Parse(composedPackage);
        Check(parsed.HasUnpackedRootPlacement && parsed.FbxGuid == guid &&
              parsed.FbxParentTransforms.Single().Key == $"{composedPackage.InputPrefab.Guid}:101" &&
              parsed.AdditionalFbxs.Single(m => m.Guid == extraModelGuid).ParentTransforms.Last().Name == "Attachment",
            "Nested FBX placement keeps the unpacked skeleton under the authored avatar root");
    }
    foreach (var (units, scale, nested, expectedScale) in new[]
             { (100, 0.01f, false, 0.01f), (100, 1.1f, false, 1.1f),
               (1, 0.01f, false, 0.01f), (100, 0.01f, true, 0.01f) })
    {
        const string unitGuid = "9b9c55d64d59402d91f4853612c7b782";
        asset("Assets/UnitRoot.fbx", unitGuid, File.ReadAllText(model).Replace("Objects: {",
            "GlobalSettings: {\n Properties70: {\n P: \"UnitScaleFactor\", \"double\", \"Number\", \"\", " + units + "\n }\n}\nObjects: {"));
        string rootFixture = local.Replace("m_GameObject: {fileID: 100}\n",
            "m_GameObject: {fileID: 100}\n  m_LocalScale: {x: " + scale.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            ", y: " + scale.ToString(System.Globalization.CultureInfo.InvariantCulture) + ", z: " + scale.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}\n");
        if (nested) rootFixture = rootFixture.Replace("m_Father: {fileID: 0}", "m_Father: {fileID: 901}") +
            "\n--- !u!1 &900\nGameObject:\n  m_Name: Outer\n--- !u!4 &901\nTransform:\n  m_GameObject: {fileID: 900}\n  m_Father: {fileID: 0}\n";
        string unitPrefab = asset("Assets/UnitRoot.prefab", "74747474747474747474747474747486", rootFixture);
        using var unitPackage = UnityPackage.Open(unitPrefab);
        var unitScene = unitPackage.ReadScene(unitPackage.InputPrefab);
        var unitAvatar = new VrchatAvatar { FbxGuid = unitGuid };
        typeof(VrchatAvatarParser).GetMethod("ApplyUnpackedRootPlacement", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, new object[] { unitPackage, unitPackage.InputPrefab.Guid, unitScene, unitScene.Doc(100), unitAvatar });
        Check(Math.Abs(unitAvatar.FbxParentTransforms.Last().LocalScale.X - expectedScale) < 0.000001f,
            $"Unpacked authored root scale is independent of FBX units (units={units}, scale={scale}, nested={nested})");
    }
    string mergeFixture = local
        .Replace("m_GameObject: {fileID: 110}\n", "m_GameObject: {fileID: 110}\n  m_Children:\n  - {fileID: 121}\n")
        .Replace("m_GameObject: {fileID: 130}\n", "m_GameObject: {fileID: 130}\n  m_Children:\n  - {fileID: 141}\n") + $$"""

--- !u!137 &500
SkinnedMeshRenderer:
  m_GameObject: {fileID: 100}
  m_Mesh: {fileID: 4300000, guid: {{guid}}}
  m_Bones:
  - {fileID: 121}
--- !u!137 &501
SkinnedMeshRenderer:
  m_GameObject: {fileID: 100}
  m_Mesh: {fileID: 4300000, guid: {{extraModelGuid}}}
  m_Bones:
  - {fileID: 141}
--- !u!114 &502
MonoBehaviour:
  m_GameObject: {fileID: 130}
  m_Script: {guid: 2df373bf91cf30b4bbd495e11cb1a2ec}
  mergeTarget:
    targetObject: {fileID: 110}
""";
    string mergeFile = asset("Assets/UnpackedMerge.prefab", "74747474747474747474747474747479", mergeFixture);
    using (var mergePackage = UnityPackage.Open(mergeFile))
    {
        var mergeAvatar = new VrchatAvatar { FbxGuid = guid };
        var mergeScene = mergePackage.ReadScene(mergePackage.InputPrefab);
        typeof(VrchatAvatarParser).GetMethod("ResolveFbx", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, new object[] { mergePackage, mergeScene, mergeScene.Doc(100),
                mergeScene.GameObjects.Select(go => go.FileId).ToHashSet(), mergeAvatar });
        typeof(VrchatAvatarParser).GetMethod("ApplyUnpackedRootPlacement", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, new object[] { mergePackage, mergePackage.InputPrefab.Guid, mergeScene, mergeScene.Doc(100), mergeAvatar });
        Check(mergeAvatar.AdditionalFbxs.Single().ParentTransforms.Select(t => t.Key)
                .SequenceEqual(mergeAvatar.FbxParentTransforms.Select(t => t.Key)) &&
              mergeAvatar.FbxParentTransforms.Single().Key == $"{mergePackage.InputPrefab.Guid}:101",
            "Unpacked body and clothing skeletons share their authored avatar root placement");
        typeof(VrchatAvatarParser).GetMethod("ParseModularAvatarComponents", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, new object[] { mergePackage, mergePackage.InputPrefab.Guid, mergeAvatar, null });
        var merge = mergeAvatar.ModularMergeArmatures.Single();
        Check(merge.SourceBoneTarget.FbxGuid == null && merge.TargetBoneTarget.FbxGuid == null,
            "Multiple-model unpacked merge reproduces prefab-only armature identities");
        var transforms = mergeAvatar.PhysicsPlacements.SelectMany(p => p.Transforms).ToList();
        Check(transforms.Any(t => t.Key == $"{mergePackage.InputPrefab.Guid}:111" &&
                  t.ImportedBone?.FbxGuid == guid && t.ImportedBone.Path == "Left") &&
              transforms.Any(t => t.Key == $"{mergePackage.InputPrefab.Guid}:131" &&
                  t.ImportedBone?.FbxGuid == extraModelGuid && t.ImportedBone.Path == "Right"),
            "Unpacked merge armatures reuse skin-verified model ancestors without physics or mesh-parent placements");
    }
    foreach (var (targetPath, explicitId, expectedId) in new[]
             { ("Left", 0, 111), ("Left/Shared", 0, 121), ("Right/Shared", 0, 141),
               ("Missing/Shared", 0, 0), ("Right/Shared", 110, 111), ("Left", 0, 0), ("", 0, 0),
               ("$$AVATAR", 0, 0) })
    {
        string legacyFixture = mergeFixture.Replace("targetObject: {fileID: 110}",
            $"targetObject: {{fileID: {explicitId}}}\n    referencePath: {targetPath}");
        if (targetPath == "$$AVATAR")
            legacyFixture = legacyFixture.Replace("m_GameObject: {fileID: 100}\n  m_Father:",
                "m_GameObject: {fileID: 100}\n  m_Children:\n  - {fileID: 111}\n  - {fileID: 131}\n  m_Father:");
        if (targetPath == "Left" && expectedId == 0)
            legacyFixture += "\n--- !u!1 &600\nGameObject:\n  m_Name: Left\n--- !u!4 &601\nTransform:\n  m_GameObject: {fileID: 600}\n  m_Father: {fileID: 101}\n";
        string legacyFile = asset("Assets/LegacyMerge.prefab", "74747474747474747474747474747483",
            legacyFixture);
        using var legacyPackage = UnityPackage.Open(legacyFile);
        var legacyAvatar = new VrchatAvatar { FbxGuid = guid,
            DescriptorRootTarget = new VrchatBoneTarget(null, "Avatar", "", legacyPackage.InputPrefab.Guid, 101) };
        typeof(VrchatAvatarParser).GetMethod("ParseModularAvatarComponents", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, new object[] { legacyPackage, legacyPackage.InputPrefab.Guid, legacyAvatar, null });
        if (targetPath.Length == 0)
        {
            Check(legacyAvatar.ModularMergeArmatures.Count == 0, "Unset legacy merge target must not default to the avatar root");
            continue;
        }
        var target = legacyAvatar.ModularMergeArmatures.Single().TargetBoneTarget;
        if (targetPath == "$$AVATAR")
        {
            Check(!legacyAvatar.PhysicsPlacements.SelectMany(p => p.Transforms).Any(t =>
                    t.Key == $"{legacyPackage.InputPrefab.Guid}:121" && t.ImportedBone == null),
                "Legacy avatar-root merge must not replace the unrelated body skeleton with authored slots");
            Check(legacyAvatar.ModularMergeArmatures.Single().TargetPath == "$$AVATAR",
                "Legacy avatar-root merge retains runtime descriptor resolution");
        }
        Check((target?.TransformFileId ?? 0) == expectedId,
            $"Legacy merge resolves descriptor-relative authored identity ({targetPath}, explicit={explicitId})");
        if (expectedId == 111)
            Check(legacyAvatar.PhysicsPlacements.SelectMany(p => p.Transforms).Any(t =>
                t.Key == $"{legacyPackage.InputPrefab.Guid}:111" && t.ImportedBone?.FbxGuid == guid),
                "Legacy merge captures its imported target skeleton outside the authored descriptor hierarchy");
    }
    string sharedMergeFile = asset("Assets/SharedSkeletonMerge.prefab", "74747474747474747474747474747484",
        mergeFixture.Replace("targetObject: {fileID: 110}", "targetObject: {fileID: 0}\n    referencePath: Left") + $$"""

--- !u!137 &503
SkinnedMeshRenderer:
  m_GameObject: {fileID: 100}
  m_Mesh: {fileID: 4300000, guid: {{extraModelGuid}}}
  m_Bones:
  - {fileID: 121}
""");
    using (var sharedPackage = UnityPackage.Open(sharedMergeFile))
    {
        var sharedAvatar = new VrchatAvatar { FbxGuid = guid,
            DescriptorRootTarget = new VrchatBoneTarget(null, "Avatar", "", sharedPackage.InputPrefab.Guid, 101) };
        typeof(VrchatAvatarParser).GetMethod("ParseModularAvatarComponents", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, new object[] { sharedPackage, sharedPackage.InputPrefab.Guid, sharedAvatar, null });
        var transforms = sharedAvatar.PhysicsPlacements.SelectMany(p => p.Transforms).ToList();
        foreach (int id in new[] { 111, 121 })
            Check(transforms.Any(t => t.Key == $"{sharedPackage.InputPrefab.Guid}:{id}") &&
                  transforms.Where(t => t.Key == $"{sharedPackage.InputPrefab.Guid}:{id}")
                      .All(t => t.ImportedBone?.FbxGuid == guid),
                "Legacy merge target shared by multiple FBX skins retains the imported body skeleton");
        Check(transforms.Any(t => t.Key == $"{sharedPackage.InputPrefab.Guid}:131" &&
                  t.ImportedBone?.FbxGuid == extraModelGuid),
            "Shared target does not change the separate source skeleton's model ownership");
    }
    string multipleModelPhysics = asset("Assets/MultipleModelPhysics.prefab", "74747474747474747474747474747478", physics + $$"""

--- !u!1 &400
GameObject:
  m_Name: OtherModel
--- !u!4 &401
Transform:
  m_GameObject: {fileID: 400}
  m_Father: {fileID: 101}
--- !u!33 &402
MeshFilter:
  m_GameObject: {fileID: 400}
  m_Mesh: {fileID: 4300000, guid: {{extraModelGuid}}}
--- !u!23 &403
MeshRenderer:
  m_GameObject: {fileID: 400}
""");
    using (var physicsPackage = UnityPackage.Open(multipleModelPhysics))
    {
        var physicsAvatar = new VrchatAvatar { FbxGuid = guid };
        typeof(VrchatAvatarParser).GetMethod("ParsePhysics", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, new object[] { physicsPackage, physicsPackage.InputPrefab.Guid, physicsAvatar, null });
        var transforms = physicsAvatar.PhysicsPlacements.SelectMany(p => p.Transforms).ToList();
        Check(transforms.Any(t => t.ImportedBone is { } bone && bone.FbxGuid == guid && bone.Path == "Left/Shared"),
            "Multiple local models retain the primary imported skeleton for authored physics helpers");
        Check(transforms.Where(t => t.Key == $"{physicsPackage.InputPrefab.Guid}:121").All(t => t.ImportedBone != null),
            "Physics placement never duplicates the primary skin and humanoid skeleton");
    }
    const string secondAccessoryGuid = "73737373737373737373737373737376";
    asset("Assets/SecondPhysicsAccessory.fbx", secondAccessoryGuid, File.ReadAllText(model));
    foreach (int accessoryCount in new[] { 1, 2 })
    {
        string fixture = File.ReadAllText(bakedFile);
        for (int i = 0; i < accessoryCount; i++)
        {
            int id = 400 + i * 100;
            string accessoryGuid = i == 0 ? extraModelGuid : secondAccessoryGuid;
            fixture += $"\n--- !u!1 &{id}\nGameObject:\n  m_Name: Accessory{i}\n" +
                $"--- !u!4 &{id + 1}\nTransform:\n  m_GameObject: {{fileID: {id}}}\n  m_Father: {{fileID: 101}}\n" +
                $"--- !u!33 &{id + 2}\nMeshFilter:\n  m_GameObject: {{fileID: {id}}}\n  m_Mesh: {{fileID: 4300000, guid: {accessoryGuid}}}\n" +
                $"--- !u!23 &{id + 3}\nMeshRenderer:\n  m_GameObject: {{fileID: {id}}}\n";
        }
        string file = asset("Assets/BakedAccessoryEyes.prefab", "74747474747474747474747474747485", fixture);
        using var eyePackage = UnityPackage.Open(file);
        var eyeScene = eyePackage.ReadScene(eyePackage.InputPrefab);
        var eyeAvatar = new VrchatAvatar { FbxGuid = guid };
        var descriptor = new YamlDocument { Root = UnityYaml.ParseFlatDocument(
            "enableEyeLook: 1\ncustomEyeLookSettings:\n  leftEye: {fileID: 121}\n  rightEye: {fileID: 141}\n") };
        typeof(VrchatAvatarParser).GetMethod("ParseDescriptor", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, new object[] { eyePackage, eyeScene, descriptor, eyeAvatar, eyePackage.InputPrefab.Guid });
        typeof(VrchatAvatarParser).GetMethod("ParsePhysics", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(null, new object[] { eyePackage, eyePackage.InputPrefab.Guid, eyeAvatar, null });
        Check(eyeAvatar.LeftEyeBoneTarget?.FbxGuid == guid && eyeAvatar.RightEyeBoneTarget?.FbxGuid == guid,
            $"Baked body with {accessoryCount} accessory FBXs resolves eyes to the Animator skeleton");
        var transforms = eyeAvatar.PhysicsPlacements.SelectMany(p => p.Transforms).ToList();
        foreach (var (id, path) in new[] { (121, "Left/Shared"), (141, "Right/Shared") })
            Check(transforms.Any(t => t.Key == $"{eyePackage.InputPrefab.Guid}:{id}" &&
                      t.ImportedBone?.FbxGuid == guid && t.ImportedBone.Path == path) &&
                  transforms.Where(t => t.Key == $"{eyePackage.InputPrefab.Guid}:{id}").All(t => t.ImportedBone != null),
                "Descriptor eyes reuse imported bones without an authored duplicate skeleton");
        Check(transforms.Any(t => t.Name == "PhysicsHelper" && t.ImportedBone == null && t.LocalPosition.Y == 2),
            "Baked accessory eyes preserve unrelated authored physics helpers");
    }
    var accessoryAvatar = new VrchatAvatar { FbxGuid = guid };
    VrchatAvatarParser.CollectAuthoredMeshCopy(accessoryPackage, accessoryPackage.InputPrefab.Guid, accessoryScene,
        accessoryScene.Doc(203), accessoryAvatar);
    var staticCopy = accessoryAvatar.MeshCopies.Single();
    Check(!staticCopy.IsSkinned && staticCopy.ParentTransforms.Count == 2 &&
          staticCopy.ParentTransforms[0].ImportedBone?.Path == "Left/Shared",
        "Static accessory collector preserves the imported unpacked skeleton parent");
    string nestedFile = asset("Assets/NestedUnpacked.prefab", "74747474747474747474747474747476",
        accessory.Replace("m_Father: {fileID: 0}", "m_Father: {fileID: 901}") +
        "\n--- !u!1 &900\nGameObject:\n  m_Name: Container\n--- !u!4 &901\nTransform:\n  m_GameObject: {fileID: 900}\n  m_Father: {fileID: 0}\n");
    using var nestedPackage = UnityPackage.Open(nestedFile);
    var nestedScene = nestedPackage.ReadScene(nestedPackage.InputPrefab);
    using var nestedView = (UnityPackage)typeof(UnityPackage).Assembly.GetType("VrmToResonitePackage.Unity.UnityPrefabInstances")!
        .GetMethod("CreateView")!.Invoke(null, new object[] { nestedPackage, nestedPackage.InputPrefab.Guid,
            nestedScene.GameObjects.Where(go => go.FileId != 900).Select(go => go.FileId).ToHashSet() })!;
    var nestedAvatar = new VrchatAvatar { FbxGuid = guid };
    var nestedViewScene = nestedView.ReadScene(nestedView.ByGuid(nestedPackage.InputPrefab.Guid));
    VrchatAvatarParser.CollectAuthoredMeshCopy(nestedView, nestedPackage.InputPrefab.Guid, nestedViewScene,
        nestedViewScene.Doc(2), nestedAvatar);
    Check(nestedAvatar.MeshCopies.Single().BoneTargets.Values.Select(b => b.Path).SequenceEqual(new[] { "Left/Shared", "Right/Shared" }) &&
          nestedScene.Doc(101).Root["m_Father"].FileID == 901,
        "Selected nested skinned renderer resolves serialized bones without altering its source parent");

    string repeated = asset("Assets/RepeatedSkins.prefab", "74747474747474747474747474747480",
        string.Concat(new[] { 10, 20 }.Select(id => $"--- !u!1001 &{id}\nPrefabInstance:\n  m_SourcePrefab: {{fileID: 100100000, guid: {accessoryPackage.InputPrefab.Guid}}}\n  m_Modification:\n    m_TransformParent: {{fileID: 0}}\n")));
    using var repeatedPackage = UnityPackage.Open(repeated);
    using var repeatedView = (UnityPackage)typeof(UnityPackage).Assembly.GetType("VrmToResonitePackage.Unity.UnityPrefabInstances")!
        .GetMethod("CreateView")!.Invoke(null, new object[] { repeatedPackage, repeatedPackage.InputPrefab.Guid, null })!;
    var repeatedScene = repeatedView.ReadScene(repeatedView.InputPrefab);
    var repeatedAvatar = new VrchatAvatar { FbxGuid = guid };
    foreach (var instance in repeatedScene.Documents.Values.Where(d => d.ClassId == 1001))
    {
        string owner = instance.Root["m_SourcePrefab"].Guid;
        var ownedScene = repeatedView.ReadScene(repeatedView.ByGuid(owner));
        VrchatAvatarParser.CollectAuthoredMeshCopy(repeatedView, owner, ownedScene, ownedScene.Doc(2), repeatedAvatar);
    }
    Check(repeatedAvatar.MeshCopies.Count == 2 && repeatedAvatar.MeshCopies.Select(c => c.FbxGuid).Distinct().Count() == 2 &&
          repeatedAvatar.MeshCopies.All(c => c.BoneTargets.Values.All(b => b.FbxGuid == c.FbxGuid)),
        "Repeated unpacked skins bind local bones to their owning model instance");
}

static void CheckDescriptorWrapper(Func<string, string, string, string> asset, string regularCopy, string modelGuid)
{
    const string nestedGuid = "51515151515151515151515151515151";
    string nested = File.ReadAllText(regularCopy);
    asset("Assets/WrapperGeometry.prefab", nestedGuid, nested[..nested.IndexOf("--- !u!114 &34", StringComparison.Ordinal)]);
    string wrapper = $$"""
--- !u!1 &1
GameObject:
  m_Name: WrapperAvatar
  m_Component:
  - component: {fileID: 2}
  - component: {fileID: 3}
--- !u!4 &2
Transform:
  m_GameObject: {fileID: 1}
  m_Father: {fileID: 0}
--- !u!114 &3
MonoBehaviour:
  m_GameObject: {fileID: 1}
  m_Script: {fileID: 11500000, guid: 67cc4cb7839cd3741b63733d5adf0442}
--- !u!1001 &4
PrefabInstance:
  m_SourcePrefab: {fileID: 100100000, guid: {{nestedGuid}}}
  m_Modification:
    m_TransformParent: {fileID: 2}
    m_Modifications: []
""";
    string input = asset("Assets/DescriptorWrapper.prefab", "52525252525252525252525252525252", wrapper);
    CheckRootAnimatorModels(asset, wrapper);
    using (var package = UnityPackage.Open(input))
    {
        Check(VrchatAvatarParser.ListAvatars(package).Single().Name == "WrapperAvatar",
            "Descriptor wrapper remains a single candidate with its authored name");
        var parsed = VrchatAvatarParser.Parse(package);
        Check(parsed.FbxGuid == modelGuid && parsed.MeshCopies.Single().Name == "Body_Base" &&
              parsed.PrefabGameObjectNames.Contains("Body_Base"),
            "Named descriptor wrapper imports nested authored geometry and retains its renderer");
        Check(parsed.UninstantiatedFbxGuids.Contains(modelGuid),
            "Unpacked body model is used only as a renderer/skeleton template");
    }
    File.WriteAllText(input, wrapper.Replace(nestedGuid, modelGuid));
    using (var package = UnityPackage.Open(input))
    {
        var parsed = VrchatAvatarParser.Parse(package);
        Check(parsed.FbxGuid == modelGuid,
            "Named descriptor wrapper also imports a direct nested FBX instance");
        Check(!parsed.UninstantiatedFbxGuids.Contains(modelGuid),
            "A real nested FBX instance retains its imported renderers");
    }
    const string accessoryGuid = "53535353535353535353535353535353";
    string accessory = asset("Assets/WrapperBadge.fbx", accessoryGuid, "");
    File.AppendAllText(accessory + ".meta", "ModelImporter:\n  internalIDToNameTable:\n  - first:\n      43: 4300000\n    second: Badge\n");
    foreach (bool skinned in new[] { false, true })
    {
        string local = $$"""

--- !u!1 &10
GameObject:
  m_Name: Badge
--- !u!4 &11
Transform:
  m_GameObject: {fileID: 10}
  m_Father: {fileID: 2}
--- !u!{{(skinned ? 137 : 23)}} &12
{{(skinned ? "SkinnedMeshRenderer" : "MeshRenderer")}}:
  m_GameObject: {fileID: 10}
  m_Mesh: {fileID: 4300000, guid: {{accessoryGuid}}}
--- !u!33 &13
MeshFilter:
  m_GameObject: {fileID: 10}
  m_Mesh: {fileID: 4300000, guid: {{accessoryGuid}}}
""";
        File.WriteAllText(input, wrapper.Replace("m_Father: {fileID: 0}", "m_Father: {fileID: 0}\n  m_Children:\n  - {fileID: 11}") + local);
        using var package = UnityPackage.Open(input);
        var mixed = VrchatAvatarParser.Parse(package);
        Check(mixed.FbxGuid == modelGuid && mixed.AdditionalFbxs.Single().Guid == accessoryGuid &&
              mixed.MeshCopies.Any(copy => copy.Name == "Body_Base") && mixed.MeshCopies.Any(copy => copy.Name == "Badge"),
            "Descriptor wrapper imports nested body alongside a local " + (skinned ? "skinned" : "static") + " accessory");
    }
    File.WriteAllText(input, wrapper.Replace("m_Modifications: []", $$"""
m_Modifications:
    - target: {fileID: 2, guid: {{nestedGuid}}}
      propertyPath: m_Enabled
      value: 0
    - target: {fileID: 31, guid: {{nestedGuid}}}
      propertyPath: m_LocalPosition.x
      value: 9
"""));
    using (var package = UnityPackage.Open(input))
    {
        var copy = VrchatAvatarParser.Parse(package).MeshCopies.Single();
        Check(!copy.Enabled && copy.Transform.LocalPosition.X == 9,
            "Descriptor wrapper applies its overrides to nested geometry");
    }

    string Instance(long id, string guid, int parent, int x, bool disabled = false) => $$"""

--- !u!1001 &{{id}}
PrefabInstance:
  m_SourcePrefab: {fileID: 100100000, guid: {{guid}}}
  m_Modification:
    m_TransformParent: {fileID: {{parent}}}
    m_Modifications:
    - target: {fileID: -8679921383154817045, guid: {{guid}}}
      propertyPath: m_LocalPosition.x
      value: {{x}}
    - target: {fileID: 2, guid: {{guid}}}
      propertyPath: m_Enabled
      value: {{(disabled ? 0 : 1)}}
""";
    string rootOnly = wrapper[..wrapper.IndexOf("--- !u!1001", StringComparison.Ordinal)];
    File.WriteAllText(input, rootOnly.Replace("m_Father: {fileID: 0}", "m_Father: {fileID: 0}\n  m_Children:\n  - {fileID: 11}\n  - {fileID: 21}") + $$"""
--- !u!1 &10
GameObject:
  m_Name: Hidden
  m_TagString: EditorOnly
--- !u!4 &11
Transform:
  m_GameObject: {fileID: 10}
  m_Father: {fileID: 2}
--- !u!1 &20
GameObject:
  m_Name: Body_Base
  m_Component:
  - component: {fileID: 21}
  - component: {fileID: 22}
--- !u!4 &21
Transform:
  m_GameObject: {fileID: 20}
  m_Father: {fileID: 2}
--- !u!137 &22
SkinnedMeshRenderer:
  m_GameObject: {fileID: 20}
  m_Mesh: {fileID: -1079801745714767569, guid: {{modelGuid}}}

""" + Instance(4, modelGuid, 11, 1));
    using (var package = UnityPackage.Open(input))
    {
        using var view = (UnityPackage)typeof(UnityPackage).Assembly.GetType("VrmToResonitePackage.Unity.UnityPrefabInstances")!
            .GetMethod("CreateView")!.Invoke(null, new object[] { package, package.InputPrefab.Guid, null })!;
        var scene = view.ReadScene(view.InputPrefab);
        Check(scene.RendererMesh(scene.Doc(22)).Guid != scene.Doc(4).Root["m_SourcePrefab"].Guid,
            "Authored mesh templates have independent identities from excluded model instances");
        var parsed = VrchatAvatarParser.Parse(package);
        Check(parsed.MeshCopies.Single().Name == "Body_Base" &&
              !parsed.EditorOnlyFbxGuids.Contains(parsed.MeshCopies.Single().FbxGuid),
            "Visible authored geometry survives an EditorOnly instance of the same model");
    }
    foreach (string geometry in new[] { modelGuid, nestedGuid })
    {
        File.WriteAllText(input, rootOnly + Instance(4, geometry, 2, 1) + Instance(5, geometry, 2, 3, true));
        using var package = UnityPackage.Open(input);
        var originalScene = package.ReadScene(package.InputPrefab);
        var parsed = VrchatAvatarParser.Parse(package);
        Check(parsed.FbxGuid == modelGuid && parsed.AdditionalFbxs.Count == 1 &&
              parsed.AdditionalFbxs[0].Guid != modelGuid && parsed.AdditionalFbxs[0].Path == parsed.FbxPath &&
              parsed.FbxLocalPosition.X == 1 && parsed.AdditionalFbxs[0].LocalPosition.X == 3,
            "Repeated " + geometry + " preserves both model occurrences and their placements");
        if (geometry == nestedGuid)
            Check(parsed.MeshCopies.Count == 2 && parsed.MeshCopies.Select(c => c.FbxGuid).Distinct().Count() == 2 &&
                  parsed.MeshCopies.Count(c => c.Enabled) == 1,
                "Repeated nested prefab retains independent renderer overrides and source identities");
        Check(parsed.UninstantiatedFbxGuids.Count == (geometry == nestedGuid ? 2 : 0),
            "Repeated model occurrences distinguish authored templates from real FBX instances");
        Check(ReferenceEquals(originalScene, package.ReadScene(package.InputPrefab)) &&
              originalScene.Doc(5).Root["m_SourcePrefab"].Guid == geometry &&
              VrchatAvatarParser.Parse(package).AdditionalFbxs.Single().Guid == parsed.AdditionalFbxs.Single().Guid,
            "Instance parsing leaves cached source scenes unchanged and uses stable identities on repeat parse");
    }

    string outside = Instance(5, nestedGuid, 0, 99, true);
    File.WriteAllText(input, wrapper + outside);
    using (var package = UnityPackage.Open(input))
    {
        var parsed = VrchatAvatarParser.Parse(package);
        Check(parsed.AdditionalFbxs.Count == 0 && parsed.MeshCopies.Single().Enabled &&
              parsed.FbxLocalPosition.X != 99,
            "Composed descriptor parsing excludes sibling instances outside the selected subtree");
    }
    const string sceneGuid = "54545454545454545454545454545454";
    asset("Assets/WrapperScene.unity", sceneGuid, rootOnly + Instance(4, modelGuid, 2, 7) + outside);
    using (var package = UnityPackage.Open(input))
    using (var sceneInput = (UnityPackage)typeof(UnityPackage).GetMethod("CreateView",
               System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
               .Invoke(package, new object[] { sceneGuid })!)
    {
        var parsed = VrchatAvatarParser.Parse(sceneInput);
        Check(parsed.FbxGuid == modelGuid && parsed.FbxLocalPosition.X == 7 && parsed.AdditionalFbxs.Count == 0,
            "Scene descriptor composition retains nested model placement and excludes sibling instances");
    }
}

static void CheckRootAnimatorModels(Func<string, string, string, string> asset, string wrapper)
{
    const string body = "52525252525252525252525252525260";
    const string clothing = "52525252525252525252525252525261";
    foreach (string guid in new[] { body, clothing })
    {
        string model = asset($"Assets/AnimatorModel{guid}.fbx", guid, "");
        File.AppendAllText(model + ".meta", "ModelImporter:\n  humanDescription:\n    human:\n    - boneName: Hips\n      humanName: Hips\n");
    }
    string Animator(long id, long owner, string guid) =>
        $"\n--- !u!95 &{id}\nAnimator:\n  m_GameObject: {{fileID: {owner}}}\n  m_Avatar: {{fileID: 9000000, guid: {guid}}}\n";
    string text = wrapper.Replace("51515151515151515151515151515151", body)
        .Replace("- component: {fileID: 3}", "- component: {fileID: 3}\n  - component: {fileID: 5}") + Animator(5, 1, body);
    string input = asset("Assets/RootAnimatorModels.prefab", "52525252525252525252525252525262", text);
    using (var package = UnityPackage.Open(input))
    {
        var parsed = VrchatAvatarParser.Parse(package);
        Check(parsed.FbxGuid == body && parsed.AdditionalFbxs.Count == 0,
            "Root Animator referencing an instantiated FBX does not import a duplicate skeleton");
    }
    text = text.Replace($"m_SourcePrefab: {{fileID: 100100000, guid: {body}}}",
        $"m_SourcePrefab: {{fileID: 100100000, guid: {clothing}}}")
        .Replace("m_Father: {fileID: 0}", "m_Father: {fileID: 0}\n  m_Children:\n  - {fileID: 11}") + $$"""

--- !u!1 &10
GameObject:
  m_Name: Body
  m_Component:
  - component: {fileID: 11}
  - component: {fileID: 12}
  - component: {fileID: 13}
--- !u!4 &11
Transform:
  m_GameObject: {fileID: 10}
  m_Father: {fileID: 2}
--- !u!137 &12
SkinnedMeshRenderer:
  m_GameObject: {fileID: 10}
  m_Mesh: {fileID: 4300000, guid: {{body}}}
""" + Animator(13, 10, clothing);
    File.WriteAllText(input, text);
    using (var package = UnityPackage.Open(input))
    {
        var parsed = VrchatAvatarParser.Parse(package);
        Check(parsed.FbxGuid == body && parsed.AdditionalFbxs.Single().Guid == clothing,
            "Composed unpacked body keeps the root Animator preference over nested humanoid clothing and descendant Animators");
    }
}

static void CheckFbxDefaultOccurrences()
{
    var avatar = new VrchatAvatar();
    foreach (string guid in new[] { "first", "second" })
        avatar.FbxBlendShapeDefaultWeights[new VrchatModelRendererReference(guid, "RootNode/Body")] = new float[] { 75, 25 };
    var explicitRenderer = new VrchatRendererMaterials { FbxGuid = "first", RendererGameObjectName = "Body", SourcePath = "RootNode/Body" };
    explicitRenderer.InitialBlendShapes.Add((0, 0));
    avatar.RendererMaterials.Add(explicitRenderer);
    typeof(VrchatAvatarParser).GetMethod("ApplyFbxDefaultBlendShapeWeights",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, new object[] { avatar });
    Check(avatar.RendererMaterials.Count == 2 &&
          avatar.RendererMaterials.Single(r => r.FbxGuid == "second").InitialBlendShapes.Contains((0, 75)),
        "Repeated model occurrences each retain their FBX default deformation");
    Check(explicitRenderer.InitialBlendShapes.Contains((0, 0)) && explicitRenderer.InitialBlendShapes.Contains((1, 25)),
        "Explicit zero overrides win while missing weights inherit FBX defaults");
    var copy = new VrchatRendererMaterials { FbxGuid = "first", RendererGameObjectName = "Body", SourcePath = "RootNode/Body" };
    avatar.RendererMaterials.Add(copy);
    avatar.FbxBlendShapeDefaultWeights[new VrchatModelRendererReference("second", "RootNode/Body")] = new float[] { 90, 10 };
    avatar.RendererMaterials.Single(r => r.FbxGuid == "second").InitialBlendShapes.Clear();
    typeof(VrchatAvatarParser).GetMethod("ApplyFbxDefaultBlendShapeWeights",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, new object[] { avatar });
    Check(copy.InitialBlendShapes.Contains((0, 75)) &&
          avatar.RendererMaterials.Single(r => r.FbxGuid == "second").InitialBlendShapes.Contains((0, 90)),
        "Every matching renderer inherits defaults without leaking weights across models");
}

static void CheckAnimatorBlink(Func<string, string, string, string> asset, string selected)
{
    const string controllerGuid = "aabbccddeeff00112233445566778899";
    const string clipGuid = "ffeeddccbbaa99887766554433221100";
    string blinkPath = asset("Assets/Blink.anim", clipGuid, """
--- !u!74 &7400000
AnimationClip:
  m_AnimationClipSettings:
    m_LoopTime: 1
  m_FloatCurves:
  - curve:
      m_Curve:
      - value: 0
      - value: 100
      - value: 0
    attribute: blendShape.blink
    path: Face/Body
    classID: 137
""");
    string controller = $$"""
--- !u!91 &91
AnimatorController:
  m_AnimatorParameters:
  - m_Name: BlinkEnabled
    m_Type: 4
    m_DefaultBool: 0
  - m_Name: ForceDisable
    m_Type: 4
    m_DefaultBool: 0
  m_AnimatorLayers:
  - m_StateMachine: {fileID: 10}
  - m_StateMachine: {fileID: 20}
    m_DefaultWeight: 0
  - m_StateMachine: {fileID: 30}
    m_DefaultWeight: 1
--- !u!1107 &10
AnimatorStateMachine:
  m_DefaultState: {fileID: 0}
--- !u!1107 &20
AnimatorStateMachine:
  m_DefaultState: {fileID: -21}
--- !u!1102 &-21
AnimatorState:
  m_StateMachineBehaviours:
  - {fileID: -22}
--- !u!114 &-22
MonoBehaviour:
  m_Enabled: 1
  m_Script: {fileID: -706344726, guid: 67cc4cb7839cd3741b63733d5adf0442}
  parameters:
  - type: 0
    name: BlinkEnabled
    value: 1
--- !u!1107 &30
AnimatorStateMachine:
  m_DefaultState: {fileID: -31}
--- !u!1102 &-31
AnimatorState:
  m_Transitions:
  - {fileID: -32}
--- !u!1101 &-32
AnimatorStateTransition:
  m_HasExitTime: 0
  m_DstState: {fileID: -33}
  m_Conditions:
  - m_ConditionMode: 1
    m_ConditionEvent: BlinkEnabled
  - m_ConditionMode: 2
    m_ConditionEvent: ForceDisable
--- !u!1102 &-33
AnimatorState:
  m_Motion: {fileID: 7400000, guid: {{clipGuid}}}
""";
    var descriptor = UnityYaml.ParseFlatDocument($"baseAnimationLayers:\n- type: 5\n  animatorController: {{guid: {controllerGuid}}}\n");
    VrchatAvatar Read(string yaml)
    {
        asset("Assets/Blink.controller", controllerGuid, yaml);
        using var package = UnityPackage.Open(selected);
        var avatar = new VrchatAvatar();
        VrchatAnimatorFaceParser.Apply(package, descriptor, avatar);
        return avatar;
    }
    string anyStateDisabled = controller.Replace("m_DefaultBool: 0", "m_DefaultBool: 1")
        .Replace("m_DefaultState: {fileID: -31}", "m_DefaultState: {fileID: -33}\n  m_AnyStateTransitions:\n  - {fileID: -34}")
        + "\n--- !u!1101 &-34\nAnimatorStateTransition:\n  m_HasExitTime: 0\n  m_DstState: {fileID: -31}\n  m_Conditions:\n  - m_ConditionMode: 1\n    m_ConditionEvent: ForceDisable\n";
    string nestedAnyState = anyStateDisabled.Replace("m_DefaultState: {fileID: -33}\n  m_AnyStateTransitions:", "m_EntryTransitions:\n  - {fileID: -41}\n--- !u!1109 &-41\nAnimatorTransition:\n  m_Conditions: []\n  m_DstStateMachine: {fileID: -40}\n--- !u!1107 &-40\nAnimatorStateMachine:\n  m_DefaultState: {fileID: -33}\n  m_AnyStateTransitions:");
    Check(Read(nestedAnyState).Blink == null, "Active nested machine honors its Any State disable");
    string inactiveSibling = controller.Replace("m_DefaultState: {fileID: -31}",
        "m_DefaultState: {fileID: -31}\n  m_ChildStateMachines:\n  - m_StateMachine: {fileID: -50}")
        + "\n--- !u!1107 &-50\nAnimatorStateMachine:\n  m_AnyStateTransitions:\n  - {fileID: -51}\n"
        + "--- !u!1101 &-51\nAnimatorStateTransition:\n  m_Conditions: []\n  m_HasExitTime: 0\n  m_DstState: {fileID: -31}\n";
    Check(Read(inactiveSibling).Blink?.BlendShapeName == "blink", "Inactive sibling Any State cannot disable blink");
    Check(Read(anyStateDisabled).Blink == null, "Any State disable takes precedence over default blink state");
    Check(Read(controller).Blink?.BlendShapeName == "blink", "Startup parameter driver enables Body blink across layers");
    var blinkModel = VrchatModelAdapter.ToAvatarModel(Read(controller));
    Check(blinkModel.MeshBindingPaths[blinkModel.Expressions.Single(e => e.Preset == "blink").Binds.Single().MeshIndex] == "Face/Body",
        "Animator blink retains its full renderer path through adaptation");
    string blinkClip = File.ReadAllText(blinkPath);
    foreach (string values in new[] { "      - value: 100", "      - value: 100\n      - value: 100", "      - value: 50\n      - value: 100\n      - value: 50" })
    {
        File.WriteAllText(blinkPath, blinkClip.Replace("      - value: 0\n      - value: 100\n      - value: 0", values));
        Check(Read(controller).Blink == null, "A looping closed-eye or partial-open pose cannot infer automatic blink");
    }
    File.WriteAllText(blinkPath, blinkClip);
    File.WriteAllText(blinkPath, blinkClip + "\n  - curve:\n      m_Curve:\n      - value: 0\n      - value: 0\n    attribute: blendShape.Smile\n    path: Face/Body\n    classID: 137\n");
    Check(Read(controller).Blink == null,
        "Blink with an additional neutral Smile requirement cannot become a single-shape driver");
    File.WriteAllText(blinkPath, blinkClip);
    File.WriteAllText(blinkPath, blinkClip.Replace("path: Face/Body", "path:"));
    var rootBlink = VrchatModelAdapter.ToAvatarModel(Read(controller));
    Check(rootBlink.MeshBindingPaths[rootBlink.Expressions.Single(e => e.Preset == "blink").Binds.Single().MeshIndex] == "",
        "Empty Animator curve path preserves the root blink through adaptation");
    File.WriteAllText(blinkPath, blinkClip);
    Check(Read(controller.Replace("m_DefaultBool: 0", "m_DefaultBool: 1")).Blink == null,
        "Explicit blink disable is respected");
    Check(Read(controller.Replace("m_HasExitTime: 0", "m_HasExitTime: 1")).Blink == null,
        "Timed transitions are not treated as startup blink settings");
    string timedExit = controller.Replace("m_DefaultState: {fileID: -31}", "m_DefaultState: {fileID: -33}")
        .Replace("  m_Motion: {fileID: 7400000, guid: " + clipGuid + "}",
            "  m_Motion: {fileID: 7400000, guid: " + clipGuid + "}\n  m_Transitions:\n  - {fileID: -34}")
        + "\n--- !u!1101 &-34\nAnimatorStateTransition:\n  m_HasExitTime: 1\n  m_DstState: {fileID: -35}\n  m_Conditions: []\n"
        + "--- !u!1102 &-35\nAnimatorState:\n  m_Motion: {fileID: 0}\n";
    Check(Read(timedExit).Blink == null, "Timed exit from blink cannot become a permanent blink binding");
    Check(Read(timedExit.Replace("m_DstState: {fileID: -35}", "m_IsExit: 1")).Blink == null,
        "Timed exit from the state machine also makes blink indeterminate");
    string immediateExit = timedExit.Replace("m_DstState: {fileID: -35}", "m_IsExit: 1")
        .Replace("m_HasExitTime: 1", "m_HasExitTime: 0")
        .Replace("m_DefaultState: {fileID: -33}", "m_EntryTransitions:\n  - {fileID: -41}\n--- !u!1109 &-41\nAnimatorTransition:\n  m_Conditions: []\n  m_DstStateMachine: {fileID: -40}\n--- !u!1107 &-40\nAnimatorStateMachine:\n  m_DefaultState: {fileID: -33}");
    Check(Read(immediateExit).Blink == null, "Unconditional nested state machine Exit cannot become permanent blink");
    Check(Read(timedExit.Replace("m_HasExitTime: 1", "m_HasExitTime: 1\n  m_Mute: 1")).Blink?.BlendShapeName == "blink",
        "Muted timed exit does not suppress a stable blink binding");
    Check(Read(timedExit.Replace("  m_Conditions: []", "  m_Conditions:\n  - m_ConditionMode: 1\n    m_ConditionEvent: ForceDisable")).Blink?.BlendShapeName == "blink",
        "Timed exit with an unmet condition does not suppress a stable blink binding");
    Check(Read(controller.Replace("    value: 1", "    value: 0")).Blink == null,
        "Inactive blink animation is not imported as an always-on driver");
    string soloGraph = $$"""
--- !u!91 &91
AnimatorController:
  m_AnimatorParameters:
  - m_Name: Disabled
    m_Type: 4
    m_DefaultBool: 0
  m_AnimatorLayers:
  - m_StateMachine: {fileID: 10}
--- !u!1107 &10
AnimatorStateMachine:
  m_DefaultState: {fileID: 11}
--- !u!1102 &11
AnimatorState:
  m_Transitions:
  - {fileID: 20}
  - {fileID: 21}
--- !u!1101 &20
AnimatorStateTransition:
  m_DstState: {fileID: 12}
  m_Conditions: []
--- !u!1101 &21
AnimatorStateTransition:
  m_Solo: 1
  m_DstState: {fileID: 13}
  m_Conditions: []
--- !u!1102 &12
AnimatorState:
  m_Motion: {fileID: 7400000, guid: {{clipGuid}}}
--- !u!1102 &13
AnimatorState:
  m_Motion: {fileID: 0}
""";
    const string refs = "  m_Transitions:\n  - {fileID: 20}\n  - {fileID: 21}";
    foreach (string kind in new[] { "State", "Entry", "AnyState" })
    {
        string graph = kind == "State" ? soloGraph : soloGraph.Replace(refs, "")
            .Replace("  m_DefaultState: {fileID: 11}", "  m_DefaultState: {fileID: 11}\n" +
                refs.Replace("m_Transitions", kind == "Entry" ? "m_EntryTransitions" : "m_AnyStateTransitions"));
        Check(Read(graph).Blink == null, kind + " Solo transition suppresses an earlier non-solo blink transition");
        if (kind != "AnyState") // Any State is reevaluated after entry and can then take its other transition.
            Check(Read(graph.Replace("  m_DstState: {fileID: 12}", "  m_Solo: 1\n  m_DstState: {fileID: 12}")).Blink?.BlendShapeName == "blink",
                kind + " multiple Solo transitions preserve their serialized priority");
        Check(Read(graph.Replace("m_Solo: 1", "m_Solo: 1\n  m_Mute: 1")).Blink?.BlendShapeName == "blink",
            kind + " muted Solo transition does not suppress the non-solo blink transition");
        Check(Read(graph.Replace("m_Solo: 1", "m_Solo: 1\n  m_Mute: 0")
            .Replace("m_DstState: {fileID: 13}\n  m_Conditions: []",
                "m_DstState: {fileID: 13}\n  m_Conditions:\n  - m_ConditionEvent: Disabled\n    m_ConditionMode: 1")).Blink == null,
            kind + " Solo suppression applies even when the solo condition is false");
    }
    string independent = soloGraph.Replace("  - {fileID: 21}", "")
        .Replace("  m_DefaultState: {fileID: 11}", "  m_DefaultState: {fileID: 11}\n  m_AnyStateTransitions:\n  - {fileID: 21}")
        .Replace("m_DstState: {fileID: 13}\n  m_Conditions: []",
            "m_DstState: {fileID: 13}\n  m_Conditions:\n  - m_ConditionEvent: Disabled\n    m_ConditionMode: 1");
    Check(Read(independent).Blink?.BlendShapeName == "blink", "Solo Any State transition does not suppress a separate state transition list");
    asset("Assets/Blink.anim", clipGuid, """
--- !u!74 &7400000
AnimationClip:
  m_AnimationClipSettings:
    m_LoopTime: 1
  m_FloatCurves:
  - curve:
      m_Curve:
      - value: 0
      - value: 25
    attribute: blendShape.blink
    path: Face/Body
    classID: 137
""");
    Check(Read(controller).Blink == null, "Partial-weight Animator blink cannot become a full-weight blink driver");
    string clipPath = asset("Assets/Blink.anim", clipGuid, File.ReadAllText(Path.Combine(Path.GetDirectoryName(selected)!, "Blink.anim")).Replace("value: 25", "value: 100"));
    Check(Read(controller.Replace("m_DefaultWeight: 1", "m_DefaultWeight: 0.5")).Blink == null,
        "Partial Animator layer weight cannot emit a full-weight blink");
}

static VrchatAvatar ReadFilter(string path)
{
    using UnityPackage package = UnityPackage.Open(path);
    var avatar = new VrchatAvatar();
    typeof(VrchatAvatarParser).GetMethod("CollectPrefabVisibility",
        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static,
        new[] { typeof(UnityPackage), typeof(string), typeof(VrchatAvatar) })!
        .Invoke(null, new object[] { package, package.InputPrefab.Guid, avatar });
    return avatar;
}

static void CheckCapsuleEndpoints()
{
    var avatar = new VrchatAvatar();
    var bone = new VrchatPhysBone { RootBoneName = "Fixture" };
    avatar.PhysBones.Add(bone);
    var capsule = new VrchatPhysBoneCollider { AttachBoneName = "Fixture", Radius = .25f };
    bone.Colliders.Add(capsule);
    var up = System.Numerics.Vector3.UnitY;
    capsule.SetCapsule(up, up, 1.5f);
    Check(capsule.Offset == up * .5f && capsule.Tail == up * 1.5f, "Capsule exposes both public endpoints");
    capsule.Tail = up * 2;
    var edited = VrchatModelAdapter.ToAvatarModel(avatar).SpringColliders.Single();
    Check(edited.Offset == up * 1.25f && edited.CapsuleDirection == up && edited.CapsuleHeight == 2f,
        "Endpoint edits reach capsule conversion");
    capsule.SetCapsule(up, up, .375f);
    capsule.Offset = up;
    var shortCapsule = VrchatModelAdapter.ToAvatarModel(avatar).SpringColliders.Single();
    Check(capsule.Tail == null && shortCapsule.Offset == up && shortCapsule.CapsuleDirection == up && shortCapsule.CapsuleHeight == .375f,
        "Short capsules retain their authored height");
}

static void CheckSceneInput(string path)
{
    const long controllerId = 9223372036854775806;
    var input = new ResoPon.Contracts.AvatarInput
    {
        Nodes = [Node("Live", -1), Node("Face", 0), Node("Face", 0)],
        HumanBones = [new() { Name = "LeftThumbProximal", Node = 1 }],
        Renderers = [new() { Node = 2, Bones = [1, -1], Mesh = 0, Materials = [], Weights = [25], Skinned = true }],
        Descriptor = new()
        {
            ViewPosition = [0, 1.5f, 0], LipSync = 3, VisemeNode = 2, Visemes = ["sil"],
            Fx = [new() { Guid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", FileId = controllerId }]
        },
        Physics = new()
        {
            Bones = [new()
            {
                Owner = 0, Root = 2, Enabled = true, Radius = .04f, IgnoreTransforms = [1, 1], Colliders = [0, 0],
                RadiusCurve = [], EndpointPosition = [0, 0, 0], LimitRotation = [0, 0, 0], KeyedCurves = []
            }],
            Colliders = [new()
            {
                Owner = 1, Enabled = true, Radius = .1f, Position = [0, .1f, 0], Rotation = [0, 0, 0, 1]
            }]
        }
    };
    input.Nodes[2].Active = false;
    var options = new System.Text.Json.JsonSerializerOptions { IncludeFields = true };
    var json = System.Text.Json.JsonSerializer.SerializeToNode(input, options).AsObject();
    File.WriteAllText(path, json.ToJsonString());
    var actual = EditorAvatar.Read(path);

    Check(actual.Nodes[0].Name == "Live" && actual.Nodes[2].Parent == 0 && !actual.Nodes[2].Active &&
        actual.Descriptor.VisemeNode == 2 && actual.Descriptor.Fx.Single().FileId == controllerId &&
        actual.Renderers[0].Bones.SequenceEqual(new[] { 1, -1 }),
        "Editor input preserves inactive siblings, bone identity and 64-bit controller IDs without a prefab");
    var channels = new Dictionary<int, string[]> { [1] = ["Close"], [2] = ["sil"] };
    ExpectInvalid(() => EditorAvatar.Parse(actual, Path.GetDirectoryName(path), channels));
    actual.Descriptor.Fx.Clear();
    var face = EditorAvatar.Parse(actual, Path.GetDirectoryName(path), channels);
    var model = VrchatModelAdapter.ToAvatarModel(face);
    var spring = model.SpringChains.Single();
    Check(spring.RootNodes.Single() == 2 && spring.ComponentOwnerNode == 0 &&
        spring.ExcludedRootNodes.Single() == 1 && spring.HitRadius == .04f &&
        spring.ColliderIndices.Single() == 0 && model.SpringColliders.Single().NodeIndex == 1,
        "Editor PhysBone owner, root, exclusions and shared colliders retain their node identities");
    Check(model.HumanBones["leftThumbMetacarpal"] == 1 && face.Visemes.Single().BlendShapeName == "sil" &&
        model.MeshToNodes[model.Expressions.Single().Binds.Single().MeshIndex].Single() == 2,
        "Descriptor binds the selected renderer among same-name siblings");

    actual.Descriptor.EyelidNode = 1;
    actual.Descriptor.LipSync = 0;
    var withoutTracking = EditorAvatar.Parse(actual, Path.GetDirectoryName(path), channels);
    Check(withoutTracking.ExpressionFaceTarget?.NodeIndex == 1 && withoutTracking.EyelidRendererPath == null &&
        withoutTracking.Blink == null, "Eyelid expression mesh survives disabled eye tracking without enabling blinks");
    actual.Descriptor.LipSync = 3;
    actual.Descriptor.EnableEyeLook = true;
    actual.Descriptor.BlinkIndex = 0;
    actual.Descriptor.LeftEye = 2;
    actual.HumanBones.Add(new() { Name = "LeftEye", Node = 1 });
    face = EditorAvatar.Parse(actual, Path.GetDirectoryName(path), channels);
    model = VrchatModelAdapter.ToAvatarModel(face);
    Check(model.HumanBones["leftEye"] == 2 && face.ViewPosition == new System.Numerics.Vector3(0, 1.5f, 0),
        "Descriptor eye overrides the humanoid mapping and preserves the view offset");
    var blink = model.Expressions.Single(e => e.Preset == "blink").Binds.Single();
    Check(model.MeshToNodes[blink.MeshIndex].Single() == 1 &&
        model.MeshToNodes[model.ExpressionFaceMeshIndex].Single() == 2 &&
        face.DescriptorFaceChannels["Face"].Contains("sil") && face.DescriptorFaceChannels["Face"].Contains("Close"),
        "Descriptor separates eyelids and visemes on same-name siblings");

    const string guid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    const string clipGuid = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    var folder = Path.GetDirectoryName(path);
    File.WriteAllText(Path.Combine(folder, guid + ".controller"), $$"""
        --- !u!91 &91
        AnimatorController:
          m_AnimatorLayers:
          - m_StateMachine: {fileID: 100}
        --- !u!1107 &100
        AnimatorStateMachine:
          m_DefaultState: {fileID: 101}
        --- !u!1102 &101
        AnimatorState:
          m_Motion: {fileID: 7400000, guid: {{clipGuid}}}
        """);
    File.WriteAllText(Path.Combine(folder, clipGuid + ".anim"), """
        --- !u!74 &7400000
        AnimationClip:
          m_FloatCurves:
          - curve:
              m_Curve:
              - time: 0
                value: 50
            attribute: blendShape.Smile
            path: Face
            classID: 137
          - curve:
              m_Curve:
              - time: 0
                value: 75
            attribute: blendShape.vrc.v_sil
            path: Face
            classID: 137
        """);
    actual.Descriptor.Fx.Add(new() { Guid = guid, FileId = 91 });
    actual.Descriptor.Animations.Add(new() { Guid = guid, Path = "Assets/Base.controller" });
    actual.Descriptor.Animations.Add(new() { Guid = clipGuid, Path = "Assets/Base.anim" });
    face = EditorAvatar.Parse(actual, folder, channels);
    model = VrchatModelAdapter.ToAvatarModel(face);
    Check(model.FxExpressions.Clips.Single().Curves.Single().Binding.Shape == "Smile" &&
        model.BaseExpressionInitialValues.Count == 1 && model.BaseExpressionInitialValues[new("Face", "Smile")] == .5f,
        "Editor FX defaults exclude curves outside imported expressions");

    json["Nodes"][2]["Parent"] = 2;
    File.WriteAllText(path, json.ToJsonString());
    ExpectInvalid(() => EditorAvatar.Read(path));
    json["Nodes"][2]["Parent"] = 0;
    json["Physics"]["Bones"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject());
    File.WriteAllText(path, json.ToJsonString());
    ExpectInvalid(() => EditorAvatar.Read(path));
    json["Physics"]["Bones"] = new System.Text.Json.Nodes.JsonArray();
    json.Remove("Descriptor");
    File.WriteAllText(path, json.ToJsonString());
    ExpectInvalid(() => EditorAvatar.Read(path));
    json["Version"] = 1;
    File.WriteAllText(path, json.ToJsonString());
    try { EditorAvatar.Read(path); }
    catch (System.Text.Json.JsonException) { return; }
    throw new Exception("Expected rejection of a versioned Unity input");

    static ResoPon.Contracts.AvatarNode Node(string name, int parent) => new()
    {
        Name = name, Parent = parent, Active = true, Position = [0, 0, 0], Rotation = [0, 0, 0, 1], Scale = [1, 1, 1]
    };
}

static void CheckUnityChanMainTexture()
{
    static YamlDocument Material(string fields) => UnityYaml.ParseDocuments(
        "--- !u!21 &1\nMaterial:\n  m_SavedProperties:\n" + fields).Single();
    const string version = "    m_Floats:\n    - _utsVersion: 2.075\n";
    const string textures = "    m_TexEnvs:\n";
    const string hidden = "    - _BaseMap:\n        m_Texture: {fileID: 2800000, guid: hidden}\n";
    const string main = "    - _MainTex:\n        m_Texture: {fileID: 2800000, guid: main}\n" +
        "        m_Scale: {x: 2, y: 3}\n        m_Offset: {x: 0.25, y: 0.5}\n";
    var parent = ShaderPropertyFallbackConverter.Parse(Material(version + textures + hidden + main));
    var child = ShaderPropertyFallbackConverter.Parse(Material(textures + hidden), parent);
    Check(parent.MainTexGuid == "main" && child.MainTexGuid == "main" &&
        child.MainTexScale == new System.Numerics.Vector2(2, 3) &&
        child.MainTexOffset == new System.Numerics.Vector2(0.25f, 0.5f),
        "UTS2 variants inherit the sampled main texture and its UV transform");
    var cleared = ShaderPropertyFallbackConverter.Parse(Material(textures + hidden +
        "    - _MainTex:\n        m_Texture: {fileID: 0}\n"), parent);
    Check(cleared.MainTexGuid == null, "Clearing UTS2 _MainTex ignores the populated hidden _BaseMap");
    var byName = ShaderPropertyFallbackConverter.Parse(Material(textures + hidden + main),
        shaderSource: "/*\nShader \"Example/Unused\"\n*/\nShader\t\"UnityChanToonShader/Example\" {}");
    var otherShader = ShaderPropertyFallbackConverter.Parse(Material(version + textures + hidden + main),
        shaderSource: "Shader \"Example/Other\" {}");
    Check(byName.MainTexGuid == "main" && otherShader.MainTexGuid == "hidden",
        "A supplied shader declaration takes precedence over saved UTS2 properties");
    const string legacy = "    m_Floats:\n    - _Mode: 0\n    - _SrcBlend: 1\n    - _DstBlend: 0\n    - _ZWrite: 1\n";
    var cheek = UnityYaml.ParseDocuments("--- !u!21 &1\nMaterial:\n" +
        "  m_Shader: {fileID: 4800000, guid: 97b7edb5fc0f5744c9b264c2224a0b1e}\n" +
        "  m_SavedProperties:\n" + legacy + "    - _lilToonVersion: 44\n").Single();
    Check(!LilToonConverter.IsLilToon(cheek), "External UTS2 shader identity overrides a stale lilToon marker");
    var external = ShaderPropertyFallbackConverter.Parse(cheek);
    var inherited = ShaderPropertyFallbackConverter.Parse(Material(legacy), external);
    Check(new[] { external, inherited }.All(m => m.AlphaMode == "transparent" && m.RenderQueue == 3000 && !m.ZWrite),
        "External UTS2 transparent color pass and variants override unused Standard properties");
    const string bundled = "Shader \"UnityChanToonShader/NoOutline/ToonColor_DoubleShadeWithFeather_Transparent\" { " +
        "SubShader { Tags { \"Queue\"=\"Transparent+12\" } Pass { ZWrite On ColorMask 0 } " +
        "Pass { Tags { \"LightMode\"=\"ForwardBase\" } Blend SrcAlpha OneMinusSrcAlpha ZWrite Off } } }";
    var local = ShaderPropertyFallbackConverter.Parse(Material(legacy), shaderSource: bundled);
    Check(local.AlphaMode == "transparent" && !local.ZWrite && local.RenderQueue == 3012,
        "Bundled UTS2 uses its color pass and declared queue");
    Check(ShaderPropertyFallbackConverter.Parse(cheek, shaderSource: "Shader \"Example/Opaque\" {}").AlphaMode == "opaque",
        "Bundled replacement shader takes precedence over the external UTS2 GUID");
}

static void Check(bool condition, string label)
{
    if (!condition) throw new Exception(label);
    Console.WriteLine("PASS: " + label);
}

static void ExpectInvalid(Action action)
{
    try { action(); }
    catch (InvalidDataException) { return; }
    throw new Exception("Expected InvalidDataException");
}

static string Avatar(string name) => $$"""
%YAML 1.1
--- !u!1 &1
GameObject:
  m_Name: {{name}}
--- !u!4 &2
Transform:
  m_GameObject: {fileID: 1}
  m_Father: {fileID: 0}
--- !u!114 &3
MonoBehaviour:
  m_GameObject: {fileID: 1}
  m_Script: {fileID: 11500000, guid: 67cc4cb7839cd3741b63733d5adf0442, type: 3}
""";

static string RendererPrefab(string modelGuid, string tag) => $$"""
%YAML 1.1
--- !u!1 &1
GameObject:
  m_Name: Body
  m_TagString: {{tag}}
  m_Component:
  - component: {fileID: 2}
--- !u!137 &2
SkinnedMeshRenderer:
  m_GameObject: {fileID: 1}
  m_Mesh: {fileID: 4300000, guid: {{modelGuid}}, type: 3}
""";
