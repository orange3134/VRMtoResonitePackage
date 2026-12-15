using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Elements.Assets;
using Elements.Core;
using FrooxEngine;
using FrooxEngine.Store;
using Renderite.Shared;
using SkyFrost.Base;
using VrmToResonitePackage;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;
using VrmToResonitePackage.Vrm;

internal static class TransparentMaterialChecks
{
    public static async Task Run(Slot parent, string temp)
    {
        await CheckVrm(parent, temp);
        await CheckEditorBindings(parent, temp);
        string folder = Path.Combine(temp, "TransparentFixtures");
        Directory.CreateDirectory(Path.Combine(folder, "Assets"));
        Directory.CreateDirectory(Path.Combine(folder, "ProjectSettings"));
        string prefab = Path.Combine(folder, "Assets/Test.prefab");
        const string modelGuid = "acf00000000000000000000000000001";
        File.WriteAllText(prefab, $$"""
            --- !u!1 &1
            GameObject:
              m_Name: Surface
            --- !u!4 &2
            Transform:
              m_GameObject: {fileID: 1}
              m_Father: {fileID: 0}
            --- !u!114 &3
            MonoBehaviour:
              m_GameObject: {fileID: 1}
              m_Script: {fileID: 11500000, guid: 67cc4cb7839cd3741b63733d5adf0442}
            --- !u!137 &4
            SkinnedMeshRenderer:
              m_GameObject: {fileID: 1}
              m_Mesh: {fileID: 4300000, guid: {{modelGuid}}}
              m_Materials:
              - {fileID: 0}
              - {fileID: 2100000, guid: {{GuidFor(4)}}}
              - {fileID: -21, guid: {{GuidFor(57)}}}
              - {fileID: 2100000, guid: {{GuidFor(57)}}}
              - {fileID: 999, guid: {{GuidFor(57)}}}
              - {fileID: -421}
              - {fileID: 422}
            --- !u!21 &-421
            Material:
              m_Name: PrefabChild
              m_Parent: {fileID: 422}
              m_ValidKeywords: [_METALLICGLOSSMAP]
              m_SavedProperties:
                m_TexEnvs:
                - _MetallicGlossMap:
                    m_Texture: {fileID: 428}
            --- !u!21 &422
            Material:
              m_Name: PrefabParent
              m_Shader: {fileID: 46, guid: 0000000000000000f000000000000000, type: 0}
              m_SavedProperties:
                m_Floats:
                - _GlossMapScale: 0.42
            --- !u!28 &428
            Texture2D:
              m_Width: 1
              m_Height: 1
              m_TextureFormat: 4
              _typelessdata: ff0000ff
            """);
        string model = Path.Combine(folder, "Assets/Body.fbx");
        File.WriteAllBytes(model, []);
        File.WriteAllText(model + ".meta", $"guid: {modelGuid}\nModelImporter:\n  internalIDToNameTable:\n  - first:\n      43: 4300000\n    second: Body\n");
        File.WriteAllText(prefab + ".meta", "guid: ffffffffffffffffffffffffffffffff\n");
        Material(1, "Duplicate", 10, 3005);
        Material(2, "Duplicate", 10, 3010);
        Material(3, "Inherited", null, null, 1);
        Material(4, "Opaque", 0, 2000);
        Material(5, "ExistingCutout", 0, 2450, alphaToMask: 1);
        Material(6, "Additive", 1, 3100);
        Material(7, "Unreferenced", 10, 3000);
        const int linearImage = 34, srgbImage = 35;
        SaveImage(linearImage, srgb: false);
        SaveImage(srgbImage, srgb: true);
        string sharedMain = Tex("_MainTex", linearImage);
        Sparse(8, "m_Shader: {fileID: 4800000, guid: 8cf5267d397b04846856f6d3d9561da0}",
            "    - _UseShadow: 1\n    - _Cutoff: 0.27", sharedMain);
        Sparse(9, "m_Shader: {fileID: 4800000, guid: 165365ab7100a044ca85fc8c33548a62}",
            "    - _UseShadow: 1");
        Sparse(10, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(9)}}}", "    - _SrcBlend: 2\n    - _DstBlend: 1");
        Sparse(11, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(10)}}}", "    - _DstBlend: 10");
        Sparse(12, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(8)}}}\n  m_CustomRenderQueue: 2901",
            "    - _DstBlend: 0");
        const string stale = "    - _lilToonVersion: 44\n    - _UseReflection: 1\n    - _Metallic: 1";
        Sparse(13, "m_Shader: {fileID: 4800000, guid: affc81f3d164d734d8f13053effb1c5c}", stale, sharedMain);
        Sparse(14, "m_Shader: {fileID: 4800000, guid: e765db0afa7ecfc44ade2e4e2491f65a}\n" +
            "  m_ValidKeywords:\n  - USE_SPECULAR\n  - USE_OCCLUSION_MAP\n  - USE_NORMAL_MAPS\n  - USE_MATCAP",
            stale + "\n    - _EmissionStrength: 0.5\n    - _MatcapStrength: 0.5\n    m_Ints:\n    - _EmissionUV: 1\n" +
            "    m_Colors:\n    - _EmissionColor: {r: 0.5, g: 0.5, b: 0.5, a: 1}",
            sharedMain + Tex("_MetallicMap", linearImage) + Tex("_GlossMap", srgbImage) + Tex("_OcclusionMap", srgbImage) +
            Tex("_BumpMap", linearImage) + Tex("_EmissionMap", linearImage) + Tex("_Matcap", linearImage) + Tex("_Ramp", linearImage));
        Sparse(15, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(13)}}}", stale);
        string shader = Path.Combine(folder, "Assets", "OldOutline.shader");
        File.WriteAllText(shader, "/* Shader \"Hidden/lilToonOutline\" used previously */\n// Current shader\n" +
            "Shader\n  \"Hidden/lilToonLiteCutout\" {}");
        File.WriteAllText(shader + ".meta", "guid: " + GuidFor(16) + "\n");
        Sparse(17, $"m_Shader: {{fileID: 4800000, guid: {GuidFor(16)}}}", "    - _OutlineWidth: 0.2");
        string customShader = $"m_Shader: {{fileID: 4800000, guid: {GuidFor(30)}}}";
        Sparse(18, customShader, stale + "\n    - _UseShadow: 1");
        Sparse(19, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(18)}}}\n  {customShader}", "    - _Metallic: 0.65");
        const string cutoutShader = "m_Shader: {fileID: 10751, guid: 0000000000000000f000000000000000}";
        Sparse(20, cutoutShader, stale, Tex("_MetallicGlossMap", srgbImage));
        Sparse(21, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(8)}}}\n  m_CustomRenderQueue: 2001",
            "    - _AlphaToMask: 0\n    - _OutlineEnableLighting: 0.25");
        Sparse(22, "m_Shader: {fileID: 4800000, guid: df12117ecd77c31469c224178886498e}", "    - _AlphaToMask: 1");
        Sparse(23, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(22)}}}", "    - _SrcBlend: 2\n    - _DstBlend: 0");
        Sparse(24, "m_Shader: {fileID: 4800000, guid: dce3f3e248acc7b4daeda00daf616b4d}", "    - _Cutoff: 0");
        const string multi = "m_Shader: {fileID: 4800000, guid: 9294844b15dca184d914a632279b24e1}";
        Sparse(25, multi + "\n  m_ValidKeywords:\n  - UNITY_UI_ALPHACLIP", "    - _AlphaToMask: 0");
        Sparse(26, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(25)}}}", "    - _Cutoff: 0.34");
        Sparse(27, multi, "    - _TransparentMode: 1");
        Sparse(28, multi + "\n  m_ValidKeywords: []", "    - _TransparentMode: 1");
        Sparse(29, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(9)}}}", "    - _DstBlend: 0\n    - _Cutoff: 0.18");
        Sparse(31, "m_Shader: {fileID: 4800000, guid: efa77a80ca0344749b4f19fdd5891cbe}", "    - _UseOutline: 0");
        Sparse(32, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(17)}}}", "    - _OutlineWidth: 0.3");
        Sparse(33, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(31)}}}", "    - _OutlineEnableLighting: 0\n    - _OutlineWidth: 0.03");
        const string specularShader = "m_Shader: {fileID: 45, guid: 0000000000000000f000000000000000}";
        Sparse(36, specularShader + "\n  m_ValidKeywords:\n  - _SPECGLOSSMAP", "    - _Mode: 0", Tex("_SpecGlossMap", srgbImage));
        Sparse(37, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(14)}}}", "    - _MatcapType: 1\n    - _EmissionStrength: 0");
        Sparse(38, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(37)}}}", "    - _MatcapType: 0\n    - _EmissionStrength: 1",
            "    - _EmissionMap:\n        m_Texture: {fileID: 0}\n");
        Sparse(39, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(14)}}}\n  m_ValidKeywords: []", "    - _BumpScale: 1");
        Sparse(40, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(38)}}}", "    - _MatcapStrength: 0.3",
            "    - _Matcap:\n        m_Texture: {fileID: 0}\n");
        string bandsPath = Path.Combine(folder, "Assets", "Bands.png");
        var bands = new Bitmap2D(1, 4, TextureFormat.RGBA32, false, ColorProfile.Linear);
        for (int row = 0; row < 4; row++)
            bands.SetPixel(0, row, new color(0, row / 3f, 0, 1f - row / 3f));
        Check(bands.Save(bandsPath), "vertical reflection mask saved");
        File.WriteAllText(bandsPath + ".meta", $"guid: {GuidFor(41)}\nTextureImporter:\n  mipmaps:\n    sRGBTexture: 0\n" +
            "  textureSettings:\n    filterMode: 1\n    wrapU: 1\n    wrapV: 1\n");
        Sparse(42, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(14)}}}", "    - _MetallicMapChannel: 1",
            Tex("_MainTex", 41) + Tex("_MetallicMap", 41) + "        m_Offset: {x: 0, y: 0.25}\n" + Tex("_GlossMap", 41));
        string invalid = Path.Combine(folder, "Assets", "Unreadable.png");
        File.WriteAllBytes(invalid, [0]);
        File.WriteAllText(invalid + ".meta", $"guid: {GuidFor(43)}\n");
        Sparse(44, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(42)}}}", "    - _MetallicStrength: 1", Tex("_MetallicMap", 43));
        Sparse(45, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(42)}}}", "    - _MetallicMapChannel: 0",
            Tex("_MetallicMap", 41) + "        m_Offset: {x: 0, y: 3}\n");
        Sparse(46, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(42)}}}", "    - _GlossStrength: 1", Tex("_GlossMap", 43));
        Sparse(47, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(42)}}}", "    - _MetallicStrength: 1",
            sharedMain + Tex("_MetallicMap", 41) + "        m_Scale: {x: 1, y: 0}\n        m_Offset: {x: 0, y: 0.4}\n" +
            "    - _GlossMap:\n        m_Texture: {fileID: 0}\n");
        Sparse(48, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(42)}}}", "    - _MetallicStrength: 1", sharedMain);
        const string metallicShader = "m_Shader: {fileID: 46, guid: 0000000000000000f000000000000000}";
        const string mainUv = "        m_Scale: {x: 2, y: 0.5}\n        m_Offset: {x: 0.25, y: 0.125}\n";
        Sparse(49, metallicShader + "\n  m_ValidKeywords:\n  - _METALLICGLOSSMAP\n  - _NORMALMAP\n  - _EMISSION",
            "    - _Metallic: 0.23\n    - _Glossiness: 0.35\n    - _GlossMapScale: 0.65\n    - _SmoothnessTextureChannel: 1" +
            "\n    m_Colors:\n    - _Color: {r: 1, g: 1, b: 1, a: 0.2}\n    - _EmissionColor: {r: 1, g: 1, b: 1, a: 1}",
            Tex("_MainTex", 41) + mainUv + Tex("_MetallicGlossMap", linearImage) +
            Tex("_BumpMap", linearImage) + Tex("_OcclusionMap", 41) + Tex("_EmissionMap", linearImage));
        string standardParent = $"m_Parent: {{fileID: 2100000, guid: {GuidFor(49)}}}";
        Sparse(50, standardParent + "\n  m_ValidKeywords:\n  - _METALLICGLOSSMAP\n  - _SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A",
            "    - _Mode: 1", Tex("_MainTex", 41) + "        m_Offset: {x: 0.25, y: 0.375}\n");
        Sparse(51, standardParent + "\n  m_ValidKeywords: []", "    - _Mode: 0");
        Sparse(52, specularShader + "\n  m_ValidKeywords:\n  - _SPECGLOSSMAP",
            "    - _WorkflowMode: 1\n    - _GlossMapScale: 0.7",
            Tex("_MainTex", 41) + mainUv + Tex("_SpecGlossMap", 41) + Tex("_MetallicGlossMap", linearImage));
        Sparse(53, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(52)}}}\n  {specularShader}",
            "    - _Glossiness: 0.1", "    - _SpecGlossMap:\n        m_Texture: {fileID: 0}\n");
        const string previousShaderValues = "    - _Surface: 1\n    - _Blend: 2\n    - _Cull: 0\n" +
            "    - _ColorMask: 0\n    - _OcclusionMapChannel: 0";
        Sparse(54, metallicShader + "\n  m_ValidKeywords:\n  - _NORMALMAP\n  - _EMISSION\n" +
            "  - _SPECULARHIGHLIGHTS_OFF\n  - _GLOSSYREFLECTIONS_OFF",
            previousShaderValues + "\n    - _Mode: 0\n    - _Glossiness: 0.6\n    - _SpecularHighlights: 1\n    - _GlossyReflections: 1",
            Tex("_OcclusionMap", linearImage) + Tex("_NormalMap", linearImage) + Tex("_EmissiveMap", linearImage));
        Sparse(55, $"m_Parent: {{fileID: 2100000, guid: {GuidFor(52)}}}\n  m_ValidKeywords: []",
            previousShaderValues + "\n    - _Glossiness: 0.42\n    - _SpecularHighlights: 0\n    - _GlossyReflections: 0");
        Sparse(56, customShader, previousShaderValues, Tex("_OcclusionMap", linearImage));
        Sparse(57, metallicShader, "    - _Glossiness: 0.27\n    - _GlossMapScale: 0.37");
        string sharedFile = Path.Combine(folder, "Assets/57.mat");
        File.WriteAllText(sharedFile, """
            --- !u!21 &-21
            Material:
              m_Name: Embedded
              m_Parent: {fileID: 2100000}
              m_ValidKeywords: [_METALLICGLOSSMAP]
              m_SavedProperties:
                m_TexEnvs:
                - _MetallicGlossMap:
                    m_Texture: {fileID: -28}
            --- !u!28 &-28
            Texture2D:
              m_Width: 1
              m_Height: 1
              m_TextureFormat: 4
              _typelessdata: 800000ff
            """ + "\n" + File.ReadAllText(sharedFile));
        Sparse(58, metallicShader + "\n  m_ValidKeywords: [_METALLICGLOSSMAP]", "    - _GlossMapScale: 1",
            sharedMain + Tex("_MetallicGlossMap", 41));
        Sparse(59, standardParent, "    - _Mode: 0", sharedMain);
        foreach (var (materialId, imageId, usage) in new[] { (60, 62, 0), (61, 63, 2) })
        {
            string path = Path.Combine(folder, "Assets", imageId + ".png");
            if (usage == 0) File.Copy(bandsPath, path);
            else Check(bands.ConvertTo(TextureFormat.RGB24).Save(path), "RGB-only grayscale alpha fixture saved");
            File.WriteAllText(path + ".meta", $"guid: {GuidFor(imageId)}\nTextureImporter:\n  alphaUsage: {usage}\n" +
                "  mipmaps:\n    sRGBTexture: 1\n  textureSettings:\n    filterMode: 1\n    wrapU: 1\n    wrapV: 1\n");
            Sparse(materialId, metallicShader + "\n  m_ValidKeywords: [_METALLICGLOSSMAP]", "    - _GlossMapScale: 1",
                Tex("_MainTex", usage == 0 ? imageId : linearImage) + Tex("_MetallicGlossMap", imageId));
        }
        string archive = Path.Combine(folder, "Test.unitypackage");
        using (var gzip = new GZipStream(File.Create(archive), CompressionMode.Compress))
        using (var tar = new TarWriter(gzip))
        {
            foreach (string asset in Directory.GetFiles(Path.Combine(folder, "Assets"))
                         .Where(path => !path.EndsWith(".meta", StringComparison.Ordinal)))
            {
                string meta = File.ReadAllText(asset + ".meta");
                string guid = meta.Split('\n')[0][6..].Trim();
                Write(guid + "/asset", File.ReadAllBytes(asset));
                Write(guid + "/asset.meta", Encoding.UTF8.GetBytes(meta));
                Write(guid + "/pathname", Encoding.UTF8.GetBytes("Assets/" + Path.GetFileName(asset)));
            }
            void Write(string path, byte[] bytes)
            {
                using var stream = new MemoryStream(bytes);
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, path) { DataStream = stream });
            }
        }

        var parsed = CliOptions.Parse(new[] { prefab, "--transparent-cutout", "Assets/1.mat",
            "--mtoon-transparent-cutout", "Inherited" });
        Check(parsed.TransparentCutoutMaterials.SetEquals(new[] { "Assets/1.mat", "Inherited" }),
            "new CLI option and legacy alias accumulate material selections");

        foreach (string input in new[] { prefab, archive })
        {
            using var package = UnityPackage.Open(input);
            var avatar = new VrchatAvatar();
            var materials = new VrchatRendererMaterials { RendererGameObjectName = "Surface" };
            materials.MaterialGuids.AddRange(Enumerable.Range(1, 6).Select(GuidFor));
            materials.MaterialGuids.AddRange(Enumerable.Range(8, 5).Select(GuidFor));
            materials.MaterialGuids.AddRange(new[] { 13, 14, 15, 17 }.Select(GuidFor));
            materials.MaterialGuids.AddRange(Enumerable.Range(19, 11).Select(GuidFor));
            materials.MaterialGuids.AddRange(Enumerable.Range(31, 3).Select(GuidFor));
            materials.MaterialGuids.AddRange(Enumerable.Range(36, 5).Select(GuidFor));
            materials.MaterialGuids.AddRange(new[] { 42, 44, 45, 46, 47, 48 }.Select(GuidFor));
            materials.MaterialGuids.AddRange(Enumerable.Range(49, 8).Select(GuidFor));
            materials.MaterialGuids.AddRange(Enumerable.Range(58, 4).Select(GuidFor));
            avatar.RendererMaterials.Add(materials);
            avatar.FbxMaterialGuids["Duplicate"] = GuidFor(1);
            var additional = new VrchatFbxAsset { Guid = "additional" };
            additional.MaterialGuids["Inherited"] = GuidFor(3);
            avatar.AdditionalFbxs.Add(additional);
            Check(VrchatMaterialBuilder.ListTransparentMaterials(avatar, package)
                    .SequenceEqual(new[] { "Assets/1.mat", "Assets/2.mat", "Assets/24.mat", "Assets/3.mat", "Assets/9.mat" }),
                "Alpha choices distinguish namesakes, inherit variant modes and exclude unused/non-Alpha materials: " + Path.GetExtension(input));

            Slot root = parent.AddSlot("Transparent regression " + Path.GetExtension(input));
            var parsedAvatar = VrchatAvatarParser.Parse(package);
            var copy = parsedAvatar.MeshCopies.Single();
            var copied = root.AddSlot("Material copy").AttachComponent<SkinnedMeshRenderer>();
            var placeholder = root.AddSlot("Imported material").AttachComponent<UnlitMaterial>();
            for (int i = 0; i < 8; i++) copied.Materials.Add(placeholder);
            using var copyMaterials = VrchatMaterialBuilder.Project(root, parsedAvatar, package,
                new Dictionary<Slot, string> { [copied.Slot] = copy.FbxGuid },
                new Dictionary<string, Slot> { [copy.Transform.GameObjectKey] = copied.Slot });
            await VrchatMaterialBuilder.Apply(root, root.AddSlot("Copy assets"), copyMaterials);
            CheckCopy(copied);
            var modelMappings = new Dictionary<string, string>();
            VrchatAvatarParser.ParseFbxMaterialMappings(package, package.ByGuid(modelGuid),
                UnityYaml.ParseFlatDocument("ModelImporter:\n  externalObjects:\n  - first:\n      type: UnityEngine:Material\n" +
                    $"      name: Detail\n    second: {{fileID: -21, guid: {GuidFor(57)}}}\n"), modelMappings);
            Check(VrchatMaterialBuilder.ResolveMaterialInfo(modelMappings["Detail"], package)?.Name == "Embedded",
                "FBX material remaps select the same embedded material as prefab renderer slots");
            var baseline = await Build(root.AddSlot("Default"), null);
            Check(baseline[0].BlendMode.Value == BlendMode.Alpha && baseline[0].ZWrite.Value == ZWrite.Off &&
                  baseline[0].RenderQueue.Value == 3005 && baseline[2].BlendMode.Value == BlendMode.Alpha,
                "unselected Alpha materials retain their authored mode, queue and depth writing");
            var selected = await Build(root.AddSlot("Selected"), new(StringComparer.Ordinal)
                { "Assets/1.mat", GuidFor(3), "Opaque", "ExistingCutout", "Additive", "missing" });
            AssertSelection(selected);
            var byName = await Build(root.AddSlot("ByName"), new(StringComparer.Ordinal) { "Duplicate" });
            Check(byName[0].BlendMode.Value == BlendMode.Cutout && byName[1].BlendMode.Value == BlendMode.Cutout &&
                  byName[2].BlendMode.Value == BlendMode.Alpha,
                "name selection changes matching Alpha materials only");

            var graph = root.SaveObject(DependencyHandling.CollectAssets);
            var record = RecordHelper.CreateForObject<SkyFrost.Base.Record>(root.Name, root.World.LocalUser.MachineID, null);
            string output = Path.Combine(folder, "Transparent" + Path.GetExtension(input) + ".resonitepackage");
            var engine = root.Engine;
            await default(ToBackground);
            using (var stream = File.Create(output))
                await PackageCreator.BuildPackage(engine, record, graph, stream, includeVariants: false);
            await default(ToWorld);
            Check(PackageInspector.Inspect(output, verbose: false) == 0, "transparent mode package inspection succeeds");
            Slot restored = parent.AddSlot("Restored transparent modes");
            await PackageImporter.ImportPackage(output, restored);
            await default(ToWorld);
            CheckCopy(restored.GetComponentsInChildren<SkinnedMeshRenderer>().Single(r => r.Slot.Name == "Material copy"));
            var renderer = restored.GetComponentsInChildren<MeshRenderer>()
                .Single(r => r.Slot.Parent.Name == "Selected");
            var reloaded = renderer.Materials.Select(m => (XiexeToonMaterial)m).ToArray();
            AssertSelection(reloaded);
            await CheckSharedTextures(reloaded);
            await CheckReflectionMasks(reloaded);
            await CheckBuiltInStandard(reloaded);
            restored.Destroy();
            root.Destroy();

            async Task<XiexeToonMaterial[]> Build(Slot target, HashSet<string> selection)
            {
                var renderer = target.AddSlot("Surface").AttachComponent<MeshRenderer>();
                using var projected = VrchatMaterialBuilder.Project(target, avatar, package, new Dictionary<Slot, string>());
                await VrchatMaterialBuilder.Apply(target, target.AddSlot("Assets"), projected, selection);
                return renderer.Materials.Select(m => (XiexeToonMaterial)m).ToArray();
            }
        }

        static string Tex(string name, int id) =>
            $"    - {name}:\n        m_Texture: {{fileID: 2800000, guid: {GuidFor(id)}}}\n";

        void SaveImage(int id, bool srgb)
        {
            var image = new Bitmap2D(1, 1, TextureFormat.RGBA32, false, ColorProfile.sRGB);
            image.SetPixel(0, 0, new color(0.5f, 0.25f, 0.75f, 0.4f));
            string path = Path.Combine(folder, "Assets", id + ".png");
            Check(image.Save(path), "shared texture fixture saved");
            File.WriteAllText(path + ".meta", $"guid: {GuidFor(id)}\nTextureImporter:\n" +
                $"  mipmaps:\n    sRGBTexture: {(srgb ? 1 : 0)}\n  textureSettings:\n    filterMode: 0\n    wrapU: 1\n    wrapV: 2\n");
        }

        void Sparse(int id, string reference, string values, string textures = null)
        {
            string path = Path.Combine(folder, "Assets", id + ".mat");
            File.WriteAllText(path, $"--- !u!21 &2100000\nMaterial:\n  m_Name: Sparse{id}\n  {reference}\n" +
                $"  m_SavedProperties:\n    m_Floats:\n{values}\n" + (textures == null ? "" : "    m_TexEnvs:\n" + textures));
            File.WriteAllText(path + ".meta", "guid: " + GuidFor(id) + "\n");
        }

        void Material(int id, string name, int? dstBlend, int? queue, int? parentId = null, int alphaToMask = 0)
        {
            string path = Path.Combine(folder, "Assets", id + ".mat");
            File.WriteAllText(path, "--- !u!21 &2100000\nMaterial:\n  m_Name: " + name + "\n" +
                (parentId.HasValue ? $"  m_Parent: {{fileID: 2100000, guid: {GuidFor(parentId.Value)}}}\n" : "") +
                (queue.HasValue ? $"  m_CustomRenderQueue: {queue}\n" : "") +
                "  m_SavedProperties:\n    m_Floats:\n    - _lilToonVersion: 44\n" +
                (dstBlend.HasValue ? $"    - _SrcBlend: 5\n    - _DstBlend: {dstBlend}\n" +
                    $"    - _ZWrite: 0\n    - _Cutoff: 0.37\n    - _AlphaToMask: {alphaToMask}\n" : "") +
                "    m_Colors:\n    - _Color: {r: 0.2, g: 0.3, b: 0.4, a: 0.65}\n    m_TexEnvs: []\n");
            File.WriteAllText(path + ".meta", "guid: " + GuidFor(id) + "\n");
        }
    }

    private static async Task CheckEditorBindings(Slot parent, string temp)
    {
        var root = parent.AddSlot("Editor material bindings");
        var first = root.AddSlot("Surface").AttachComponent<MeshRenderer>();
        var second = root.AddSlot("Surface").AttachComponent<SkinnedMeshRenderer>();
        var placeholder = root.AddSlot("Placeholder").AttachComponent<UnlitMaterial>();
        second.Materials.Add(placeholder);
        second.Materials.Add(placeholder);
        static ResoPon.Contracts.AvatarMaterial Source(int queue) => new()
        {
            Name = "Fabric", Guid = "shared", Path = "Assets/Fabric.mat",
            ShaderName = "VRChat/Mobile/Toon Lit", Keywords = [], RenderQueue = queue
        };
        using var input = EditorMaterials.Project(temp, [Source(2001), Source(2002)],
            [[1, -1, 0], [0]], [first, second]);
        await VrchatMaterialBuilder.Apply(root, root.AddSlot("Assets"), input);
        Check(first.Materials.Count == 3 && first.Materials[1] == null &&
              first.Materials[0] is XiexeToonMaterial a && a.RenderQueue.Value == 2002 &&
              first.Materials[2] is XiexeToonMaterial b && b.RenderQueue.Value == 2001 &&
              second.Materials.Count == 1 && second.Materials[0] == b,
            "Editor indices distinguish namesakes, clear empty slots and share repeated materials across renderers");
        var materials = new[] { Source(2001), Source(3000), Source(3000) };
        foreach (var material in materials.Skip(1))
        {
            material.ShaderName = "Hidden/lilToonTransparent";
            material.Guid = material.Path = "";
        }
        var choices = EditorMaterials.TransparentChoices(temp, materials);
        Check(choices.Values.SequenceEqual([1, 2]), "Only Alpha materials are offered, including baked namesakes");
        using var alpha = EditorMaterials.Project(temp, materials.ToList(), [[1, 2]], [first]);
        await VrchatMaterialBuilder.Apply(root, root.AddSlot("Alpha"), alpha,
            editorCutoutMaterialIndices: new HashSet<int> { choices.Values.Last() });
        Check(first.Materials[0] is XiexeToonMaterial left && left.BlendMode.Value == BlendMode.Alpha &&
              first.Materials[1] is XiexeToonMaterial right && right.BlendMode.Value == BlendMode.Cutout,
            "Unity cutout selection applies to only the selected material index");
        root.Destroy();
    }

    private static string GuidFor(int id) => id.ToString("x32");

    private static async Task CheckSharedTextures(XiexeToonMaterial[] materials)
    {
        XiexeToonMaterial Material(int id) => materials.Single(m => m.Slot.Name == $"Material: Sparse{id}");
        var toon = Material(14);
        var main = (StaticTexture2D)toon.MainTexture.Target;
        var packed = (StaticTexture2D)toon.MetallicGlossMap.Target;
        var ao = (StaticTexture2D)toon.OcclusionMap.Target;
        var metalGloss = (await ReadImage(packed)).GetPixel(0, 0);
        var occlusion = (await ReadImage(ao)).GetPixel(0, 0);
        Check(main == Material(8).MainTexture.Target && main == Material(13).MainTexture.Target &&
              main.PreferredProfile.Value == ColorProfile.Linear && main.FilterMode.Value == TextureFilterMode.Point &&
              main.WrapModeU.Value == TextureWrapMode.Clamp && main.WrapModeV.Value == TextureWrapMode.Mirror,
            "Reloaded lilToon, Mobile Toon Lit and Toon Standard share the main image with its Unity importer settings");
        Check(packed.PreferredProfile.Value == ColorProfile.Linear && ao.PreferredProfile.Value == ColorProfile.Linear &&
              MathF.Abs(metalGloss.r - 0.5f) < 0.008f && MathF.Abs(metalGloss.a - 0.4f) < 0.008f &&
              MathF.Abs(occlusion.r - 0.051f) < 0.008f,
            $"Reloaded Toon Standard masks preserve linear metallic, alpha gloss and sRGB green occlusion ({metalGloss.r}, {metalGloss.a}, {occlusion.r})");
        Check(Material(20).MetallicGlossMap.Target is StaticTexture2D raw && raw.PreferredProfile.Value == ColorProfile.sRGB &&
              MathF.Abs(Material(36).Reflectivity.Value - 0.521f) < 0.008f,
            "A direct fallback metallic map and Standard specular reflectance both use the source RGB profile");
        Check(toon.NormalMap.Target is StaticTexture2D normal && normal != main && normal.IsNormalMap.Value &&
              normal.URL.Value == main.URL.Value && Material(37).NormalMap.Target == normal && Material(39).NormalMap.Target == null,
            "Toon Standard's normal keyword enables a separate normal provider and an explicit empty keyword list disables it");
        var emission = toon.EmissionColor.Value;
        Check(toon.EmissionMap.Target == main && toon.EmissionUV.Value == 1 && Material(39).EmissionMap.Target == main &&
              emission.profile == ColorProfile.Linear && MathF.Abs(emission.r - 0.107f) < 0.001f &&
              Material(37).EmissionMap.Target == null && Material(38).EmissionMap.Target is StaticTexture2D white &&
              white.Slot.Name.Contains("White") && Material(38).EmissionUV.Value == 0,
            "Toon Standard emission uses its image profile, UV1 and linear strength, including keyword-free and color-only variants");
        Check(toon.Matcap.Target == main && toon.MatcapTint.Value == new colorX(0.5f, 0.5f, 0.5f, 1, ColorProfile.Linear) &&
              Material(37).Matcap.Target == null && Material(38).Matcap.Target == main &&
              Material(40).Matcap.Target != null && Material(40).Matcap.Target == Material(38).EmissionMap.Target,
            "Additive Toon Standard MatCap retains the source RGB regardless of alpha and can be restored by a variant");
        Check(toon.ShadowRamp.Target is StaticTexture2D ramp && ramp != main && ramp.PreferredProfile.Value == ColorProfile.Linear &&
              ramp.WrapModeU.Value == TextureWrapMode.Clamp && ramp.WrapModeV.Value == TextureWrapMode.Clamp &&
              ramp.FilterMode.Value == TextureFilterMode.Point && ao.WrapModeU.Value == TextureWrapMode.Clamp &&
              ao.WrapModeV.Value == TextureWrapMode.Mirror && ao.FilterMode.Value == TextureFilterMode.Point,
            "Ramp and extracted occlusion preserve filtering and their respective wrap settings");
    }

    private static async Task CheckReflectionMasks(XiexeToonMaterial[] materials)
    {
        XiexeToonMaterial Material(int id) => materials.Single(m => m.Slot.Name == $"Material: Sparse{id}");
        foreach (int id in new[] { 42, 44, 45, 46 })
        {
            var material = Material(id);
            var texture = (StaticTexture2D)material.MetallicGlossMap.Target;
            Check(texture?.FilterMode.Value == TextureFilterMode.Bilinear && texture.WrapModeV.Value == TextureWrapMode.Clamp,
                "Reloaded reflection masks retain the sampling used by their main texture");
            var image = await ReadImage(texture);
            if (id == 45)
                Check(image.Size.y == 4 && material.MetallicGlossMapScale.Value == float2.One,
                    "An unused varying channel in a packed source does not enlarge the bake interval");
            foreach (float v in new[] { -0.125f, 0.125f, 0.25f, 0.375f, 0.625f, 0.875f, 1.125f })
            {
                float mapV = v * material.MetallicGlossMapScale.Value.y + material.MetallicGlossMapOffset.Value.y;
                float row = Math.Clamp((1 - mapV) * image.Size.y - 0.5f, 0, image.Size.y - 1);
                var lo = image.GetPixel(0, (int)row);
                var hi = image.GetPixel(0, (int)MathF.Ceiling(row));
                float metal = float.Lerp(lo.r, hi.r, row % 1), gloss = float.Lerp(lo.a, hi.a, row % 1);
                float expectedMetal = id switch { 44 => 1, 45 => 0, _ => Math.Clamp((3.5f - 4 * (v + 0.25f)) / 3, 0, 1) };
                float expectedGloss = id == 46 ? 1 : Math.Clamp((4 * v - 0.5f) / 3, 0, 1);
                Check(MathF.Abs(metal - expectedMetal) < 0.008f && MathF.Abs(gloss - expectedGloss) < 0.008f,
                    $"Reloaded Toon Standard reflection channels at V={v} give {metal}/{gloss}, expected {expectedMetal}/{expectedGloss}");
            }
        }
        var fixedMask = await ReadImage((StaticTexture2D)Material(47).MetallicGlossMap.Target);
        Check(fixedMask.Size.y == 1 && MathF.Abs(fixedMask.GetPixel(0, 0).r - 1.9f / 3) < 0.008f,
            "A zero-scale mask samples its fixed V with the source's bilinear filter before packing");
        var mixed = Material(48);
        var mixedTexture = (StaticTexture2D)mixed.MetallicGlossMap.Target;
        var mixedPixels = await ReadImage(mixedTexture);
        Check(mixedTexture.FilterMode.Value == TextureFilterMode.Point && mixedTexture.WrapModeV.Value == TextureWrapMode.Mirror &&
              mixed.MetallicGlossMapScale.Value.y == 1 && mixed.MetallicGlossMapOffset.Value.y == 0,
            "Different main and mask samplers bake the sources over mesh UV 0..1");
        foreach (float v in new[] { 0.2f, 0.4f, 0.7f, 0.95f })
        {
            var sample = mixedPixels.GetPixel(0, mixedPixels.Size.y - 1 - (int)(v * mixedPixels.Size.y));
            Check(MathF.Abs(sample.r - Math.Clamp((2.5f - 4 * v) / 3, 0, 1)) < 0.02f &&
                  MathF.Abs(sample.a - Math.Clamp((4 * v - 0.5f) / 3, 0, 1)) < 0.02f,
                $"Point output approximates the source bilinear Clamp masks inside the tile at V={v}");
        }
    }

    private static async Task CheckBuiltInStandard(XiexeToonMaterial[] materials)
    {
        XiexeToonMaterial Material(int id) => materials.Single(m => m.Slot.Name == $"Material: Sparse{id}");
        var mapped = Material(49);
        var scale = new float2(2, 0.5f);
        var offset = new float2(0.25f, 0.125f);
        Check(mapped.Metallic.Value == 1 && mapped.Glossiness.Value == 0.65f &&
              Material(59).MetallicGlossMap.Target == Material(8).MainTexture.Target &&
              mapped.MetallicGlossMapScale.Value == scale && mapped.MetallicGlossMapOffset.Value == offset,
            "Standard uses the mapped metallic R directly and samples its A with the main texture UV");
        Check(mapped.NormalMapScale.Value == scale && mapped.NormalMapOffset.Value == offset &&
              mapped.OcclusionMapScale.Value == scale && mapped.OcclusionMapOffset.Value == offset &&
              mapped.EmissionMapScale.Value == scale && mapped.EmissionMapOffset.Value == offset,
            "Standard normal, occlusion and emission follow the main texture UV");
        var albedoGloss = Material(50);
        var mask = await ReadImage((StaticTexture2D)albedoGloss.MetallicGlossMap.Target);
        var diffuse = await ReadImage((StaticTexture2D)albedoGloss.MainTexture.Target);
        Check(albedoGloss.Metallic.Value == 1 && albedoGloss.Glossiness.Value == 0.65f &&
              albedoGloss.MetallicGlossMapScale.Value == scale && albedoGloss.MetallicGlossMapOffset.Value == new float2(0.25f, 0.375f) &&
              MathF.Abs(mask.GetPixel(0, 0).r - 0.5f) < 0.008f && mask.GetPixel(0, 0).a == 1 && mask.GetPixel(0, 3).a == 0 &&
              albedoGloss.Color.Value.a == 0.2f && diffuse.GetPixel(0, 3).a == 1 && diffuse.GetPixel(0, 3).g == 1 &&
              albedoGloss.MainTexture.Target != mapped.MainTexture.Target,
            "A Standard cutout variant keeps albedo alpha in gloss, separate from opacity and tint, at its overridden main UV");
        var scalar = Material(51);
        Check(scalar.MetallicGlossMap.Target == null && scalar.Metallic.Value == 0.23f && scalar.Glossiness.Value == 0.35f,
            "Disabling Standard's map keywords restores inherited metallic and glossiness sliders");
        var specular = Material(52);
        Check(specular.Metallic.Value == 0 && specular.MetallicGlossMap.Target != null && specular.Glossiness.Value == 0.7f &&
              specular.MetallicGlossMapScale.Value == scale && specular.MetallicGlossMapOffset.Value == offset,
            "Standard (Specular setup) samples its specular map with the main UV despite saved metallic workflow properties");
        var cleared = Material(53);
        Check(cleared.MetallicGlossMap.Target == null && cleared.Reflectivity.Value == 1 && cleared.Glossiness.Value == 0.7f,
            "An enabled but empty Standard specular map uses the shader's white default and the mapped gloss slider");
        var migrated = Material(54);
        var variant = Material(55);
        Check(new[] { migrated, variant }.All(m => m.BlendMode.Value == BlendMode.Opaque &&
              m.Culling.Value == Culling.Back && m.ColorMask.Value == ColorMask.RGBA),
            "A previous shader's surface, culling and color mask cannot hide a Standard material or its specular variant");
        var ao = await ReadImage((StaticTexture2D)migrated.OcclusionMap.Target);
        Check(MathF.Abs(ao.GetPixel(0, 0).r - 0.25f) < 0.008f && migrated.NormalMap.Target == null &&
              migrated.EmissionMap.Target == null, "Standard reads green occlusion and ignores obsolete normal and emission aliases");
        Check(migrated.SpecularIntensity.Value == 0 && migrated.Glossiness.Value == 0 &&
              variant.SpecularIntensity.Value == 1 && variant.Glossiness.Value == 0.42f,
            "Standard lighting uses the active specular and glossy-reflection keywords when their saved sliders disagree");
        var custom = Material(56);
        var customAo = await ReadImage((StaticTexture2D)custom.OcclusionMap.Target);
        Check(custom.BlendMode.Value == BlendMode.Additive && custom.Culling.Value == Culling.Off &&
              custom.ColorMask.Value == ColorMask.None && MathF.Abs(customAo.GetPixel(0, 0).r - 0.5f) < 0.008f,
            "Custom shader fallback still honors its own blending, color writes and red occlusion selection");
        var differingSampler = Material(58);
        var opaqueMap = await ReadImage((StaticTexture2D)Material(60).MetallicGlossMap.Target);
        Check(Material(60).MainTexture.Target == Material(60).MetallicGlossMap.Target &&
              Enumerable.Range(0, opaqueMap.Size.y).All(y => opaqueMap.GetPixel(0, y).a == 1f),
            "Standard shares the imported image with opaque alpha when the Unity importer discards file alpha");
        var grayMap = await ReadImage((StaticTexture2D)Material(61).MetallicGlossMap.Target);
        Check(Math.Abs(grayMap.GetPixel(0, 0).a) < 0.01f && Math.Abs(grayMap.GetPixel(0, grayMap.Size.y - 1).a - 1f / 3) < 0.01f,
            "Repacking an sRGB metallic map uses the grayscale alpha from the importer before RGB linearization");
        var repacked = (StaticTexture2D)differingSampler.MetallicGlossMap.Target;
        var pixels = await ReadImage(repacked);
        foreach (float v in new[] { 0.2f, 0.4f, 0.7f, 0.95f })
        {
            // Xiexe samples this map with the point-filtered main texture. Unity samples the source bilinearly.
            float mapV = v * differingSampler.MetallicGlossMapScale.Value.y + differingSampler.MetallicGlossMapOffset.Value.y;
            var value = pixels.GetPixel(0, pixels.Size.y - 1 - (int)(mapV * pixels.Size.y));
            Check(MathF.Abs(value.a - Math.Clamp((4 * v - 0.5f) / 3, 0, 1)) < 0.02f,
                $"Standard preserves the independently filtered metallic map's smoothness at V={v}");
        }
    }

    private static async Task<Bitmap2D> ReadImage(StaticTexture2D texture)
    {
        using var stream = await texture.Engine.LocalDB.TryOpenAsset(texture.URL.Value);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        memory.Position = 0;
        return Bitmap2D.Load(memory, ".webp", false);
    }

    private static void CheckCopy(SkinnedMeshRenderer copy)
    {
        Check(copy.Materials.Count == 7 && copy.Materials[0] == null && copy.Materials[1] is XiexeToonMaterial &&
              copy.Materials[4] == null, "authored material slots keep null and missing references and remove trailing FBX materials");
        Check(copy.Materials[2] is XiexeToonMaterial embedded && embedded.Slot.Name == "Material: Embedded" &&
              embedded.MetallicGlossMap.Target != null && embedded.Glossiness.Value == 0.37f &&
              copy.Materials[3] is XiexeToonMaterial main && main.Slot.Name == "Material: Sparse57" &&
              main.MetallicGlossMap.Target == null && main.Glossiness.Value == 0.27f,
            "A file's primary material and its embedded variant keep distinct slots, inherited values and local texture references");
        Check(copy.Materials[5] is XiexeToonMaterial child && child.Slot.Name == "Material: PrefabChild" &&
              child.MetallicGlossMap.Target != null && child.Glossiness.Value == 0.42f &&
              copy.Materials[6] is XiexeToonMaterial parent && parent.Slot.Name == "Material: PrefabParent",
            "Prefab-local materials resolve their own parent and Texture2D in both renderer slots");
    }

    private static void AssertSelection(XiexeToonMaterial[] materials)
    {
        XiexeToonMaterial Sparse(int id) => materials.Single(material => material.Slot.Name == $"Material: Sparse{id}");
        var cutout = Sparse(21);
        var regularOutline = Sparse(31);
        var liteOutline = Sparse(8);
        Check(Sparse(17).Outline.Value == XiexeToonMaterial.OutlineStyle.None &&
              Sparse(32).Outline.Value == XiexeToonMaterial.OutlineStyle.None,
            "Saved outline widths on a known non-outline shader and its variant do not enable an outline");
        Check(regularOutline.Outline.Value == XiexeToonMaterial.OutlineStyle.Lit &&
              regularOutline.OutlineWidth.Value == 0.08f &&
              regularOutline.OutlineColor.Value == new colorX(0.6f, 0.56f, 0.73f, 1, Renderite.Shared.ColorProfile.sRGB) &&
              liteOutline.OutlineWidth.Value == 0.05f &&
              liteOutline.OutlineColor.Value == new colorX(0.8f, 0.85f, 0.9f, 1, Renderite.Shared.ColorProfile.sRGB),
            "Regular and Lite outlines use the width and color declared by their respective shader");
        Check(cutout.Outline.Value == XiexeToonMaterial.OutlineStyle.Lit &&
              cutout.OutlineWidth.Value == liteOutline.OutlineWidth.Value &&
              Sparse(33).Outline.Value == XiexeToonMaterial.OutlineStyle.Emissive && Sparse(33).OutlineWidth.Value == 0.03f,
            "Outline variants preserve fractional lighting as Lit and accept zero lighting and width overrides");
        Check(cutout.BlendMode.Value == BlendMode.Cutout && cutout.RenderQueue.Value == 2001 &&
              MathF.Abs(cutout.AlphaClip.Value - 0.27f) < 0.0001f && Sparse(22).BlendMode.Value == BlendMode.Opaque,
            "Fixed Cutout and Opaque passes retain their fragment alpha behavior when alpha-to-coverage is overridden");
        Check(Sparse(23).BlendMode.Value == BlendMode.Multiply, "DstColor/Zero multiplies the framebuffer color");
        Check(Sparse(24).BlendMode.Value == BlendMode.Alpha && Sparse(24).RenderQueue.Value == 2900,
            "Refraction uses the SDK alpha approximation and preserves its source queue");
        Check(Sparse(25).BlendMode.Value == BlendMode.Cutout && Sparse(26).BlendMode.Value == BlendMode.Cutout &&
              MathF.Abs(Sparse(26).AlphaClip.Value - 0.34f) < 0.0001f && Sparse(27).BlendMode.Value == BlendMode.Cutout &&
              Sparse(28).BlendMode.Value == BlendMode.Opaque,
            "Multi respects active shader keywords, inherited clipping, and mode when no keywords were serialized");
        Check(Sparse(29).BlendMode.Value == BlendMode.Cutout && MathF.Abs(Sparse(29).AlphaClip.Value - 0.18f) < 0.0001f,
            "A transparent pass with One/Zero blending still clips at its authored threshold");
        Check(materials[11].ShadowRamp.Target != null && materials[13].ShadowRamp.Target != null &&
              materials[11].Metallic.Value == 0 && materials[12].Metallic.Value == 0 && materials[13].Metallic.Value == 0,
            "Mobile Toon Lit, Toon Standard and inherited Toon Lit ignore saved lilToon reflection properties");
        Check(materials[14].BlendMode.Value == BlendMode.Cutout && materials[14].Culling.Value == Culling.Back &&
              materials[14].Outline.Value == XiexeToonMaterial.OutlineStyle.None,
            "Bundled shader declaration determines Lite Cutout and outline despite comments and filename");
        Check(materials[15].ShadowRamp.Target != null && MathF.Abs(materials[15].Metallic.Value - 0.65f) < 0.0001f &&
              materials[16].BlendMode.Value == BlendMode.Cutout,
            "A repeated custom shader reference inherits its converter and a built-in shader retains its cutout mode");
        Check(materials[6].BlendMode.Value == BlendMode.Cutout && materials[6].RenderQueue.Value == 2450 &&
              MathF.Abs(materials[6].AlphaClip.Value - 0.27f) < 0.0001f && materials[6].Culling.Value == Culling.Back &&
              materials[6].ShadowRamp.Target != null && materials[7].BlendMode.Value == BlendMode.Alpha &&
              materials[7].RenderQueue.Value == 2460 && materials[7].Culling.Value == Culling.Off,
            "Sparse external Lite Cutout and regular Transparent materials use their shader GUID and render defaults");
        Check(materials[8].BlendMode.Value == BlendMode.Multiply && materials[9].BlendMode.Value == BlendMode.Multiply &&
              materials[10].BlendMode.Value == BlendMode.Cutout && materials[10].RenderQueue.Value == 2901,
            "Partial variant overrides inherit individual blend factors and alpha-to-coverage independently of queue");
        foreach (int index in new[] { 0, 2 })
            Check(materials[index].BlendMode.Value == BlendMode.Cutout &&
                  MathF.Abs(materials[index].AlphaClip.Value - 0.5f) < 0.0001f &&
                  materials[index].ZWrite.Value == ZWrite.On && materials[index].RenderQueue.Value == 2450 &&
                  MathF.Abs(materials[index].Color.Value.a - 0.65f) < 0.0001f,
                "selected Alpha material uses cutoff 0.5 despite authored/inherited cutoff, keeps color alpha and uses Cutout queue/depth writing");
        Check(materials[1].BlendMode.Value == BlendMode.Alpha && materials[1].RenderQueue.Value == 3010 &&
              materials[1].ZWrite.Value == ZWrite.Off, "path selection isolates an identically named Alpha material");
        Check(materials[3].BlendMode.Value == BlendMode.Opaque && materials[4].BlendMode.Value == BlendMode.Cutout &&
              MathF.Abs(materials[4].AlphaClip.Value - 0.37f) < 0.0001f &&
              materials[4].ZWrite.Value == ZWrite.Off && materials[5].BlendMode.Value == BlendMode.Additive,
            "non-Alpha materials are unchanged even when explicitly selected");
    }

    private static async Task CheckVrm(Slot parent, string temp)
    {
        var root = parent.AddSlot("VRM transparent cutoff regression");
        var assets = root.AddSlot("Assets");
        var model = new AvatarModel();
        foreach (var info in new[]
        {
            new VrmMaterialInfo { Name = "Selected", IsMToon = true, AlphaMode = "blend", AlphaCutoff = 0.005f },
            new VrmMaterialInfo { Name = "Unselected", IsMToon = true, AlphaMode = "blend", AlphaCutoff = 0.23f },
            new VrmMaterialInfo { Name = "ExistingCutout", IsMToon = true, AlphaMode = "mask", AlphaCutoff = 0.37f },
            new VrmMaterialInfo { Name = "NonMToon", IsMToon = false, AlphaMode = "blend", AlphaCutoff = 0.12f },
        })
        {
            model.Materials[info.Name] = info;
            assets.AddSlot("Material: " + info.Name).AttachComponent<XiexeToonMaterial>();
        }
        await MaterialTuner.Apply(root, assets, model, "unused.vrm",
            new HashSet<string>(StringComparer.Ordinal) { "Selected", "ExistingCutout", "NonMToon" });
        AssertVrm(root);
        var graph = root.SaveObject(DependencyHandling.CollectAssets);
        var record = RecordHelper.CreateForObject<SkyFrost.Base.Record>(root.Name, root.World.LocalUser.MachineID, null);
        var engine = root.Engine;
        string output = Path.Combine(temp, "VrmTransparentCutoff.resonitepackage");
        await default(ToBackground);
        using (var stream = File.Create(output))
            await PackageCreator.BuildPackage(engine, record, graph, stream, includeVariants: false);
        await default(ToWorld);
        Check(PackageInspector.Inspect(output, false) == 0, "VRM cutoff package inspection succeeds");
        var restored = parent.AddSlot("Restored VRM cutoff");
        await PackageImporter.ImportPackage(output, restored);
        await default(ToWorld);
        AssertVrm(restored);
        restored.Destroy();
        root.Destroy();

        static void AssertVrm(Slot slot)
        {
            var materials = slot.GetComponentsInChildren<XiexeToonMaterial>().ToDictionary(m => m.Slot.Name);
            var selected = materials["Material: Selected"];
            var existing = materials["Material: ExistingCutout"];
            Check(selected.BlendMode.Value == BlendMode.Cutout && selected.AlphaClip.Value == 0.5f &&
                  existing.BlendMode.Value == BlendMode.Cutout && MathF.Abs(existing.AlphaClip.Value - 0.37f) < 0.0001f &&
                  materials["Material: Unselected"].BlendMode.Value == BlendMode.Alpha &&
                  materials["Material: NonMToon"].BlendMode.Value == BlendMode.Alpha,
                "VRM Alpha override uses cutoff 0.5; existing Cutout, unselected Alpha and non-MToon retain their conversion");
        }
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new Exception(message);
        Console.WriteLine("PASS: " + message);
    }
}
