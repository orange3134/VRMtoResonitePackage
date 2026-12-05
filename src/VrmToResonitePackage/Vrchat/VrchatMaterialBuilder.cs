using Elements.Assets;
using Elements.Core;
using FrooxEngine;
using FrooxEngine.Store;
using VrmToResonitePackage.Unity;
using ColorProfile = Renderite.Shared.ColorProfile;
using TextureFormat = Renderite.Shared.TextureFormat;
using TextureWrapMode = Renderite.Shared.TextureWrapMode;
using Vec2 = System.Numerics.Vector2;
using Vec4 = System.Numerics.Vector4;

namespace VrmToResonitePackage.Vrchat;

/// <summary>
/// Builds XiexeToon materials from the avatar's Unity .mat files (textures + tone parameters)
/// and assigns them to the imported renderers per the prefab's material slot order. The FBX import
/// only produces bare materials (Unity FBX avatars keep materials/textures in separate files), so
/// these are created here rather than tuned in place. The conversion targets the same XiexeToon
/// look the VRM path produces.
/// </summary>
internal static partial class VrchatMaterialBuilder
{
    private static IEnumerable<string> ReferencedMaterialGuids(VrchatAvatar avatar) =>
        avatar.RendererMaterials.SelectMany(r => r.MaterialGuids)
            .Concat(avatar.FbxMaterialGuids.Values)
            .Concat(avatar.AdditionalFbxs.SelectMany(f => f.MaterialGuids.Values))
            .Where(g => !string.IsNullOrEmpty(g))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    // Paths distinguish identically named materials and can be forwarded unchanged to the CLI.
    public static IReadOnlyList<string> ListTransparentMaterials(VrchatAvatar avatar, UnityPackage package) =>
        ReferencedMaterialGuids(avatar)
            .Where(guid => IsAlphaMaterial(ResolveMaterialInfo(guid, package)))
            .Select(guid => package.ByGuid(guid).LogicalPath)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static bool IsAlphaMaterial(LilToonInfo info) =>
        info is { IsFakeShadow: false, AlphaMode: "transparent" };

    public static async Task Apply(Slot root, Slot assetsSlot, VrchatAvatar avatar, UnityPackage package,
        IReadOnlyDictionary<Slot, string> sources, IReadOnlyDictionary<string, Slot> authoredObjects = null,
        IReadOnlyDictionary<Slot, string> importedPaths = null,
        IReadOnlySet<string> transparentCutoutMaterials = null)
    {
        using var profile = ConversionProfile.Start("materials");
        var textureCache = new Dictionary<string, StaticTexture2D>(StringComparer.OrdinalIgnoreCase);
        var metallicGlossCache = new Dictionary<string, MetallicGlossResult>(
            StringComparer.OrdinalIgnoreCase);
        var materialCache = new Dictionary<string, IAssetProvider<FrooxEngine.Material>>(
            StringComparer.OrdinalIgnoreCase);
        var outlineSettings = new Dictionary<XiexeToonMaterial, LilToonInfo>();

        // Build one XiexeToon material per unique Unity .mat referenced by the avatar.
        foreach (string guid in ReferencedMaterialGuids(avatar))
        {
            var info = ResolveMaterialInfo(guid, package);
            IAssetProvider<FrooxEngine.Material> material = await BuildMaterial(
                assetsSlot, info, package, textureCache, metallicGlossCache);
            if (material != null)
            {
                materialCache[guid] = material;
                if (material is XiexeToonMaterial toon)
                {
                    if (IsAlphaMaterial(info) && transparentCutoutMaterials != null &&
                        (transparentCutoutMaterials.Contains(info.Name) ||
                         transparentCutoutMaterials.Contains(package.ByGuid(guid).LogicalPath) ||
                         transparentCutoutMaterials.Contains(guid)))
                    {
                        // Override only the output render mode; keep source texture/alpha baking intact.
                        toon.BlendMode.Value = BlendMode.Cutout;
                        toon.AlphaClip.Value = 0.5f;
                        toon.ZWrite.Value = ZWrite.On;
                        toon.RenderQueue.Value = 2450;
                    }
                    if (info?.IsLilToon == true && info.UseOutline && info.OutlineDeleteMesh)
                        outlineSettings[toon] = info;
                }
            }
            else
            {
                UnityAsset asset = package.ByGuid(guid);
                UniLog.Warning($"Could not convert referenced Unity material: " +
                               $"{asset?.LogicalPath ?? guid} (guid {guid}).");
            }
        }

        profile?.Mark("build-materials");
        // FBX prefab variants keep their renderer hierarchy as stripped objects, so the prefab
        // doesn't contain normal SkinnedMeshRenderer documents to read. ModelImporter mappings
        // associate embedded FBX material names with Unity .mat assets; replace the imported
        // placeholder materials by that mapping before applying per-renderer prefab overrides.
        int assigned = 0;
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>())
        {
            Dictionary<string, string> fbxMaterialGuids = FbxMaterialGuidsForRenderer(root, renderer, avatar, sources);
            for (int i = 0; i < renderer.Materials.Count; i++)
            {
                IAssetProvider<FrooxEngine.Material> placeholder = renderer.Materials[i];
                string name = MaterialName((placeholder as Component)?.Slot?.Name);
                if (name != null &&
                    fbxMaterialGuids.TryGetValue(name, out string guid) &&
                    materialCache.TryGetValue(guid, out IAssetProvider<FrooxEngine.Material> material))
                {
                    renderer.Materials[i] = material;
                    assigned++;
                }
            }
        }

        // Composed FBXs can contain identically named renderers. Keep variant overrides on the
        // model they came from by matching both the slot name and its owning FBX.
        List<MeshRenderer> renderers = root.GetComponentsInChildren<MeshRenderer>().ToList();
        var assignedRendererSlots = new HashSet<Slot>();

