using System.Numerics;
using Elements.Assets;
using Elements.Core;
using FrooxEngine;
using FrooxEngine.Store;
using Renderite.Shared;
using SkyFrost.Base;
using VrmToResonitePackage;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;

internal static class EmissionBakeChecks
{
    public static async Task Run(Slot parent, string temp)
    {
        string folder = Path.Combine(temp, "EmissionBakeFixtures");
        Directory.CreateDirectory(Path.Combine(folder, "Assets"));
        Directory.CreateDirectory(Path.Combine(folder, "ProjectSettings"));
        string white = Texture(true, color.White, color.White);
        // Red is zero in the hue-corrected main. Vary it in the four-texel multiplier to exercise upsampling.
        string wideMultiplier = Texture(true, color.White, new color(0, 1, 1, 1), color.White, new color(0, 1, 1, 1));
        color[] bands = { new(1, 0, 0, 1), new(0, 1, 0, 1), new(0, 0, 1, 1), color.White };
        string rows = SaveTexture(true, 1, bands);
        string red = Texture(true, new color(1, 0, 0, 1));
        string stripes = Texture(true, new color(0, 1, 0, 1), new color(1, 0, 0, 1));
        string main = Texture(true, new color(0, 0, 1, 1), color.White);
        string halfBlack = Texture(true, new color(0, 0, 0, 0.5f));
        string halfWhite = Texture(true, new color(1, 1, 1, 0.5f));
        string grayLinear = Texture(false, new color(0.5f, 0.5f, 0.5f, 1));
        string graySrgb = Texture(true, new color(0.5f, 0.5f, 0.5f, 1));
        string mirrored = WrappedTexture(2), clamped = WrappedTexture(1), mirrorOnce = WrappedTexture(3);
        string translucent = Texture(false, new color(0, 0, 0, 0.5f), new color(0.5f, 0.5f, 0.5f, 1));
        File.AppendAllText(Path.Combine(folder, "Assets", translucent + ".png.meta"), "    wrapU: 1\n");
        string corrupt = Guid.NewGuid().ToString("N");
        string corruptPath = Path.Combine(folder, "Assets", "Corrupt.png");
        File.WriteAllText(corruptPath, "invalid image");
        File.WriteAllText(corruptPath + ".meta", "guid: " + corrupt);
        string baseMaterial = Material("Base", $$"""
              m_Floats:
              - _lilToonVersion: 44
              - _UseEmission: 1
              - _EmissionBlend: 0.5
              m_Colors:
              - _EmissionColor: {r: 0.4, g: 0.8, b: 1, a: 0.5}
              m_TexEnvs:
              - _EmissionMap:
                  m_Texture: {fileID: 2800000, guid: {{white}}}
                  m_Scale: {x: 2, y: 3}
                  m_Offset: {x: 0.1, y: 0.2}
              - _EmissionBlendMask:
                  m_Texture: {fileID: 2800000, guid: {{stripes}}}
                  m_Scale: {x: 2, y: 1}
                  m_Offset: {x: 0.25, y: 0}
            """);
        string inherited = Material("Inherited", "  m_Floats: []", baseMaterial);
        string DirectEmission(string name, bool srgb)
        {
            string image = Texture(srgb, new color(0.5f, 0.25f, 0.75f, 0.5f));
            return Material(name, $$"""
                  m_TexEnvs:
                  - _EmissionMap:
                      m_Texture: {fileID: 2800000, guid: {{image}}}
                  - _EmissionBlendMask:
                      m_Texture: {fileID: 0}
                """, baseMaterial);
        }
        string linearSource = DirectEmission("LinearSource", false);
        string srgbSource = DirectEmission("SrgbSource", true);
        string neutralMask = $$"""
              m_TexEnvs:
              - _EmissionBlendMask:
                  m_Texture: {fileID: 2800000, guid: {{white}}}
            """;
        string linearMasked = Material("LinearMasked", neutralMask, linearSource);
        string srgbMasked = Material("SrgbMasked", neutralMask, srgbSource);
        string vertical = Material("VerticalMask", $$"""
              m_TexEnvs:
              - _EmissionMap:
                  m_Texture: {fileID: 0}
              - _EmissionBlendMask:
                  m_Texture: {fileID: 2800000, guid: {{rows}}}
                  m_Scale: {x: 1, y: 1}
                  m_Offset: {x: 0, y: 0.25}
            """, baseMaterial);
        string fractional = Material("Fractional", $$"""
              m_TexEnvs:
              - _MainTex:
                  m_Texture: {fileID: 2800000, guid: {{white}}}
              - _EmissionBlendMask:
                  m_Texture: {fileID: 2800000, guid: {{stripes}}}
                  m_Scale: {x: 0.5, y: 1}
                  m_Offset: {x: 0, y: 0}
            """, baseMaterial);
        string uv1 = Material("UV1", "  m_Floats:\n  - _EmissionMap_UVMode: 1", baseMaterial);
        string brokenUv1 = Material("BrokenUV1", $$"""
              m_TexEnvs:
              - _EmissionMap:
                  m_Texture: {fileID: 2800000, guid: {{corrupt}}}
            """, uv1);
        string clampedFallback = Material("ClampedFallback", $$"""
              m_TexEnvs:
              - _EmissionBlendMask:
                  m_Texture: {fileID: 2800000, guid: {{translucent}}}
                  m_Scale: {x: 0.5, y: 1}
                  m_Offset: {x: -0.25, y: 0}
            """, brokenUv1);
        string mainFallback = Material("MainFallback", $$"""
              m_Floats:
              - _EmissionMainStrength: 0.5
              m_TexEnvs:
              - _EmissionBlendMask:
                  m_Texture: {fileID: 2800000, guid: {{corrupt}}}
              - _MainTex:
                  m_Texture: {fileID: 2800000, guid: {{translucent}}}
                  m_Scale: {x: 2, y: 1}
                  m_Offset: {x: 0.25, y: 0}
            """, brokenUv1);
        string whiteFallback = Material("WhiteFallback", """
              m_TexEnvs:
              - _EmissionBlendMask:
                  m_Texture: {fileID: 0}
            """, brokenUv1);
        string oversized = Material("Oversized", $$"""
              m_Floats:
              - _EmissionMainStrength: 1
              m_TexEnvs:
              - _MainTex:
                  m_Texture: {fileID: 2800000, guid: {{stripes}}}
              - _EmissionBlendMask:
                  m_Texture: {fileID: 2800000, guid: {{stripes}}}
                  m_Scale: {x: 10000, y: 1}
            """, baseMaterial);
        string mainBake = Material("MainBake", $$"""
              m_Floats:
              - _EmissionMainStrength: 1
              m_Colors:
              - _MainTexHSVG: {r: 0.33333333, g: 1, b: 1, a: 1}
              m_TexEnvs:
              - _MainTex:
                  m_Texture: {fileID: 2800000, guid: {{stripes}}}
                  m_Offset: {x: 0.5, y: 0}
              - _EmissionMap:
                  m_Texture: {fileID: 2800000, guid: {{wideMultiplier}}}
                  m_Scale: {x: 1, y: 1}
                  m_Offset: {x: 0, y: 0}
              - _EmissionBlendMask:
                  m_Texture: {fileID: 0}
            """, baseMaterial);
        string prefab = Path.Combine(folder, "Assets/Test.prefab");
        string linearStripe = Texture(false, color.Black, color.White);
        File.WriteAllText(Path.Combine(folder, "Assets", linearStripe + ".png.meta"),
            $"guid: {linearStripe}\nTextureImporter:\n  mipmaps:\n    sRGBTexture: 0\n  textureSettings:\n    filterMode: 1\n");
        string normalSource = Material("NormalSource", $$"""
              m_Floats:
              - _UseBumpMap: 1
              - _BumpScale: 1.5
              m_TexEnvs:
              - _MainTex:
                  m_Texture: {fileID: 2800000, guid: {{linearStripe}}}
                  m_Scale: {x: -2, y: 3}
                  m_Offset: {x: 0.25, y: 0.375}
              - _BumpMap:
                  m_Texture: {fileID: 2800000, guid: {{stripes}}}
                  m_Scale: {x: 0.5, y: -2}
                  m_Offset: {x: -0.25, y: 0.125}
            """, baseMaterial);
        string shiftedMain = Material("ShiftedMain", $$"""
              m_Floats:
              - _AlphaMaskMode: 2
              - _EmissionMainStrength: 1
              m_TexEnvs:
              - _MainTex:
                  m_Texture: {fileID: 2800000, guid: {{linearStripe}}}
                  m_Scale: {x: 1, y: 4}
                  m_Offset: {x: 0.25, y: -0.375}
              - _AlphaMask:
                  m_Texture: {fileID: 2800000, guid: {{white}}}
              - _EmissionMap:
                  m_Texture: {fileID: 0}
              - _EmissionBlendMask:
                  m_Texture: {fileID: 0}
            """, normalSource);
        string clampedBakedMain = Material("ClampedBakedMain", $$"""
              m_TexEnvs:
              - _MainTex:
                  m_Texture: {fileID: 2800000, guid: {{clamped}}}
                  m_Offset: {x: 0.5, y: 0}
              - _EmissionMap:
                  m_Texture: {fileID: 0}
            """, mainBake);
        string clampBlend = Material("ClampBlend", $$"""
              m_TexEnvs:
              - _MainTex:
                  m_Texture: {fileID: 2800000, guid: {{clamped}}}
              - _EmissionBlendMask:
                  m_Texture: {fileID: 2800000, guid: {{stripes}}}
                  m_Scale: {x: 0.5, y: 1}
                  m_Offset: {x: -0.25, y: 0}
            """, baseMaterial);
        File.WriteAllText(prefab, "%YAML 1.1\n");
        File.WriteAllText(prefab + ".meta", "guid: ffffffffffffffffffffffffffffffff\n");
        using var package = UnityPackage.Open(prefab);
        Bitmap2D Bake(LilToonInfo info) => VrchatMaterialBuilder.CompositeEmissionMap(package, info, null)?.Pixels;
        var info = new LilToonInfo { EmissionMapGuid = white, EmissionBlendMaskGuid = stripes,
            EmissionBlendMaskOffset = new Vector2(0.5f, 0), MainTexGuid = main, EmissionMainStrength = 0.5f };
        var pixels = Bake(info);
        Check(Near(pixels.GetPixel(0, 0).r, 0.735f) && Near(pixels.GetPixel(0, 0).g, 0) &&
              Near(pixels.GetPixel(1, 0).g, 1), "mask offset and partial main multiplication combine in linear light");
        info.MainTexScale = new Vector2(-1, 1); info.MainTexOffset = new Vector2(1, 0);
        pixels = Bake(info);
        Check(Near(pixels.GetPixel(0, 0).r, 1) && Near(pixels.GetPixel(1, 0).g, 0.735f),
            "main texture uses its own negative tiling and offset");
        info.MainTexGuid = null; info.EmissionBlendMaskScale = new Vector2(2, 1);
        pixels = Bake(info);
        Check(HasBands(pixels, [bands[0], bands[1], bands[0], bands[1]]),
            "mask tiling determines output density without dropping stripes");
        info = new LilToonInfo { EmissionMapGuid = halfWhite, EmissionBlendMaskGuid = halfBlack,
            MainTexGuid = halfBlack, EmissionMainStrength = 0.5f };
        var pixel = Bake(info).GetPixel(0, 0);
        Check(Near(pixel.r, 0.323f) && Near(pixel.a, 0.502f),
            "mask/main alpha weights are blended while emission alpha multiplies encoded RGB once");
        info.EmissionMapGuid = null; info.EmissionBlendMaskGuid = null; info.EmissionMainStrength = 0;
        Check(Bake(info) == null, "absent emission inputs with zero main strength use the shared white fallback");
        info.MainTexGuid = red; info.EmissionMainStrength = 2;
        pixel = Bake(info).GetPixel(0, 0);
        Check(Near(pixel.r, 1) && Near(pixel.g, 0), "main-only emission clamps strength at one");
        info.MainTexGuid = null; info.EmissionBlendMaskGuid = grayLinear;
        float linearValue = Bake(info).GetPixel(0, 0).r;
        info.EmissionBlendMaskGuid = graySrgb;
        Check(Near(linearValue, 0.737f) && Near(Bake(info).GetPixel(0, 0).r, 0.502f),
            "emission mask honors TextureImporter sRGB setting");
        info.EmissionBlendMaskGuid = "dddddddddddddddddddddddddddddddd";
        Check(Bake(info) == null, "missing mask alone does not require a bake");
        info.EmissionMapGuid = halfWhite; info.EmissionBlendMaskGuid = corrupt;
        info.MainTexGuid = halfBlack; info.EmissionMainStrength = 1;
        pixel = Bake(info).GetPixel(0, 0);
        Check(Near(pixel.r, 0.368f) && Near(pixel.a, 0.502f), "a corrupt mask preserves main modulation and source alpha");

        var root = parent.AddSlot("Emission bake regression");
        var textures = new Dictionary<string, StaticTexture2D>();
        var cache = new Dictionary<string, VrchatMaterialBuilder.MetallicGlossResult>();
        var original = await Build(baseMaterial);
        await Build(normalSource);
        var shifted = await Build(shiftedMain);
        var linearDirect = await Build(linearSource);
        var linearBaked = await Build(linearMasked);
        var srgbDirect = await Build(srgbSource);
        var srgbBaked = await Build(srgbMasked);
        var variant = await Build(inherited);
        var verticalMask = await Build(vertical);
        var differentUv = await Build(uv1);
        var recovered = await Build(brokenUv1);
        var maskOnly = await Build(clampedFallback);
        var mainOnly = await Build(mainFallback);
        var whiteOnly = await Build(whiteFallback);
        Check(recovered.EmissionMap.Target is StaticTexture2D bakedMask && bakedMask.Slot.Name.Contains("Baked") &&
              recovered.EmissionUV.Value == 0, "an unreadable UV1 emission map still allows the UV0 mask to bake");
        Check(maskOnly.EmissionMap.Target != null && maskOnly.EmissionUV.Value == 0 &&
              maskOnly.EmissionMapScale.Value == new float2(0.5f, 1) && maskOnly.EmissionMapOffset.Value == new float2(-0.25f, 0),
            "an unreadable emission map falls through to the nonperiodic mask and uses its transform");
        Check(mainOnly.EmissionMap.Target != null && mainOnly.EmissionMap.Target != maskOnly.EmissionMap.Target &&
              mainOnly.EmissionUV.Value == 0 && mainOnly.EmissionMapScale.Value == new float2(2, 1) &&
              mainOnly.EmissionMapOffset.Value == new float2(0.25f, 0),
            "a failed mask falls through to the weighted main texture with its own transform");
        Check(whiteOnly.EmissionMap.Target is StaticTexture2D solid && solid.Slot.Name.Contains("White") &&
              whiteOnly.EmissionMapScale.Value == float2.One && whiteOnly.EmissionMapOffset.Value == float2.Zero,
            "an unreadable emission map with no other inputs uses white at identity ST");
        var failed = await Build(oversized);
        var correctedMain = await Build(mainBake);
        var onlyBakedMain = await Build(clampedBakedMain);
        var clampMaterial = await Build(clampBlend);
        var fractionalMaterial = await Build(fractional);
        Check(fractionalMaterial.EmissionMapScale.Value == new float2(0.5f, 1) &&
              fractionalMaterial.EmissionMapOffset.Value == float2.Zero,
            "a half-tiled emission mask keeps its two-tile period on the material");
        foreach (string input in new[] { "emission", "mask", "main" })
        {
            var fractionalInfo = new LilToonInfo { EmissionMapGuid = stripes, EmissionBlendMaskGuid = stripes,
                MainTexGuid = stripes, EmissionMainStrength = 1 };
            if (input == "emission") fractionalInfo.EmissionMapScale = new Vector2(-0.5f, 1);
            if (input == "mask") fractionalInfo.EmissionBlendMaskScale = new Vector2(1.5f, 1);
            if (input == "main") fractionalInfo.MainTexScale = new Vector2(0.5f, 1);
            var result = VrchatMaterialBuilder.CompositeEmissionMap(package, fractionalInfo, null);
            Check(result.Scale.X == 0.5f && Enumerable.Range(-10, 21).All(i =>
            {
                float u = (i + 0.3f) / 4;
                static int Band(float uv) => (int)MathF.Floor((uv - MathF.Floor(uv)) * 2);
                int emissionBand = Band(u * fractionalInfo.EmissionMapScale.X);
                int maskBand = Band(u * fractionalInfo.EmissionBlendMaskScale.X);
                int mainBand = Band(u * fractionalInfo.MainTexScale.X);
                var expected = emissionBand == maskBand && maskBand == mainBand ? bands[1 - emissionBand] : color.Black;
                float mapped = u * result.Scale.X + result.Offset.X;
                int x = (int)((mapped - MathF.Floor(mapped)) * result.Pixels.Size.x);
                return result.Pixels.GetPixel(x, 0) == expected;
            }), $"fractional {input} shares a complete repeat period with the other two inputs");
        }
        foreach (string wrapped in new[] { clamped, mirrorOnce })
            Reject(new LilToonInfo { EmissionMapGuid = wrapped, EmissionBlendMaskGuid = white },
                "a non-repeating emission map at scale one cannot be baked to a repeating output");
        Reject(new LilToonInfo { MainTexGuid = clamped, EmissionMapGuid = stripes, EmissionBlendMaskGuid = white },
            "Clamp output cannot preserve a repeating emission image outside the mesh UV tile");
        Reject(new LilToonInfo { MainTexGuid = mirrored, EmissionMainStrength = 1, EmissionBlendMaskGuid = mirrored,
            EmissionBlendMaskOffset = new Vector2(0.25f, 0) }, "A shifted mirror axis cannot fold at the output mirror boundary");
        Check(Bake(new LilToonInfo { MainTexGuid = mirrored, EmissionBlendMaskGuid = mirrored }) != null &&
              Bake(new LilToonInfo { MainTexGuid = mirrorOnce, EmissionBlendMaskGuid = mirrorOnce }) != null,
            "Aligned Mirror and MirrorOnce output retain both sides of their mask");
        foreach (float scale in new[] { 1f, 2f })
        {
            var result = VrchatMaterialBuilder.CompositeEmissionMap(package, new LilToonInfo {
                EmissionMapGuid = mirrored, EmissionMapScale = new Vector2(scale, 1), EmissionBlendMaskGuid = white }, null);
            Check(result.Scale.X == scale / 2 && HasBands(result.Pixels, [bands[1], bands[0], bands[0], bands[1]]),
                $"Mirror at tiling {scale} preserves its forward and reversed tiles on a Repeat output");
        }
        pixels = Bake(new LilToonInfo { MainTexGuid = clamped, EmissionBlendMaskGuid = stripes,
            EmissionBlendMaskScale = Vector2.Zero, EmissionBlendMaskOffset = new Vector2(2, 0) });
        Check(Near(pixels.GetPixel(0, 0).r, 1), "zero scale is constant even for clamp wrapping");
        var maskFilter = new LilToonInfo { MainTexGuid = linearStripe, EmissionBlendMaskGuid = stripes,
            EmissionBlendMaskScale = Vector2.Zero, EmissionBlendMaskOffset = new Vector2(0.5f, 0) };
        var midpoint = Bake(maskFilter).GetPixel(0, 0);
        Check(Near(midpoint.r, 0.735f) && Near(midpoint.g, 0.735f), "a point-imported emission mask uses the bilinear main sampler");
        maskFilter.MainTexGuid = stripes;
        maskFilter.EmissionBlendMaskGuid = linearStripe;
        Check(Bake(maskFilter).GetPixel(0, 0) == color.White, "a bilinear-imported mask uses the point main sampler");
        Check(original.EmissionUV.Value == 0 && variant.EmissionMapScale.Value == float2.One &&
              variant.EmissionMapOffset.Value == original.EmissionMapOffset.Value && original.EmissionMap.Target != null,
            "Successful emission bake preserves the inherited sampling origin and uses UV0");
        Check(differentUv.EmissionUV.Value == 1 && differentUv.EmissionMapScale.Value == new float2(2, 3) &&
              differentUv.EmissionMapOffset.Value == new float2(0.1f, 0.2f) &&
              failed.EmissionMap.Target == differentUv.EmissionMap.Target &&
              failed.EmissionMapScale.Value == new float2(2, 3) && failed.EmissionMapOffset.Value == new float2(0.1f, 0.2f),
            "non-UV0 and failed bakes retain the source emission texture and ST");
        Check(correctedMain.EmissionColor.Value == new colorX(0.1f, 0.2f, 0.25f, 0.5f, ColorProfile.Linear),
            "emission tint, blend and color alpha remain on the material exactly once");

        var graph = root.SaveObject(DependencyHandling.CollectAssets);
        var record = RecordHelper.CreateForObject<SkyFrost.Base.Record>(root.Name, root.World.LocalUser.MachineID, null);
        var engine = root.Engine;
        string output = Path.Combine(folder, "EmissionBake.resonitepackage");
        await default(ToBackground);
        using (var stream = File.Create(output))
            await PackageCreator.BuildPackage(engine, record, graph, stream, includeVariants: false);
        await default(ToWorld);
        Check(PackageInspector.Inspect(output, verbose: false) == 0, "emission bake package inspection succeeds");
        using (var saved = RecordPackage.Decode(output))
        {
            using var objectStream = saved.ReadAsset(RecordPackage.GetAssetSignature(new Uri(saved.MainRecord.AssetURI)));
            using var objectMemory = new MemoryStream(); objectStream.CopyTo(objectMemory); objectMemory.Position = 0;
            var tree = DataTreeConverter.LoadAuto(objectMemory);
            DataTreeNode Field(DataTreeDictionary node, string name) =>
                (node.TryGetNode(name) as DataTreeDictionary)?.TryGetNode("Data");
            Bitmap2D Saved(XiexeToonMaterial material, bool mainTexture = false)
            {
                // PackageCreator rewrites local:// URLs in the saved graph to packdb:// URLs.
                string slotName = ((StaticTexture2D)(mainTexture ? material.MainTexture.Target : material.EmissionMap.Target)).Slot.Name;
                var slot = tree.EnumerateTree().OfType<DataTreeDictionary>()
                    .Single(node => (Field(node, "Name") as DataTreeValue)?.Extract<string>() == slotName);
                var component = ((DataTreeList)Field(slot, "Components")).Children.OfType<DataTreeDictionary>().Single();
                var data = (DataTreeDictionary)component.TryGetNode("Data");
                var uri = ((DataTreeValue)Field(data, "URL")).Extract<Uri>();
                using var stream = saved.ReadAsset(RecordPackage.GetAssetSignature(uri));
                using var memory = new MemoryStream(); stream.CopyTo(memory); memory.Position = 0;
                return Bitmap2D.Load(memory, ".webp", false);
            }
            var correctedPixels = Saved(correctedMain);
            var clampPixels = Saved(clampMaterial);
            Check(clampMaterial.EmissionMapScale.Value == new float2(0.5f, 1f) &&
                  clampMaterial.EmissionMapOffset.Value == new float2(-0.25f, 0f) &&
                  new[] { -2f, 0.75f, 2.25f, 4f }.All(u =>
                  {
                      float mapU = u * clampMaterial.EmissionMapScale.Value.x + clampMaterial.EmissionMapOffset.Value.x;
                      int x = Math.Clamp((int)MathF.Floor(mapU * clampPixels.Size.x), 0, clampPixels.Size.x - 1);
                      var pixel = clampPixels.GetPixel(x, 0);
                      return Near(pixel.r, mapU < 0.5f ? 0 : 1) && Near(pixel.g, mapU < 0.5f ? 1 : 0);
                  }), "Saved emission preserves both edges of a repeat-imported mask on a clamped main texture");
            foreach (var savedStripe in new[] { Saved(shifted, mainTexture: true), Saved(shifted) })
                Check(savedStripe.Size == new int2(2, 1) && Near(savedStripe.GetPixel(0, 0).r, 0) && Near(savedStripe.GetPixel(1, 0).r, 1),
                    "A half-texel shift keeps the black and white extrema in the saved main and derived emission");
            foreach (var (direct, baked, profile) in new[] {
                (linearDirect, linearBaked, ColorProfile.Linear), (srgbDirect, srgbBaked, ColorProfile.sRGB) })
            {
                var sourcePixel = Saved(direct).GetPixel(0, 0);
                var bakedPixel = Saved(baked).GetPixel(0, 0);
                Check(new[] { direct, baked }.All(m => ((StaticTexture2D)m.EmissionMap.Target).PreferredProfile.Value == profile) &&
                      Near(sourcePixel.r, 0.25f) && Near(sourcePixel.g, 0.125f) && Near(sourcePixel.b, 0.375f) &&
                      Near(sourcePixel.a, 0.5f) && Near(bakedPixel.r, sourcePixel.r) && Near(bakedPixel.g, sourcePixel.g) &&
                      Near(bakedPixel.b, sourcePixel.b) && Near(bakedPixel.a, sourcePixel.a),
                    $"A neutral mask preserves {profile} emission RGB and alpha (direct R={sourcePixel.r}, baked R={bakedPixel.r})");
            }
            var fromBakedMain = Saved(onlyBakedMain);
            Check(onlyBakedMain.EmissionMapScale.Value == float2.One && onlyBakedMain.EmissionMapOffset.Value == float2.Zero &&
                  fromBakedMain.GetPixel(0, 0).g > 0.99f && fromBakedMain.GetPixel(0, 0).r == 0,
                "a lone clamped baked main retains its hue correction and consumes its offset once");
            var maskPixels = Saved(maskOnly);
            var mainPixels = Saved(mainOnly);
            Check(Near(maskPixels.GetPixel(0, 0).r, 0.735f) && Near(maskPixels.GetPixel(1, 0).r, 0.735f) &&
                  Near(mainPixels.GetPixel(0, 0).r, 0.881f) && Near(mainPixels.GetPixel(1, 0).r, 0.881f) &&
                  maskPixels.GetPixel(0, 0).a == 1 && mainPixels.GetPixel(0, 0).a == 1,
                "saved fallback pixels retain mask alpha weighting, linear gray and partial main strength");
            Check(correctedPixels.Size == new int2(4, 1) && Enumerable.Range(0, 4).All(x =>
            {
                var sample = correctedPixels.GetPixel(x, 0);
                return Near(sample.r, 0) && Near(sample.g, x < 2 ? 1 : 0) && Near(sample.b, x < 2 ? 0 : 1);
            }), "saved emission keeps point filtering and applies HSVG and main offset once when upsampling the baked main");
            var verticalPixels = Saved(verticalMask);
            Check(HasBands(verticalPixels, [bands[3], bands[0], bands[1], bands[2]], vertical: true),
                "saved emission samples positive mask V offset from bottom-left UVs");
            var first = Saved(original); var child = Saved(variant);
            Check(first.Size == child.Size && child.Size.y == 1 && Enumerable.Range(0, child.Size.x).All(x =>
            {
                float u = (x + 0.5f) / child.Size.x - variant.EmissionMapOffset.Value.x;
                float maskU = u * 2 + 0.25f;
                return Near(child.GetPixel(x, 0).r, MathF.Floor(maskU * 2) % 2 == 0 ? 0 : 1);
            }), "Saved emission and its material offset reproduce the inherited mask at each texel center");
            float SampleRed(float meshU)
            {
                float x = (meshU + variant.EmissionMapOffset.Value.x) * child.Size.x - 0.5f;
                int left = (int)MathF.Floor(x);
                float Texel(int i) => child.GetPixel((i % child.Size.x + child.Size.x) % child.Size.x, 0).r;
                return float.Lerp(Texel(left), Texel(left + 1), x - left);
            }
            Check(Enumerable.Range(-8, 20).All(k =>
            {
                float boundary = k * 0.25f - 0.125f;
                float right = k % 2 == 0 ? 0.25f : 0.75f;
                return Near(SampleRed(boundary - 1f / 16), 1f - right) && Near(SampleRed(boundary + 1f / 16), right);
            }), "Saved mask stripes interpolate across each boundary with the default bilinear repeat main sampler");
            var fractionalPixels = Saved(fractionalMaterial);
            color SampleFractional(float meshU)
            {
                float textureU = meshU * fractionalMaterial.EmissionMapScale.Value.x +
                    fractionalMaterial.EmissionMapOffset.Value.x;
                textureU -= MathF.Floor(textureU);
                return fractionalPixels.GetPixel((int)(textureU * fractionalPixels.Size.x), 0);
            }
            Check(Near(SampleFractional(0.5f).g, 1) && Near(SampleFractional(1.5f).r, 1) &&
                  Near(SampleFractional(-0.5f).r, 1) && Near(SampleFractional(2.5f).g, 1),
                "saved fractional emission samples the correct colors outside positive and negative UV0 tiles");
        }
        var restored = parent.AddSlot("Restored emission bake");
        await PackageImporter.ImportPackage(output, restored);
        await default(ToWorld);
        var reloaded = restored.GetComponentsInChildren<XiexeToonMaterial>().Single(m => m.Slot.Name == "Material: MainBake");
        Check(reloaded.EmissionMap.Target != null && reloaded.EmissionMapScale.Value == float2.One &&
              reloaded.EmissionMapOffset.Value == float2.Zero && reloaded.EmissionUV.Value == 0,
            "baked emission texture assignment and identity ST survive package reload");
        var reloadedVariant = restored.GetComponentsInChildren<XiexeToonMaterial>().Single(m => m.Slot.Name == "Material: Inherited");
        Check(reloadedVariant.EmissionMapOffset.Value == variant.EmissionMapOffset.Value,
            "The verified emission sampling origin survives package reload");
        var reloadedShift = restored.GetComponentsInChildren<XiexeToonMaterial>().Single(m => m.Slot.Name == "Material: ShiftedMain");
        var reloadedNormal = restored.GetComponentsInChildren<XiexeToonMaterial>().Single(m => m.Slot.Name == "Material: NormalSource");
        Check(reloadedNormal.MainTextureScale.Value == new float2(-2, 3) &&
              reloadedNormal.NormalMapScale.Value == new float2(-1, -6) &&
              reloadedNormal.NormalMapOffset.Value == new float2(-0.125f, -0.625f) &&
              reloadedNormal.NormalMap.Target is StaticTexture2D normal && normal.IsNormalMap.Value,
            "The saved lilToon normal map applies its own scale and offset after the main UV transform");
        Check(reloadedShift.NormalMap.Target == reloadedNormal.NormalMap.Target && reloadedShift.NormalScale.Value == 1.5f &&
              reloadedShift.NormalMapScale.Value == new float2(0.5f, -8) &&
              reloadedShift.NormalMapOffset.Value == new float2(-0.125f, 0.875f),
            "A baked variant keeps the inherited normal map aligned with its authored main UV transform");
        Check(reloadedShift.MainTextureOffset.Value == new float2(0.25f, 0) &&
            reloadedShift.EmissionMapOffset.Value == reloadedShift.MainTextureOffset.Value &&
            reloadedShift.MainTextureScale.Value == float2.One && reloadedShift.EmissionMapScale.Value == float2.One,
            "The source and reused main keep their common sampling position after package reload");
        var reloadedFractional = restored.GetComponentsInChildren<XiexeToonMaterial>()
            .Single(m => m.Slot.Name == "Material: Fractional");
        Check(reloadedFractional.EmissionMap.Target != null &&
              reloadedFractional.EmissionMapScale.Value == new float2(0.5f, 1) &&
              reloadedFractional.EmissionMapOffset.Value == float2.Zero,
            "fractional emission sampling period survives package reload");
        restored.Destroy(); root.Destroy();

        async Task<XiexeToonMaterial> Build(string guid) => (XiexeToonMaterial)await VrchatMaterialBuilder.BuildMaterial(
            root, VrchatMaterialBuilder.ResolveMaterialInfo(guid, package), package, textures, cache);
        static bool HasBands(Bitmap2D image, color[] expected, bool vertical = false)
        {
            int length = vertical ? image.Size.y : image.Size.x;
            return (vertical ? image.Size.x : image.Size.y) == 1 && length % expected.Length == 0 &&
                Enumerable.Range(0, length).All(i => (vertical ? image.GetPixel(0, i) : image.GetPixel(i, 0)) ==
                    expected[i * expected.Length / length]);
        }
        void Reject(LilToonInfo candidate, string message)
        {
            bool rejected = false;
            try { Bake(candidate); }
            catch (InvalidOperationException error) when (
                error.Message.Contains("cannot preserve wrap")) { rejected = true; }
            Check(rejected, message);
        }
        string WrappedTexture(int wrap)
        {
            string guid = Texture(true, new color(0, 1, 0, 1), new color(1, 0, 0, 1));
            File.AppendAllText(Path.Combine(folder, "Assets", guid + ".png.meta"),
                $"    wrapU: {wrap}\n    wrapV: {wrap}\n");
            return guid;
        }
        string Texture(bool srgb, params color[] values) => SaveTexture(srgb, values.Length, values);
        string SaveTexture(bool srgb, int width, color[] values)
        {
            string guid = Guid.NewGuid().ToString("N"), path = Path.Combine(folder, "Assets", guid + ".png");
            var image = new Bitmap2D(width, values.Length / width, TextureFormat.RGBA32, false, ColorProfile.sRGB);
            for (int i = 0; i < values.Length; i++) image.SetPixel(i % width, i / width, values[i]);
            if (!image.Save(path)) throw new Exception("Could not save emission fixture");
            File.WriteAllText(path + ".meta", $"guid: {guid}\nTextureImporter:\n  mipmaps:\n    sRGBTexture: {(srgb ? 1 : 0)}\n  textureSettings:\n    filterMode: 0\n");
            return guid;
        }
        string Material(string name, string properties, string parentGuid = null)
        {
            string guid = Guid.NewGuid().ToString("N"), path = Path.Combine(folder, "Assets", guid + ".mat");
            File.WriteAllText(path, "--- !u!21 &2100000\nMaterial:\n  m_Name: " + name + "\n" +
                (parentGuid == null ? "" : $"  m_Parent: {{fileID: 2100000, guid: {parentGuid}}}\n") +
                "  m_SavedProperties:\n" + string.Join("\n", properties.Split('\n').Select(line => "  " + line)));
            File.WriteAllText(path + ".meta", "guid: " + guid);
            return guid;
        }
    }

    private static bool Near(float actual, float expected) => MathF.Abs(actual - expected) < 0.012f;
    private static void Check(bool success, string message)
    {
        if (!success) throw new Exception(message);
        Console.WriteLine("PASS: " + message);
    }
}