        foreach (VrchatRendererMaterials rm in avatar.RendererMaterials)
        {
            MeshRenderer renderer = renderers.FirstOrDefault(candidate =>
                !assignedRendererSlots.Contains(candidate.Slot) &&
                VrchatSceneSetup.MatchesRenderer(root, candidate.Slot, rm, avatar, sources, authoredObjects, importedPaths));
            if (renderer == null)
            {
                continue;
            }
            assignedRendererSlots.Add(renderer.Slot);
            if (rm.HasMaterialSlotCount)
            {
                while (renderer.Materials.Count > rm.MaterialGuids.Count)
                    renderer.Materials.RemoveAt(renderer.Materials.Count - 1);
                while (renderer.Materials.Count < rm.MaterialGuids.Count) renderer.Materials.Add();
            }
            for (int i = 0; i < rm.MaterialGuids.Count; i++)
            {
                string guid = rm.MaterialGuids[i];
                IAssetProvider<FrooxEngine.Material> material = null;
                if (!rm.ClearedMaterialSlots.Contains(i) &&
                    (guid == null || !materialCache.TryGetValue(guid, out material)))
                {
                    continue;
                }
                while (renderer.Materials.Count <= i)
                {
                    renderer.Materials.Add();
                }
                renderer.Materials[i] = material;
                assigned++;
            }
        }
        UniLog.Log($"liltoonマテリアルを {materialCache.Count} 件生成し、{assigned} スロットに割り当てました。");
        await ApplyOutlineExclusions(root, assetsSlot, package, outlineSettings);

        // The FBX import created bare placeholder materials; drop the ones no renderer references now.
        var referenced = new HashSet<RefID>();
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>())
        {
            foreach (IAssetProvider<FrooxEngine.Material> material in renderer.Materials)
            {
                if (material != null)
                {
                    referenced.Add(material.ReferenceID);
                }
            }
        }
        int removed = 0;
        foreach (XiexeToonMaterial material in root.GetComponentsInChildren<XiexeToonMaterial>())
        {
            if (!referenced.Contains(material.ReferenceID) && !materialCache.ContainsValue(material))
            {
                material.Slot.Destroy();
                removed++;
            }
        }
        if (removed > 0)
        {
            UniLog.Log($"未使用の素マテリアルを {removed} 件削除しました。");
        }
    }

    private static string MaterialName(string slotName)
    {
        const string prefix = "Material: ";
        return slotName?.StartsWith(prefix, StringComparison.Ordinal) == true
            ? slotName[prefix.Length..]
            : slotName;
    }

    private static Dictionary<string, string> FbxMaterialGuidsForRenderer(Slot root, MeshRenderer renderer,
        VrchatAvatar avatar, IReadOnlyDictionary<Slot, string> sources)
    {
        string guid = VrchatSceneSetup.FbxGuidForSlot(root, renderer.Slot, avatar, sources);
        VrchatFbxAsset additional = avatar.AdditionalFbxs.FirstOrDefault(model =>
            string.Equals(model.Guid, guid, StringComparison.OrdinalIgnoreCase));
        return additional?.MaterialGuids ?? avatar.FbxMaterialGuids;
    }

    internal static async Task<IAssetProvider<FrooxEngine.Material>> BuildMaterial(
        Slot assetsSlot, LilToonInfo info,
        UnityPackage package, Dictionary<string, StaticTexture2D> textureCache,
        Dictionary<string, MetallicGlossResult> metallicGlossCache)
    {
        if (info == null)
        {
            return null;
        }

        Slot slot = assetsSlot.AddSlot($"Material: {info.Name}");
        if (info.IsFakeShadow)
        {
            // Match Resonite.UnitySDK's LilToonFakeShadowConverter. FakeShadow is a projected
            // helper overlay, so approximating it as a surface XiexeToon material is visibly wrong.
            UnlitMaterial clear = slot.AttachComponent<UnlitMaterial>();
            clear.TintColor.Value = new colorX(0f, 0f, 0f, 0f, ColorProfile.sRGB);
            clear.BlendMode.Value = BlendMode.Cutout;
            clear.AlphaCutoff.Value = 1f;
            clear.Sidedness.Value = Sidedness.Front;
            clear.Texture.Target = null;
            return clear;
        }

        XiexeToonMaterial material = slot.AttachComponent<XiexeToonMaterial>();

        // --- Alpha / culling / queue ---
        switch (info.AlphaMode)
        {
            case "cutout":
                material.BlendMode.Value = BlendMode.Cutout;
                material.AlphaClip.Value = info.Cutoff;
                material.ZWrite.Value = info.ZWrite ? ZWrite.On : ZWrite.Off;
                break;
            case "transparent":
                material.BlendMode.Value = BlendMode.Alpha;
                material.ZWrite.Value = info.ZWrite ? ZWrite.On : ZWrite.Off;
                break;
            case "premultiply":
                material.BlendMode.Value = BlendMode.Transparent;
                material.ZWrite.Value = info.ZWrite ? ZWrite.On : ZWrite.Off;
                break;
            case "additive":
                material.BlendMode.Value = BlendMode.Additive;
                material.ZWrite.Value = info.ZWrite ? ZWrite.On : ZWrite.Off;
                break;
            case "multiply":
                material.BlendMode.Value = BlendMode.Multiply;
                material.ZWrite.Value = info.ZWrite ? ZWrite.On : ZWrite.Off;
                break;
            default:
                material.BlendMode.Value = BlendMode.Opaque;
                material.ZWrite.Value = info.ZWrite ? ZWrite.On : ZWrite.Off;
                break;
        }
        if (info.RenderQueue >= 0)
        {
            material.RenderQueue.Value = info.RenderQueue;
        }
        material.Culling.Value = info.Cull switch
        {
            0 => Culling.Off,
            1 => Culling.Front,
            _ => Culling.Back,
        };
        material.ColorMask.Value = (ColorMask)(byte)info.ColorMask;

        // --- Base color + main texture ---
        material.Color.Value = ToColor(info.Color, ColorProfile.sRGB);
        material.MainTextureScale.Value = ToFloat2(info.MainTexScale);
        material.MainTextureOffset.Value = ToFloat2(info.MainTexOffset);
        var mainImporter = ReadTextureImporter(package.ByGuid(info.MainTexGuid));
        var mainSampler = ReadSampler(mainImporter);
        var bakePlan = LilToonMainTextureBakePlan.Create(info, guid => package.ByGuid(guid)?.HasContent == true,
            guid => package.ByGuid(guid)?.IsRenderTexture == true);
        var (mainTex, bakedMain) = await BakeMainLayers(assetsSlot, package, info, bakePlan);
        if (mainTex != null)
        {
            mainSampler.Apply(mainTex);
            material.Color.Value = ToColor(bakePlan.MaterialColorAfterBake(info.Color), ColorProfile.sRGB);
            material.MainTextureScale.Value = float2.One;
            material.MainTextureOffset.Value = ToFloat2(bakedMain.Offset);
        }
        else
        {
            mainTex = await GetTexture(assetsSlot, package, info.MainTexGuid, textureCache, "MainTex",
                importer: mainImporter);
        }
        if (mainTex != null)
        {
            material.MainTexture.Target = mainTex;
        }
        StaticTexture2D normal = await GetTexture(assetsSlot, package,
            info.UseNormalMap ? info.NormalMapGuid : null, textureCache, "NormalMap", isNormalMap: true);
        if (normal != null)
        {
            var uv = info.MapFromMainUv(info.NormalMapScale, info.NormalMapOffset);
            material.NormalMap.Target = normal;
            material.NormalMapScale.Value = ToFloat2(uv.Scale);
            material.NormalMapOffset.Value = ToFloat2(uv.Offset);
            material.NormalScale.Value = info.NormalScale;
        }

        material.Saturation.Value = 1f;
        if (info.UseReflection)
        {
            material.Metallic.Value = MathX.Clamp01(info.Metallic);
            material.SpecularIntensity.Value = info.ApplySpecular ? 1f : 0f;
            material.SpecularArea.Value = info.SpecularToon
                ? MathX.Clamp01(MathX.Max(info.Smoothness, 1f - info.SpecularBorder))
                : MathX.Clamp01(info.Smoothness);
            material.Glossiness.Value = info.ApplyReflection ? MathX.Clamp01(info.Smoothness) : 0f;
            MetallicGlossResult packed;
            if (info.IsLilToon)
                packed = await GetLilToonMetallicGlossTexture(assetsSlot, package, info, mainSampler, metallicGlossCache);
            else if (info.IsToonStandard || info.SmoothnessFromAlbedoAlpha || info.GlossMapGuid != null)
                packed = await GetMetallicGlossTexture(assetsSlot, package, info, metallicGlossCache);
            else
                packed = new MetallicGlossResult(await GetTexture(assetsSlot, package,
                    info.UseMetallicGlossMap ? info.MetallicGlossMapGuid : null, textureCache, "MetallicGlossMap"), null);
            material.Reflectivity.Value = MathX.Clamp01(packed.SpecularReflectance ?? info.Reflectance);
            StaticTexture2D metallicGloss = packed.Texture;
            if (metallicGloss != null)
            {
                var uv = info.MapFromMainUv(packed.Scale ?? info.MetallicGlossMapScale,
                    packed.Offset ?? info.MetallicGlossMapOffset);
                material.MetallicGlossMap.Target = metallicGloss;
                material.MetallicGlossMapScale.Value = ToFloat2(uv.Scale);
                material.MetallicGlossMapOffset.Value = ToFloat2(uv.Offset);
            }
        }
        else
        {
            material.Metallic.Value = 0f;
            material.Glossiness.Value = 0f;
            material.Reflectivity.Value = 0f;
            material.SpecularIntensity.Value = 0f;
        }
        material.UseVertexColors.Value = info.UseVertexColors;

        // --- Shadow ramp ---
        if (info.UseShadow)
        {
            material.ShadowRamp.Target = info.IsToonStandard
                ? await GetTexture(assetsSlot, package, info.ShadowRampGuid, textureCache, "ShadowRamp",
                    TextureWrapMode.Clamp)
                : await GenerateShadowRamp(assetsSlot, info);
            material.ShadowSharpness.Value = 0f;
            material.ShadowRim.Value = colorX.White;
            StaticTexture2D shadowMask = info switch
            {
                // Flat uses red to blend lighting directions and leaves shadow strength at its scalar value.
                { IsToonStandard: true } or { IsLilToon: true, ShadowMaskType: LilToonShadowMaskType.Flat } => null,
                { IsLilToon: true } => await GetLilToonUv0Mask(assetsSlot, package, info, info.ShadowStrengthMaskGuid,
                    "ShadowStrengthMask", mainSampler, textureCache, useAlpha: info.ShadowMaskType == LilToonShadowMaskType.Sdf),
                _ => await GetTexture(assetsSlot, package, info.ShadowStrengthMaskGuid, textureCache, "ShadowStrengthMask")
            };
            shadowMask ??= await GetWhiteTexture(assetsSlot, textureCache);
            material.ShadowRampMask.Target = shadowMask;
            material.ShadowRampMaskScale.Value = info.IsLilToon ? float2.One : ToFloat2(info.ShadowStrengthMaskScale);
            material.ShadowRampMaskOffset.Value = info.IsLilToon ? float2.Zero : ToFloat2(info.ShadowStrengthMaskOffset);

            StaticTexture2D occlusion = info.IsLilToon
                ? await GetLilToonLinearRepeatMask(assetsSlot, package, info.ShadowBorderMaskGuid, textureCache, "ShadowBorderMask")
                : await GetTexture(assetsSlot, package, info.ShadowBorderMaskGuid, textureCache, "ShadowBorderMask");
            if (occlusion != null)
            {
                material.OcclusionMap.Target = occlusion;
                material.OcclusionMapScale.Value = ToFloat2(info.IsLilToon ? info.MainTexScale : info.ShadowBorderMaskScale);
                material.OcclusionMapOffset.Value = ToFloat2(info.IsLilToon ? info.MainTexOffset : info.ShadowBorderMaskOffset);
            }
            material.OcclusionColor.Value = ToColor(LerpColor(Vec4.One, info.ShadowColor,
                MathX.Clamp01(info.ShadowStrength)), ColorProfile.sRGB);
        }
        else
        {
            material.ShadowRamp.Target = null;
            material.ShadowSharpness.Value = 0f;
        }

        string occlusionMapGuid = info.UseOcclusionMap ? info.OcclusionMapGuid : null;
        StaticTexture2D genericOcclusion = info.IsLilToon
            ? await GetTexture(assetsSlot, package, occlusionMapGuid, textureCache, "OcclusionMap")
            : await GetChannelTexture(assetsSlot, package, occlusionMapGuid, info.OcclusionMapChannel,
                info.OcclusionStrength, textureCache, "OcclusionMap");
        if (genericOcclusion != null)
        {
            material.OcclusionMap.Target = genericOcclusion;
            material.OcclusionMapScale.Value = ToFloat2(info.OcclusionMapScale);
            material.OcclusionMapOffset.Value = ToFloat2(info.OcclusionMapOffset);
        }

        if (info.UseRim)
        {
            material.RimColor.Value = ToColor(info.RimColor, ColorProfile.sRGB);
            material.RimIntensity.Value = info.RimIntensity;
            material.RimRange.Value = MathX.Clamp01(info.RimRange);
            material.RimSharpness.Value = MathX.Clamp01(info.RimSharpness);
            material.RimAlbedoTint.Value = MathX.Clamp01(info.RimAlbedoTint);
        }
        else
        {
            // lilToon's rim model cannot be represented reliably by XiexeToon. Match
            // Resonite.UnitySDK by leaving rim conversion disabled.
            material.RimIntensity.Value = 0f;
        }

        // --- Emission ---
        if (info.UseEmission)
        {
            float emissionScale = info.IsLilToon
                ? MathX.Clamp01(info.EmissionBlend) * info.EmissionColor.W *
                  MathX.Lerp(1f, 0.375f, MathX.Clamp01(info.EmissionFluorescence))
                : info.IsToonStandard ? info.EmissionStrength : 1f;
            var emissionColor = info.IsToonStandard ? LinearColor(info.EmissionColor) : info.EmissionColor;
            var emissionTint = new Vec4(emissionColor.X * emissionScale, emissionColor.Y * emissionScale,
                emissionColor.Z * emissionScale, emissionColor.W);
            material.EmissionColor.Value = ToColor(emissionTint,
                info.IsLilToon || info.IsToonStandard ? ColorProfile.Linear : ColorProfile.sRGB);

            var (emission, emissionOffset) = info.IsLilToon
                ? await BakeEmissionMap(assetsSlot, package, info, bakedMain, textureCache)
                : default;
            // Mask/main/white fallbacks use UV0, independently of the emission map's selector.
            material.EmissionUV.Value = 0;
            if (emission != null)
            {
                material.EmissionMapScale.Value = float2.One;
                material.EmissionMapOffset.Value = ToFloat2(emissionOffset);
            }
            else if (info.EmissionMapGuid != null)
            {
                emission = info.IsLilToon
                    ? await GetProcessedColorTexture(assetsSlot, package, info.EmissionMapGuid,
                        textureCache, "EmissionMap")
                    : await GetTexture(assetsSlot, package, info.EmissionMapGuid,
                        textureCache, "EmissionMap");
                material.EmissionMapScale.Value = ToFloat2(info.EmissionMapScale);
                material.EmissionMapOffset.Value = ToFloat2(info.EmissionMapOffset);
                if (emission != null)
                {
                    // Xiexe supports only UV0/UV1. Passing lilToon's UV2/UV3/Rim modes
                    // through would silently sample UV1 instead of the requested coordinates.
                    if (info.EmissionMapUVMode is 0 or 1)
                        material.EmissionUV.Value = info.EmissionMapUVMode;
                    else
                        UniLog.Warning($"Emission map on {info.Name} uses unsupported UV mode " +
                            $"{info.EmissionMapUVMode}; XiexeToon supports UV0/UV1 only. Using UV0.");
                }
            }
            if (emission == null && info.EmissionBlendMaskGuid != null)
            {
                emission = await GetProcessedColorTexture(assetsSlot, package, info.EmissionBlendMaskGuid,
                    textureCache, "EmissionBlendMask", modulationStrength: 1f);
                material.EmissionMapScale.Value = ToFloat2(info.EmissionBlendMaskScale);
                material.EmissionMapOffset.Value = ToFloat2(info.EmissionBlendMaskOffset);
            }
            if (emission == null && info.EmissionMainStrength > 0f && info.MainTexGuid != null &&
                     package.ByGuid(info.MainTexGuid)?.IsRenderTexture != true)
            {
                emission = await GetProcessedColorTexture(assetsSlot, package, info.MainTexGuid,
                    textureCache, "EmissionMainTexture", modulationStrength: MathX.Clamp01(info.EmissionMainStrength));
                material.EmissionMapScale.Value = ToFloat2(info.MainTexScale);
                material.EmissionMapOffset.Value = ToFloat2(info.MainTexOffset);
            }
            if (emission == null)
            {
                emission = await GetWhiteTexture(assetsSlot, textureCache);
                material.EmissionMapScale.Value = float2.One;
                material.EmissionMapOffset.Value = float2.Zero;
            }
            material.EmissionMap.Target = emission;
        }

        // --- Outline ---
        if (info.UseOutline)
        {
            material.Outline.Value = info.OutlineLit
                ? XiexeToonMaterial.OutlineStyle.Lit
                : XiexeToonMaterial.OutlineStyle.Emissive;
            material.OutlineAlbedoTint.Value = info.OutlineAlbedoTint;
            // lilToon and XiexeToon both use the serialized outline width directly.
            material.OutlineWidth.Value = info.OutlineWidth;
            material.OutlineColor.Value = ToColor(info.OutlineColor, ColorProfile.sRGB);
            StaticTexture2D mask = info.IsToonStandard
                ? await GetChannelTexture(assetsSlot, package, info.OutlineMaskGuid,
                    info.OutlineMaskChannel, 1f, textureCache, "OutlineMask")
                : info.IsLilToon ? await GetLilToonUv0Mask(assetsSlot, package, info, info.OutlineMaskGuid,
                    "OutlineMask", LinearRepeatSampler, textureCache)
                : await GetTexture(assetsSlot, package, info.OutlineMaskGuid, textureCache, "OutlineMask");
            if (mask != null)
            {
                material.OutlineMask.Target = mask;
            }
        }
        else
        {
            material.Outline.Value = XiexeToonMaterial.OutlineStyle.None;
        }

        // --- Matcap ---
        if (info.UseMatcap && info.MatcapBlendMode == 1 && info.MatcapBlendMaskGuid == null)
        {
            StaticTexture2D matcap = info.IsToonStandard
                ? await GetTexture(assetsSlot, package, info.MatcapGuid, textureCache, "Matcap")
                : await GetProcessedColorTexture(assetsSlot, package, info.MatcapGuid, textureCache, "Matcap");
            if (info.IsToonStandard && info.MatcapGuid == null)
                matcap = await GetWhiteTexture(assetsSlot, textureCache);
            if (matcap != null)
            {
                material.Matcap.Target = matcap;
                float matcapScale = info.MatcapBlend * info.MatcapColor.W;
                Vec4 tint = new(info.MatcapColor.X * matcapScale, info.MatcapColor.Y * matcapScale,
                    info.MatcapColor.Z * matcapScale, info.MatcapColor.W);
                material.MatcapTint.Value = ToColor(tint, info.IsToonStandard ? ColorProfile.Linear : ColorProfile.sRGB);
            }
        }

        return material;
    }

    internal static LilToonInfo ResolveMaterialInfo(string guid, UnityPackage package) =>
        ResolveMaterialInfo(guid, package, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    private static LilToonInfo ResolveMaterialInfo(string guid, UnityPackage package, HashSet<string> resolving)
    {
        if (string.IsNullOrEmpty(guid) || !resolving.Add(guid))
        {
            return null;
        }

        UnityAsset matAsset = package.ByGuid(guid);
        if (matAsset?.HasContent != true)
        {
            return null;
        }
        YamlDocument matDoc = package.ReadScene(matAsset).Documents.Values.FirstOrDefault(d => d.TypeName == "Material");
        if (matDoc == null)
        {
            return null;
        }

        LilToonInfo parent = null;
        string parentGuid = matDoc.Root?["m_Parent"]?.Guid;
        if (!string.IsNullOrEmpty(parentGuid) && parentGuid != "0000000000000000f000000000000000")
        {
            parent = ResolveMaterialInfo(parentGuid, package, resolving);
        }

        var shader = matDoc.Root?["m_Shader"];
        string shaderGuid = shader?.Guid;
        var shaderAsset = package.ByGuid(shaderGuid);
        string shaderSource = package.ReadText(shaderAsset);
        string shaderName = ShaderPropertyFallbackConverter.ReadShaderName(shaderSource) ?? LilToonShaders.NameForGuid(shaderGuid);
        var reference = (Guid: shaderGuid, FileId: shader?.FileID ?? 0);
        bool inheritsShader = parent != null && (reference == default ||
            (reference.FileId == parent.ShaderReference.FileId &&
             string.Equals(reference.Guid, parent.ShaderReference.Guid, StringComparison.OrdinalIgnoreCase)));
        LilToonInfo info;
        if (inheritsShader ? parent.IsLilToon : LilToonConverter.IsLilToon(matDoc, shaderName))
        {
            bool outline = LilToonShaders.DefaultsForName(shaderName) == null &&
                Path.GetFileNameWithoutExtension(shaderAsset?.LogicalPath)?.Contains("Outline", StringComparison.OrdinalIgnoreCase) == true;
            info = LilToonConverter.Parse(matDoc, parent, outline, false, shaderName);
        }
        else if (inheritsShader ? parent.IsToonStandard : ToonStandardConverter.IsToonStandard(matDoc, shaderName))
        {
            bool outline = inheritsShader ? parent.UseOutline : ToonStandardConverter.IsOutline(matDoc, shaderName);
            info = ToonStandardConverter.Parse(matDoc, parent, outline);
        }
        else if (inheritsShader ? parent.IsMobileToonLit : MobileToonLitConverter.IsMobileToonLit(matDoc, shaderName))
        {
            info = MobileToonLitConverter.Parse(matDoc, parent);
        }
        else
        {
            info = ShaderPropertyFallbackConverter.Parse(matDoc, parent, shaderSource);
        }
        info.ShaderReference = inheritsShader ? parent.ShaderReference : reference;
        return info;
    }

    private static colorX ToColor(Vec4 c, ColorProfile profile) => new(c.X, c.Y, c.Z, c.W, profile);
    private static float2 ToFloat2(System.Numerics.Vector2 value) => new(value.X, value.Y);

    private static Vec4 LerpColor(Vec4 from, Vec4 to, float amount) =>
        new(MathX.Lerp(from.X, to.X, amount), MathX.Lerp(from.Y, to.Y, amount),
            MathX.Lerp(from.Z, to.Z, amount), MathX.Lerp(from.W, to.W, amount));

    // ---------------------------------------------------------------- shadow ramp

    private static async Task<StaticTexture2D> GenerateShadowRamp(Slot assetsSlot, LilToonInfo info)
    {
        Engine engine = assetsSlot.Engine;
        await default(ToBackground);
        Bitmap2D bitmap = BakeShadowRamp(info);
        Uri uri = await engine.LocalDB.SaveAssetAsync(bitmap);
        await default(ToWorld);

        Slot rampSlot = assetsSlot.AddSlot($"ShadowRamp {info.Name}");
        StaticTexture2D texture = rampSlot.AttachComponent<StaticTexture2D>();
        texture.URL.Value = uri;
        texture.Uncompressed.Value = true;
        texture.WrapMode = TextureWrapMode.Clamp;
        return texture;
    }

    internal static Bitmap2D BakeShadowRamp(LilToonInfo info)
    {
        bool lilToonRamp = info.IsLilToon && !info.IsLilToonLite;
        int width = lilToonRamp ? 128 : 256;
        const int height = 256;
        var bitmap = new Bitmap2D(width, height, TextureFormat.RGBA32, mipmaps: false, ColorProfile.sRGB);

        for (int x = 0; x < width; x++)
        {
            color pixel = lilToonRamp
                ? SampleLilToonShadow(info, (x + 0.5f) / width)
                : SampleSingleShadow(info, x / (width - 1f));
            for (int y = 0; y < height; y++)
            {
                // Bitmap2D row zero is the top of the saved image, sampled at V=1 by XiexeToon.
                float mask = 1f - y / (height - 1f);
                var maskedPixel = new color(
                    MathX.Lerp(1f, pixel.r, mask),
                    MathX.Lerp(1f, pixel.g, mask),
                    MathX.Lerp(1f, pixel.b, mask),
                    1f);
                if (lilToonRamp)
                    maskedPixel = new color(ToSrgb(maskedPixel.r), ToSrgb(maskedPixel.g), ToSrgb(maskedPixel.b), 1f);
                bitmap.SetPixel(x, y, in maskedPixel);
            }
        }
        return bitmap;
    }

    // Two-shadow ramp adapted from lilToon 2.4.1, ltspass_bakeramp.shader.
    // Copyright (c) 2020-present lilxyzw, MIT. See THIRD-PARTY-NOTICES.md.
    internal static color SampleLilToonShadow(LilToonInfo info, float light)
    {
        float Transition(float border, float blur, float extraRange = 0f)
        {
            float start = Math.Clamp(border - blur * 0.5f - extraRange, 0f, 1f);
            float end = Math.Clamp(border + blur * 0.5f, 0f, 1f);
            return end > start ? Math.Clamp((light - start) / (end - start), 0f, 1f)
                : light >= end ? 1f : 0f;
        }
        float secondWeight = (1f - Transition(info.Shadow2ndBorder, info.Shadow2ndBlur)) * info.Shadow2ndColor.W;
        Vec4 shade = Vec4.Lerp(LinearColor(info.ShadowColor), LinearColor(info.Shadow2ndColor), secondWeight);
        float edge = Transition(info.ShadowBorder, info.ShadowBlur, info.ShadowBorderRange);
        shade += (Vec4.One - shade) * LinearColor(info.ShadowBorderColor) * edge;
        float strength = (1f - Transition(info.ShadowBorder, info.ShadowBlur)) * info.ShadowStrength;
        Vec4 result = Vec4.Lerp(Vec4.One, shade, strength);
        return new color(result.X, result.Y, result.Z, 1f);
    }

    private static color SampleSingleShadow(LilToonInfo info, float light)
    {
        float lo = info.ShadowBorder - info.ShadowBlur * 0.5f;
        float hi = info.ShadowBorder + info.ShadowBlur * 0.5f;
        float t = hi - lo < 1e-5f ? (light >= hi ? 1f : 0f) : MathX.Clamp01((light - lo) / (hi - lo));
        float lit = t * t * (3f - 2f * t);
        Vec4 tint = LerpColor(Vec4.One, info.ShadowColor, info.ShadowStrength);
        Vec4 result = LerpColor(tint, Vec4.One, lit);
        return new color(result.X, result.Y, result.Z, 1f);
    }

    // ---------------------------------------------------------------- texture import

    private static async Task<StaticTexture2D> GetTexture(Slot assetsSlot, UnityPackage package, string guid,
        Dictionary<string, StaticTexture2D> cache, string label, TextureWrapMode? wrapMode = null,
        bool isNormalMap = false, BakeSampler? sampler = null, YamlNode importer = null)
    {
        if (string.IsNullOrEmpty(guid))
        {
            return null;
        }
        UnityAsset asset = package.ByGuid(guid);
        importer ??= ReadTextureImporter(asset);
        var sampling = sampler ?? ReadSampler(importer);
        if (wrapMode.HasValue)
            sampling = sampling with { WrapU = (int)wrapMode.Value, WrapV = (int)wrapMode.Value };
        var profile = isNormalMap ? ColorProfile.Linear : ReadTextureProfile(importer);
        string cacheKey = $"{guid}|raw|{sampling}|{profile}|{isNormalMap}";
        if (cache.TryGetValue(cacheKey, out StaticTexture2D cached))
        {
            return cached;
        }
        cache[cacheKey] = null;
        if (asset?.IsRenderTexture == true) return null;
        if (asset?.HasContent != true)
        {
            UniLog.Warning($"テクスチャ(guid {guid}, {label})がパッケージに見つかりません。");
            return null;
        }

        Engine engine = assetsSlot.Engine;
        Uri uri = null;
        try
        {
            await default(ToBackground);
            string extension = Path.GetExtension(asset.LogicalPath);
            if (string.IsNullOrEmpty(extension))
            {
                extension = ".png";
            }
            string tempFile = engine.LocalDB.GetTempFilePath(extension);
            File.Copy(asset.DiskPath, tempFile, overwrite: true);
            uri = await engine.LocalDB.ImportLocalAssetAsync(tempFile, LocalDB.ImportLocation.Move);
        }
        catch (Exception ex)
        {
            UniLog.Warning($"テクスチャの取り込みに失敗しました ({label}, guid {guid}): {ex.Message}");
        }
        await default(ToWorld);
        if (uri == null)
        {
            return null;
        }
        Slot textureSlot = assetsSlot.AddSlot($"{label}: {Path.GetFileNameWithoutExtension(asset.LogicalPath)}");
        StaticTexture2D texture = textureSlot.AttachComponent<StaticTexture2D>();
        texture.IsNormalMap.Value = isNormalMap;
        sampling.Apply(texture);
        texture.PreferredProfile.Value = profile;
        texture.URL.Value = uri;
        cache[cacheKey] = texture;
        return texture;
    }

    private static async Task<StaticTexture2D> GetChannelTexture(Slot assetsSlot, UnityPackage package,
        string guid, int channel, float strength, Dictionary<string, StaticTexture2D> cache, string label)
    {
        if (string.IsNullOrEmpty(guid))
        {
            return null;
        }

        channel = Math.Clamp(channel, 0, 3);
        strength = MathX.Clamp01(strength);
        string cacheKey = $"{guid}|channel-{channel}|strength-{strength:R}";
        if (cache.TryGetValue(cacheKey, out StaticTexture2D cached))
        {
            return cached;
        }
        cache[cacheKey] = null;

        UnityAsset asset = package.ByGuid(guid);
        if (asset?.IsRenderTexture == true) return null;
        if (asset?.HasContent != true)
        {
            UniLog.Warning($"{label} texture (guid {guid}) was not found in the Unity package.");
            return null;
        }

        Engine engine = assetsSlot.Engine;
        Uri uri = null;
        BakeSampler sampler = default;
        try
        {
            await default(ToBackground);
            var importer = ReadTextureImporter(asset);
            sampler = ReadSampler(importer);
            Bitmap2D bitmap = DecodeBitmap(asset, importer);
            var output = new Bitmap2D(bitmap.Size.x, bitmap.Size.y, TextureFormat.RGBA32,
                mipmaps: false, ColorProfile.Linear);
            for (int y = 0; y < bitmap.Size.y; y++)
            {
                for (int x = 0; x < bitmap.Size.x; x++)
                {
                    float value = LinearChannel(bitmap.GetPixel(x, y), channel, bitmap.Profile);
                    value = MathX.Lerp(1f, value, strength);
                    var pixel = new color(value, value, value, 1f);
                    output.SetPixel(x, y, in pixel);
                }
            }
            uri = await engine.LocalDB.SaveAssetAsync(output);
        }
        catch (Exception ex)
        {
            UniLog.Warning($"Failed to extract {label} channel (guid {guid}): {ex.Message}");
        }
        await default(ToWorld);
        if (uri == null)
        {
            return null;
        }

        Slot textureSlot = assetsSlot.AddSlot($"{label}: {Path.GetFileNameWithoutExtension(asset.LogicalPath)}");
        StaticTexture2D texture = textureSlot.AttachComponent<StaticTexture2D>();
        texture.PreferredProfile.Value = ColorProfile.Linear;
        sampler.Apply(texture);
        texture.URL.Value = uri;
        cache[cacheKey] = texture;
        return texture;
    }

    internal readonly record struct MetallicGlossResult(
        StaticTexture2D Texture, float? SpecularReflectance, Vec2? Scale = null, Vec2? Offset = null);

    private static async Task<MetallicGlossResult> GetMetallicGlossTexture(Slot assetsSlot,
        UnityPackage package, LilToonInfo info, Dictionary<string, MetallicGlossResult> cache)
    {
        bool useSpecularReflectance = info.IsSpecularWorkflow && info.UseSpecGlossMap &&
            info.SpecGlossMapGuid != null;
        if (info.MetallicMapGuid == null && info.GlossMapGuid == null && !useSpecularReflectance)
        {
            return default;
        }

        string cacheKey = $"{info.MetallicMapGuid}|{info.MetallicMapChannel}|" +
            $"{info.MetallicMapScale.X:R},{info.MetallicMapScale.Y:R}|" +
            $"{info.MetallicMapOffset.X:R},{info.MetallicMapOffset.Y:R}|" +
            $"{info.GlossMapGuid}|{info.GlossMapChannel}|" +
            $"{info.GlossMapScale.X:R},{info.GlossMapScale.Y:R}|" +
            $"{info.GlossMapOffset.X:R},{info.GlossMapOffset.Y:R}|" +
            $"{info.MetallicGlossMapScale.X:R},{info.MetallicGlossMapScale.Y:R}|" +
            $"{info.MetallicGlossMapOffset.X:R},{info.MetallicGlossMapOffset.Y:R}|metallic-gloss";
        cacheKey += useSpecularReflectance
            ? $"|{info.SpecGlossMapGuid}|" +
              $"{info.SpecGlossMapScale.X:R},{info.SpecGlossMapScale.Y:R}|" +
              $"{info.SpecGlossMapOffset.X:R},{info.SpecGlossMapOffset.Y:R}|specular-reflectance"
            : "|no-specular-reflectance";
        if (cache.TryGetValue(cacheKey, out MetallicGlossResult cached))
        {
            return cached;
        }

        UnityAsset metallicAsset = package.ByGuid(info.MetallicMapGuid);
        UnityAsset glossAsset = package.ByGuid(info.GlossMapGuid);
        UnityAsset specularAsset = package.ByGuid(useSpecularReflectance ? info.SpecGlossMapGuid : null);
        Engine engine = assetsSlot.Engine;
        Uri uri = null;
        float? specularReflectance = null;
        try
        {
            await default(ToBackground);
            Bitmap2D metallic = DecodeBitmap(metallicAsset);
            Bitmap2D gloss = glossAsset == metallicAsset ? metallic : DecodeBitmap(glossAsset);
            Bitmap2D specular = !useSpecularReflectance
                ? null
                : string.Equals(info.SpecGlossMapGuid, info.GlossMapGuid,
                    StringComparison.OrdinalIgnoreCase)
                    ? gloss
                    : DecodeBitmap(specularAsset);
            if (specular != null)
            {
                specularReflectance = AverageSpecularReflectance(specular,
                    info.SpecGlossMapScale, info.SpecGlossMapOffset);
            }

            if (metallic != null || gloss != null)
            {
                int width = Math.Max(metallic?.Size.x ?? 1, gloss?.Size.x ?? 1);
                int height = Math.Max(metallic?.Size.y ?? 1, gloss?.Size.y ?? 1);
                var output = new Bitmap2D(width, height, TextureFormat.RGBA32, mipmaps: false,
                    ColorProfile.Linear);
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        float metallicValue = SampleChannel(metallic, x, y, width, height,
                            info.MetallicMapChannel, info.MetallicMapScale, info.MetallicMapOffset,
                            info.MetallicGlossMapScale, info.MetallicGlossMapOffset);
                        float glossValue = SampleChannel(gloss, x, y, width, height,
                            info.GlossMapChannel, info.GlossMapScale, info.GlossMapOffset,
                            info.MetallicGlossMapScale, info.MetallicGlossMapOffset);
                        var pixel = new color(metallicValue, metallicValue, metallicValue, glossValue);
                        output.SetPixel(x, y, in pixel);
                    }
                }
                uri = await engine.LocalDB.SaveAssetAsync(output);
            }
            else if (specular == null)
            {
                throw new InvalidDataException("No source texture was found in the Unity package.");
            }
        }
        catch (Exception ex)
        {
            UniLog.Warning($"Failed to combine Toon Standard metallic/gloss textures: {ex.Message}");
        }
        await default(ToWorld);
        StaticTexture2D texture = null;
        if (uri != null)
        {
            Slot textureSlot = assetsSlot.AddSlot($"MetallicGlossMap: {info.Name}");
            texture = textureSlot.AttachComponent<StaticTexture2D>();
            texture.PreferredProfile.Value = ColorProfile.Linear;
            texture.URL.Value = uri;
        }
        if (texture == null && !specularReflectance.HasValue)
        {
            return default;
        }
        var result = new MetallicGlossResult(texture, specularReflectance);
        cache[cacheKey] = result;
        return result;
    }

    private static Bitmap2D DecodeBitmap(UnityAsset asset) => DecodeBitmap(asset, ReadTextureImporter(asset));

    private static Bitmap2D DecodeBitmap(UnityAsset asset, YamlNode importer)
    {
        if (asset?.HasContent != true || asset.IsRenderTexture)
        {
            return null;
        }
        using FileStream source = File.OpenRead(asset.DiskPath);
        var bitmap = TextureDecoder.Decode(source, Path.GetExtension(asset.LogicalPath), generateMipMaps: false)
            ?? throw new InvalidDataException($"Could not decode texture '{asset.LogicalPath}' ({asset.Guid}).");
        bitmap.ReinterpretProfile(ReadTextureProfile(importer));
        return bitmap;
    }

    private static float SampleChannel(Bitmap2D bitmap, int x, int y, int width, int height, int channel,
        Vec2 sourceScale, Vec2 sourceOffset, Vec2 outputScale, Vec2 outputOffset)
    {
        if (bitmap == null)
        {
            return 1f;
        }

        return LinearChannel(SamplePixel(bitmap, x, y, width, height,
            sourceScale, sourceOffset, outputScale, outputOffset), Math.Clamp(channel, 0, 3), bitmap.Profile);
    }

    private static color SamplePixel(Bitmap2D bitmap, int x, int y, int width, int height,
        Vec2 sourceScale, Vec2 sourceOffset, Vec2 outputScale, Vec2 outputOffset)
    {
        float outputU = (x + 0.5f) / width;
        float outputV = (y + 0.5f) / height;
        float sourceU = TransformUv(outputU, sourceScale.X, sourceOffset.X,
            outputScale.X, outputOffset.X);
        float sourceV = TransformUv(outputV, sourceScale.Y, sourceOffset.Y,
            outputScale.Y, outputOffset.Y);
        int sourceX = WrappedPixel(sourceU, bitmap.Size.x);
        int sourceY = WrappedPixel(sourceV, bitmap.Size.y);
        return bitmap.GetPixel(sourceX, sourceY);
    }

    private static float AverageSpecularReflectance(Bitmap2D bitmap, Vec2 scale, Vec2 offset)
    {
        double total = 0d;
        for (int y = 0; y < bitmap.Size.y; y++)
        {
            for (int x = 0; x < bitmap.Size.x; x++)
            {
                color pixel = SamplePixel(bitmap, x, y, bitmap.Size.x, bitmap.Size.y,
                    scale, offset, Vec2.One, Vec2.Zero);
                float reflectance = Math.Max(pixel.r, Math.Max(pixel.g, pixel.b));
                total += bitmap.Profile == ColorProfile.sRGB ? ToLinear(reflectance) : reflectance;
            }
        }
        return (float)(total / (bitmap.Size.x * (double)bitmap.Size.y));
    }

    private static float TransformUv(float outputUv, float sourceScale, float sourceOffset,
        float outputScale, float outputOffset)
    {
        if (MathF.Abs(outputScale) < 1e-6f)
        {
            return sourceOffset;
        }
        float materialUv = (outputUv - outputOffset) / outputScale;
        return materialUv * sourceScale + sourceOffset;
    }

    private static int WrappedPixel(float uv, int size)
    {
        float wrapped = uv - MathF.Floor(uv);
        return Math.Min(size - 1, (int)(wrapped * size));
    }

    private static float LinearChannel(color pixel, int channel, ColorProfile profile)
    {
        if (channel == 3) return pixel.a;
        float value = channel switch { 1 => pixel.g, 2 => pixel.b, _ => pixel.r };
        return profile == ColorProfile.sRGB ? ToLinear(value) : value;
    }

    private static async Task<StaticTexture2D> GetProcessedColorTexture(Slot assetsSlot, UnityPackage package,
        string guid, Dictionary<string, StaticTexture2D> cache, string label, float? modulationStrength = null)
    {
        if (string.IsNullOrEmpty(guid))
        {
            return null;
        }

        string cacheKey = modulationStrength.HasValue ? $"{guid}|emission-multiplier|{modulationStrength:R}" : $"{guid}|rgb-times-alpha";
        if (cache.TryGetValue(cacheKey, out StaticTexture2D cached))
        {
            return cached;
        }
        cache[cacheKey] = null;

        UnityAsset asset = package.ByGuid(guid);
        if (asset?.IsRenderTexture == true) return null;
        if (asset?.HasContent != true)
        {
            UniLog.Warning($"{label} texture (guid {guid}) was not found in the Unity package.");
            return null;
        }

        Engine engine = assetsSlot.Engine;
        Uri uri = null;
        ColorProfile profile = ColorProfile.sRGB;
        try
        {
            await default(ToBackground);
            Bitmap2D bitmap = DecodeBitmap(asset);
            if (modulationStrength is float strength)
                bitmap = BakeEmissionMultiplier(bitmap, bitmap.Profile == ColorProfile.sRGB, strength);
            else
                MultiplyRgbByAlpha(bitmap);
            profile = bitmap.Profile;
            uri = await engine.LocalDB.SaveAssetAsync(bitmap);
        }
        catch (Exception ex)
        {
            UniLog.Warning($"Failed to post-process {label} texture (guid {guid}): {ex.Message}");
        }
        await default(ToWorld);
        if (uri == null)
        {
            return null;
        }

        Slot textureSlot = assetsSlot.AddSlot($"{label}: {Path.GetFileNameWithoutExtension(asset.LogicalPath)}");
        StaticTexture2D texture = textureSlot.AttachComponent<StaticTexture2D>();
        texture.PreferredProfile.Value = profile;
        texture.URL.Value = uri;
        cache[cacheKey] = texture;
        return texture;
    }

    private static void MultiplyRgbByAlpha(Bitmap2D bitmap)
    {
        for (int y = 0; y < bitmap.Size.y; y++)
        {
            for (int x = 0; x < bitmap.Size.x; x++)
            {
                color pixel = bitmap.GetPixel(x, y);
                var processed = new color(pixel.r * pixel.a, pixel.g * pixel.a, pixel.b * pixel.a, pixel.a);
                bitmap.SetPixel(x, y, in processed);
            }
        }
    }

    private static async Task<StaticTexture2D> GetWhiteTexture(Slot assetsSlot, Dictionary<string, StaticTexture2D> cache)
    {
        const string key = "__liltoon_white";
        if (cache.TryGetValue(key, out StaticTexture2D cached))
        {
            return cached;
        }

        Engine engine = assetsSlot.Engine;
        await default(ToBackground);
        var bitmap = new Bitmap2D(1, 1, TextureFormat.RGBA32, mipmaps: false, ColorProfile.sRGB);
        bitmap.SetPixel(0, 0, color.White);
        Uri uri = await engine.LocalDB.SaveAssetAsync(bitmap);
        await default(ToWorld);

        Slot textureSlot = assetsSlot.AddSlot("LilToon White");
        StaticTexture2D texture = textureSlot.AttachComponent<StaticTexture2D>();
        texture.URL.Value = uri;
        texture.Uncompressed.Value = true;
        cache[key] = texture;
        return texture;
    }
}
