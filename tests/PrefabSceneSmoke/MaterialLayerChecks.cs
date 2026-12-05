using System.Numerics;
using Elements.Assets;
using Elements.Core;
using FrooxEngine;
using Renderite.Shared;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;

internal static class MaterialLayerChecks
{
    public static async Task Run(Slot root, string temp)
    {
        string folder = Path.Combine(temp, "LayerFixtures");
        Directory.CreateDirectory(Path.Combine(folder, "Assets"));
        Directory.CreateDirectory(Path.Combine(folder, "ProjectSettings"));
        const string baseGuid = "11111111111111111111111111111111";
        const string layerGuid = "22222222222222222222222222222222";
        const string maskGuid = "33333333333333333333333333333333";
        const string redGuid = "44444444444444444444444444444444";
        const string gradientGuid = "55555555555555555555555555555555";
        string prefab = Path.Combine(folder, "Assets/Test.prefab");
        File.WriteAllText(prefab, "%YAML 1.1\n");
        File.WriteAllText(prefab + ".meta", "guid: aabbccddeeff11223344556677889900\n");
        Save("Base", baseGuid, new color(0, 0, 0, 0.4f), new color(0, 0, 0, 0.4f));
        Save("Layer", layerGuid, new color(1, 1, 1, 0.5f), new color(1, 0, 0, 0));
        Save("Mask", maskGuid, new color(1, 1, 1, 1), new color(0, 0, 0, 1));
        Save("Red", redGuid, new color(1, 0, 0, 0.4f), new color(1, 0, 0, 0.4f));
        Save("Gradient", gradientGuid, new color(0.5f, 0.25f, 0.75f, 1));
        File.AppendAllText(Path.Combine(folder, "Assets/Gradient.png.meta"), "  mipmaps:\n    sRGBTexture: 0\n");
        const string tintOnlyGuid = "66666666666666666666666666666666";
        const string alphaOnlyGuid = "77777777777777777777777777777777";
        const string colorAlphaGuid = "88888888888888888888888888888888";
        SaveMaterial(tintOnlyGuid, 0, false);
        SaveMaterial(alphaOnlyGuid, 2, false);
        SaveMaterial(colorAlphaGuid, 2, true);
        const string missingAlphaGuid = "99999999999999999999999999999999";
        SaveMaterial(missingAlphaGuid, 2, true, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
        const string cameraGuid = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        const string cameraMaterialGuid = "cccccccccccccccccccccccccccccccc";
        var cameraPath = Path.Combine(folder, "Assets/Camera.renderTexture");
        File.WriteAllText(cameraPath, "--- !u!84 &8400000\nRenderTexture:\n  m_Name: Camera\n");
        File.WriteAllText(cameraPath + ".meta", "guid: " + cameraGuid);
        SaveMaterial(cameraMaterialGuid, 2, true, mainGuid: cameraGuid, emission: true, mainFileId: 8400000);
        const string metalGuid = "dddddddddddddddddddddddddddddddd";
        const string reflectionGuid = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee";
        const string variantGuid = "ffffffffffffffffffffffffffffffff";
        Save("Metal", metalGuid, new color(0.5f, 1, 1, 1), new color(1, 0, 0, 1));
        void WriteReflectionMaterial(string guid, string yaml)
        {
            string path = Path.Combine(folder, "Assets", guid + ".mat");
            File.WriteAllText(path, "--- !u!21 &2100000\nMaterial:\n" + yaml);
            File.WriteAllText(path + ".meta", "guid: " + guid);
        }
        WriteReflectionMaterial(reflectionGuid, $$"""
              m_Name: Masked reflection
              m_SavedProperties:
                m_Floats:
                - _lilToonVersion: 44
                - _UseReflection: 1
                - _Metallic: 0.8
                - _Smoothness: 0.2
                - _ApplyReflection: 1
                m_TexEnvs:
                - _MainTex:
                    m_Texture: {fileID: 2800000, guid: {{baseGuid}}}
                    m_Scale: {x: 2, y: 1}
                - _MetallicGlossMap:
                    m_Texture: {fileID: 2800000, guid: {{metalGuid}}}
                    m_Scale: {x: 0.5, y: 1}
                    m_Offset: {x: 0.25, y: 0}
                - _SmoothnessTex:
                    m_Texture: {fileID: 2800000, guid: {{maskGuid}}}
                    m_Scale: {x: 0.5, y: 1}
                    m_Offset: {x: 0.25, y: 0}
            """);
        WriteReflectionMaterial(variantGuid, $$"""
              m_Name: Smoothness only
              m_Parent: {fileID: 2100000, guid: {{reflectionGuid}}, type: 2}
              m_SavedProperties:
                m_TexEnvs:
                - _MetallicGlossMap:
                    m_Texture: {fileID: 0}
            """);
        const string bandsGuid = "0123456789abcdef0123456789abcdef";
        const string tiledReflectionGuid = "fedcba9876543210fedcba9876543210";
        const string mixedTilingGuid = "123456789abcdef0123456789abcdef0";
        var bands = new Bitmap2D(1, 4096, TextureFormat.RGBA32, false, ColorProfile.Linear);
        for (int y = 0; y < bands.Size.y; y++)
            bands.SetPixel(0, y, new color((y / 1024) / 3f, 0, 0, 1));
        string bandsPath = Path.Combine(folder, "Assets", "Bands.png");
        if (!bands.Save(bandsPath)) throw new Exception("Could not save vertical mask fixture");
        File.WriteAllText(bandsPath + ".meta", $"guid: {bandsGuid}\nTextureImporter:\n  mipmaps:\n    sRGBTexture: 0\n");
        WriteReflectionMaterial(tiledReflectionGuid, $$"""
              m_Name: Vertically tiled masks
              m_Parent: {fileID: 2100000, guid: {{reflectionGuid}}, type: 2}
              m_SavedProperties:
                m_Floats:
                - _UseShadow: 1
                m_TexEnvs:
                - _MetallicGlossMap:
                    m_Texture: {fileID: 2800000, guid: {{bandsGuid}}}
                    m_Scale: {x: 1, y: 4}
                    m_Offset: {x: 0, y: 0.25}
                - _SmoothnessTex:
                    m_Texture: {fileID: 2800000, guid: {{bandsGuid}}}
                    m_Scale: {x: 2, y: 4}
                    m_Offset: {x: 0, y: 0}
                - _ShadowStrengthMask:
                    m_Texture: {fileID: 2800000, guid: {{bandsGuid}}}
            """);
        WriteReflectionMaterial(mixedTilingGuid, $$"""
              m_Name: Independent mask tiling
              m_Parent: {fileID: 2100000, guid: {{tiledReflectionGuid}}, type: 2}
              m_SavedProperties:
                m_TexEnvs:
                - _SmoothnessTex:
                    m_Texture: {fileID: 2800000, guid: {{bandsGuid}}}
                    m_Scale: {x: 2, y: 3}
            """);
        string stripeGuid = Guid.NewGuid().ToString("N");
        Save("ClampedStripe", stripeGuid, color.Black, color.White);
        File.AppendAllText(Path.Combine(folder, "Assets/ClampedStripe.png.meta"), "    wrapU: 1\n    wrapV: 1\n");
        File.AppendAllText(Path.Combine(folder, "Assets/ClampedStripe.png.meta"), "  mipmaps:\n    sRGBTexture: 0\n");
        string bilinearGuid = Guid.NewGuid().ToString("N");
        Save("Bilinear", bilinearGuid, color.White);
        File.WriteAllText(Path.Combine(folder, "Assets/Bilinear.png.meta"),
            $"guid: {bilinearGuid}\nTextureImporter:\n  textureSettings:\n    filterMode: 1\n");
        string InvalidMask(string name, string content)
        {
            string guid = Guid.NewGuid().ToString("N");
            string path = Path.Combine(folder, "Assets", name);
            File.WriteAllText(path, content);
            File.WriteAllText(path + ".meta", $"guid: {guid}\n");
            return guid;
        }
        string compressed = InvalidMask("DXT5.asset", "--- !u!28 &2800000\nTexture2D:\n" +
            "  m_Width: 4\n  m_Height: 4\n  m_TextureFormat: 12\n  _typelessdata: 00000000000000000000000000000000\n");
        string corrupt = InvalidMask("Corrupt.png", "invalid image");
        string corruptAlphaOnly = Guid.NewGuid().ToString("N"), corruptAlphaWithLayer = Guid.NewGuid().ToString("N");
        SaveMaterial(corruptAlphaOnly, 2, false, corrupt);
        SaveMaterial(corruptAlphaWithLayer, 2, true, corrupt);
        string MaskMaterial(string main, string metal, string gloss, float mainOffset = 0, float metalOffset = 0,
            string strength = null, long mainFileId = 2800000, float metalScale = 1, float glossScale = 1,
            float glossOffset = 0)
        {
            string guid = Guid.NewGuid().ToString("N");
            WriteReflectionMaterial(guid, FormattableString.Invariant($$"""
                  m_Name: Mask sampling
                  m_Parent: {fileID: 2100000, guid: {{reflectionGuid}}, type: 2}
                  m_SavedProperties:
                    m_Floats:
                    - _UseShadow: 1
                    m_TexEnvs:
                    - _MainTex:
                        m_Texture: {fileID: {{mainFileId}}, guid: {{main}}}
                        m_Scale: {x: 1, y: 1}
                        m_Offset: {x: {{mainOffset}}, y: 0}
                    - _MetallicGlossMap:
                        m_Texture: {fileID: 2800000, guid: {{metal}}}
                        m_Scale: {x: {{metalScale}}, y: 1}
                        m_Offset: {x: {{metalOffset}}, y: 0}
                    - _SmoothnessTex:
                        m_Texture: {fileID: 2800000, guid: {{gloss}}}
                        m_Scale: {x: {{glossScale}}, y: 1}
                        m_Offset: {x: {{glossOffset}}, y: 0}
                    - _ShadowStrengthMask:
                        m_Texture: {fileID: 2800000, guid: {{strength ?? stripeGuid}}}
                        m_Scale: {x: 2, y: 1}
                        m_Offset: {x: 0.25, y: 0}
                    - _ShadowBorderMask:
                        m_Texture: {fileID: 2800000, guid: {{stripeGuid}}}
                        m_Scale: {x: 2, y: 1}
                        m_Offset: {x: 0.25, y: 0}
                """));
            return guid;
        }
        string shiftedShadow = MaskMaterial(stripeGuid, stripeGuid, stripeGuid, mainOffset: 0.5f);
        string ShadowVariant(string parent, int? mode)
        {
            string guid = Guid.NewGuid().ToString("N");
            string property = mode.HasValue ? $"    m_Floats:\n    - _ShadowMaskType: {mode}\n" : "";
            WriteReflectionMaterial(guid, $"  m_Name: Shadow variant\n  m_Parent: {{fileID: 2100000, guid: {parent}, type: 2}}\n" +
                $"  m_SavedProperties:\n{property}");
            return guid;
        }
        string normalShadow = MaskMaterial(baseGuid, stripeGuid, stripeGuid, mainOffset: 0.5f, strength: layerGuid);
        string sdfShadow = ShadowVariant(normalShadow, 2);
        string inheritedSdf = ShadowVariant(sdfShadow, null);
        string flatShadow = ShadowVariant(sdfShadow, 1);
        string resetShadow = ShadowVariant(flatShadow, 0);
        string identitySdf = ShadowVariant(MaskMaterial(bilinearGuid, stripeGuid, stripeGuid, strength: layerGuid), 2);
        string bakedMainGuid = Guid.NewGuid().ToString("N");
        SaveMaterial(bakedMainGuid, 2, true, mainGuid: stripeGuid);
        string shiftedMetal = MaskMaterial(baseGuid, stripeGuid, stripeGuid, metalOffset: 0.25f);
        string shiftedLinear = MaskMaterial(bilinearGuid, stripeGuid, stripeGuid, mainOffset: 0.125f, metalOffset: 0.25f);
        string shiftedLinearOther = MaskMaterial(bilinearGuid, stripeGuid, stripeGuid, mainOffset: 0.625f, metalOffset: 0.25f);
        string invalidMain = MaskMaterial(compressed, stripeGuid, stripeGuid);
        string invalidMetal = MaskMaterial(baseGuid, compressed, stripeGuid);
        string invalidGloss = MaskMaterial(baseGuid, stripeGuid, corrupt);
        string yamlTexture = InvalidMask("InlinePixels.asset", """
            --- !u!28 &2800000
            Texture2D:
              m_Width: 2
              m_Height: 1
              m_TextureFormat: 4
              m_ColorSpace: 0
              m_TextureSettings:
                m_WrapMode: 1
              image data: 8
              _typelessdata: 400000ffc00000ff
            """);
        string inlinePixels = MaskMaterial(yamlTexture, yamlTexture, stripeGuid);
        string shader = Guid.NewGuid().ToString("N");
        File.WriteAllText(Path.Combine(folder, "Assets/Sparse.shader"), "Shader \"Hidden/lilToonCutout\" {}");
        File.WriteAllText(Path.Combine(folder, "Assets/Sparse.shader.meta"), $"guid: {shader}\n");
        string sparse = Guid.NewGuid().ToString("N"), explicitZero = Guid.NewGuid().ToString("N");
        WriteReflectionMaterial(sparse, $$"""
              m_Name: Sparse reflection
              m_Shader: {fileID: 4800000, guid: {{shader}}}
              m_SavedProperties:
                m_Floats:
                - _UseReflection: 1
                - _ApplyReflection: 1
                - _UseShadow: 1
            """);
        WriteReflectionMaterial(explicitZero, $$"""
              m_Name: Reflection overrides
              m_Parent: {fileID: 2100000, guid: {{sparse}}}
              m_SavedProperties:
                m_Floats:
                - _Smoothness: 0
                - _ApplySpecular: 0
                - _Reflectance: 0
            """);
        string brokenReference = MaskMaterial(compressed, stripeGuid, stripeGuid, mainFileId: 2800001);
        string nativeCamera = InvalidMask("Camera.asset", "--- !u!84 &8400000\nRenderTexture:\n  m_Name: Camera\n");
        string nativeCameraMaterial = Guid.NewGuid().ToString("N");
        SaveMaterial(nativeCameraMaterial, 2, true, mainGuid: nativeCamera, mainFileId: 8400000);
        string tinyPhase = MaskMaterial(baseGuid, stripeGuid, stripeGuid, metalOffset: 1f / 1024);
        string sharedPhase = MaskMaterial(baseGuid, stripeGuid, stripeGuid, metalOffset: 1f / 1024, glossOffset: 0.25f + 1f / 1024);
        string MixedResolution(int width, bool detailedGloss)
        {
            string detail = Guid.NewGuid().ToString("N");
            Save(detail, detail, Enumerable.Range(0, width).Select(x => x % 2 == 0 ? color.Black : color.White).ToArray());
            return detailedGloss
                ? MaskMaterial(bilinearGuid, stripeGuid, detail, metalOffset: 0.25f / width, glossOffset: 0.5f / width)
                : MaskMaterial(bilinearGuid, detail, stripeGuid, metalOffset: 0.5f / width, glossOffset: 0.25f / width);
        }
        string detailedGloss = MixedResolution(8192, true), detailedMetal = MixedResolution(6144, false);
        string fineStripe = Guid.NewGuid().ToString("N");
        Save("FineStripe", fineStripe, Enumerable.Range(0, 512).Select(x => x % 2 == 0 ? color.Black : color.White).ToArray());
        string shiftedFine = MaskMaterial(bilinearGuid, stripeGuid, stripeGuid, mainOffset: 1f / 1024, strength: fineStripe);
        string clampedGloss = MaskMaterial(stripeGuid, gradientGuid, stripeGuid, glossScale: 0.5f, glossOffset: -0.25f);
        string clampedPair = MaskMaterial(stripeGuid, stripeGuid, stripeGuid,
            metalOffset: 2, glossScale: -0.5f, glossOffset: 1.5f);
        string fixedGloss = MaskMaterial(baseGuid, stripeGuid, stripeGuid, metalScale: -0.5f, metalOffset: 0.25f,
            glossScale: 0f, glossOffset: 0.625f);
        string fractionalPair = MaskMaterial(baseGuid, stripeGuid, stripeGuid, metalScale: 0.5f, glossScale: -0.75f);
        string longPeriod = MaskMaterial(baseGuid, stripeGuid, stripeGuid, metalScale: 0.5f, glossScale: 0.5f + 1f / 4096);
        string constantRed = Guid.NewGuid().ToString("N");
        Save("ConstantRed", constantRed, new color(1, 0, 1, 0.5f), new color(1, 1, 0, 1));
        string constantGloss = MaskMaterial(baseGuid, stripeGuid, constantRed, metalScale: 0.5f, glossScale: 1f + 1f / 4096);
        string constantMetal = MaskMaterial(baseGuid, constantRed, stripeGuid, metalScale: 1f + 1f / 4096,
            glossScale: -0.5f, glossOffset: 0.25f);
        string outlineGuid = Guid.NewGuid().ToString("N"), tiledOutlineGuid = Guid.NewGuid().ToString("N");
        WriteReflectionMaterial(outlineGuid, $$"""
              m_Name: Outline mask
              m_Shader: {fileID: 4800000, guid: efa77a80ca0344749b4f19fdd5891cbe}
              m_SavedProperties:
                m_TexEnvs:
                - _MainTex:
                    m_Texture: {fileID: 2800000, guid: {{stripeGuid}}}
                - _OutlineWidthMask:
                    m_Texture: {fileID: 2800000, guid: {{metalGuid}}}
                    m_Scale: {x: 0, y: 0}
            """);
        WriteReflectionMaterial(tiledOutlineGuid, $$"""
              m_Name: Tiled outline mask
              m_Parent: {fileID: 2100000, guid: {{outlineGuid}}}
              m_SavedProperties:
                m_TexEnvs:
                - _MainTex:
                    m_Texture: {fileID: 2800000, guid: {{stripeGuid}}}
                    m_Scale: {x: 2, y: 1}
                    m_Offset: {x: 0.5, y: 0}
            """);
        using var package = UnityPackage.Open(prefab);
        Bitmap2D Bake(LilToonInfo info) => VrchatMaterialBuilder.CompositeMainLayers(package, info,
            LilToonMainTextureBakePlan.Create(info))?.Pixels;
        foreach (bool damageSecond in new[] { true, false })
        {
            var layered = new LilToonInfo { Name = "Optional layer inputs", MainTexGuid = redGuid, MainGradationStrength = 0.25f,
                Main2nd = new() { Enabled = true, Color = new Vector4(1, 0, 0, 0.25f) },
                Main3rd = new() { Enabled = true, Color = new Vector4(0, 1, 0, 0.5f) },
                AlphaMaskGuid = maskGuid, AlphaMaskMode = 1 };
            var valid = damageSecond ? layered.Main3rd : layered.Main2nd;
            var damaged = damageSecond ? layered.Main2nd : layered.Main3rd;
            valid.TextureGuid = layerGuid;
            var expected = Bake(layered);
            damaged.TextureGuid = damaged.MaskGuid = corrupt;
            layered.MainColorAdjustMaskGuid = layered.MainGradationTexGuid = corrupt;
            var actual = Bake(layered);
            Check(actual.Size == expected.Size && actual.GetPixel(0, 0).Equals(expected.GetPixel(0, 0)) &&
                actual.GetPixel(1, 0).Equals(expected.GetPixel(1, 0)) &&
                actual.GetPixel(0, 0).a == 1 && actual.GetPixel(1, 0).a == 0,
                $"Damaged color inputs use the shader defaults and preserve the other layer and alpha (damaged layer {(damageSecond ? 2 : 3)})");
        }
        var info = new LilToonInfo { Name = "Layer regression", MainTexGuid = baseGuid,
            Main2nd = new() { Enabled = true, TextureGuid = layerGuid } };
        var baked = Bake(info);
        Check(Near(baked.GetPixel(0, 0).r, 0.7366f) && Near(baked.GetPixel(0, 0).a, 0.4f) &&
              Near(baked.GetPixel(1, 0).r, 0), "Half-alpha overlay blends in linear light and keeps base alpha; transparent pixels leave base intact");
        info.Main2nd.Offset = new Vector2(0.5f, 0);
        baked = Bake(info);
        Check(Near(baked.GetPixel(0, 0).r, 0) && baked.GetPixel(1, 0).r > 0.7f,
            "Layer offset and repeat wrapping move the overlay to the correct texel");
        info.Main2nd.MaskGuid = maskGuid;
        baked = Bake(info);
        Check(Near(baked.GetPixel(1, 0).r, 0), "Blend mask uses main UV, independently of layer offset");
        info.Main2nd = new() { Enabled = true, Color = new Vector4(0.5f, 0.5f, 0.5f, 1) };
        info.Main3rd = new() { Enabled = true, Color = new Vector4(0.5f, 0.5f, 0.5f, 1) };
        foreach (var (mode, expected) in new[] { (0, 0.5f), (1, 0.6858f), (2, 0.6517f), (3, 0.237f) })
        {
            info.Main3rd.BlendMode = mode;
            Check(Near(Bake(info).GetPixel(0, 0).r, expected), $"3rd layer applies blend mode {mode} after 2nd, including unassigned white textures");
        }
        info.Main3rd.Enabled = false;
        info.AlphaMode = "cutout";
        info.Main2nd.Color = new Vector4(1, 1, 1, 0.5f);
        foreach (var (mode, expected) in new[] { (1, 0.5f), (2, 0.2f), (3, 0.9f), (4, 0f) })
        {
            info.Main2nd.AlphaMode = mode;
            Check(Near(Bake(info).GetPixel(0, 0).a, expected), $"Layer alpha mode {mode} updates cutout alpha");
        }

        var parent = LilToonConverter.Parse(Doc("""
              m_Floats:
              - _UseMain2ndTex: 1
              - _Main2ndTex_UVMode: 1
              - _Main2ndTexBlendMode: 3
              m_TexEnvs:
              - _Main2ndTex:
                  m_Texture: {fileID: 2800000, guid: 22222222222222222222222222222222}
                  m_Scale: {x: 2, y: 3}
              m_Colors:
              - _Color2nd: {r: 0.2, g: 0.3, b: 0.4, a: 0.5}
            """));
        var inherited = LilToonConverter.Parse(Doc("""
              m_Floats:
              - _Main2ndTex_UVMode: 0
              m_TexEnvs:
              - _Main2ndTex:
                  m_Texture: {fileID: 0}
            """), parent);
        Check(inherited.Main2nd.Enabled && inherited.Main2nd.TextureGuid == null &&
              inherited.Main2nd.Scale == new Vector2(2, 3) && inherited.Main2nd.Color.W == 0.5f &&
              inherited.Main2nd.BlendMode == 3 && inherited.Main2nd.UVMode == 0 &&
              parent.Main2nd.TextureGuid == layerGuid && parent.Main2nd.UVMode == 1,
            "Material variants inherit layer settings and can clear texture/UV restrictions without mutating parent");

        var rejected = await VrchatMaterialBuilder.BakeMainLayers(root, package, parent, LilToonMainTextureBakePlan.Create(parent));
        Check(rejected.Texture == null && rejected.Image == null, "Unsupported UV sets are diagnosed instead of baked as UV0");
        var provider = await VrchatMaterialBuilder.BakeMainLayers(root, package, info, LilToonMainTextureBakePlan.Create(info));
        Check(provider.Texture?.URL.Value != null && provider.Image != null, "Composited texture is saved to LocalDB and exposed through a texture provider");

        var alphaOnly = new LilToonInfo { MainTexGuid = redGuid, Color = new Vector4(0.2f, 0.3f, 0.4f, 0.5f),
            AlphaMaskGuid = maskGuid, AlphaMaskScale = 0.5f, AlphaMaskValue = 0.1f };
        // Source alpha 0.4 is tinted by 0.5 before the mask values 0.6 / 0.1.
        foreach (var (mode, first, second) in new[] { (1, 0.6f, 0.1f), (2, 0.12f, 0.02f), (3, 0.8f, 0.3f), (4, 0f, 0.1f) })
        {
            alphaOnly.AlphaMaskMode = mode;
            baked = Bake(alphaOnly);
            Check(Near(baked.GetPixel(0, 0).r, 1) && Near(baked.GetPixel(0, 0).g, 0) &&
                  Near(baked.GetPixel(0, 0).a, first) && Near(baked.GetPixel(1, 0).a, second),
                $"Alpha-only mode {mode} preserves untinted RGB and applies tint alpha before the mask");
        }
        alphaOnly.AlphaMaskMode = 1;
        alphaOnly.AlphaMaskTexOffset = new Vector2(0.5f, 0);
        Check(Near(Bake(alphaOnly).GetPixel(0, 0).a, 0.1f), "Alpha mask UV offset is baked");

        var colored = new LilToonInfo { Color = new Vector4(0.5f, 1, 1, 0.8f),
            Main2nd = new() { Enabled = true, Color = new Vector4(1, 0, 0, 0.5f), UVMode = 2 },
            Main3rd = new() { Enabled = true, Color = new Vector4(0, 0, 1, 0.25f), UVMode = 3 },
            AlphaMaskGuid = maskGuid, AlphaMaskMode = 2, AlphaMaskScale = 0.5f, AlphaMaskValue = 0.1f };
        var pixel = Bake(colored).GetPixel(0, 0);
        Check(Near(pixel.r, 0.705f) && Near(pixel.g, 0.646f) && Near(pixel.b, 0.812f) && Near(pixel.a, 0.48f),
            "Independent 1st/2nd/3rd tints and alpha are composed once, followed by alpha mask");

        var corrected = new LilToonInfo { MainTexGuid = redGuid, MainTexHSVG = new Vector4(1f / 3f, 1, 1, 1),
            MainColorAdjustMaskGuid = maskGuid };
        baked = Bake(corrected);
        Check(Near(baked.GetPixel(0, 0).g, 1) && Near(baked.GetPixel(0, 0).r, 0) &&
              Near(baked.GetPixel(1, 0).r, 1), "HSVG hue correction respects the color-adjust mask");
        corrected.MainColorAdjustMaskGuid = null;
        corrected.MainTexHSVG = new Vector4(0, 0, 0.5f, 1);
        pixel = Bake(corrected).GetPixel(0, 0);
        Check(Near(pixel.r, 0.735f) && Near(pixel.g, 0.735f) && Near(pixel.b, 0.735f),
            "HSVG saturation/value correction works without 2nd/3rd layers");
        corrected.MainTexHSVG = new Vector4(0, 1, 1, 1);
        corrected.MainGradationTexGuid = gradientGuid;
        corrected.MainGradationStrength = 1;
        pixel = Bake(corrected).GetPixel(0, 0);
        Check(Near(pixel.r, 0.5f) && Near(pixel.g, 0.25f) && Near(pixel.b, 0.75f),
            "Gradation-only bake follows the lookup's per-channel color mapping");

        // Exercise production material assignment too: the caller must retain tint only
        // for unbaked/alpha-only textures and reset UV transforms only after a successful bake.
        var reflectionCache = new Dictionary<string, VrchatMaterialBuilder.MetallicGlossResult>();
        var textureCache = new Dictionary<string, StaticTexture2D>();
        var tintMaterial = await Build(tintOnlyGuid);
        var reflection = await Build(reflectionGuid);
        var glossOnly = await Build(variantGuid);
        Check(reflection.Metallic.Value == 0.8f && reflection.Glossiness.Value == 0.2f &&
              reflection.MetallicGlossMapScale.Value == float2.One &&
              reflection.MetallicGlossMapOffset.Value == new float2(0.25f, 0),
            "lilToon keeps the scalar multipliers and composes main UV and mask transforms");
        async Task<Bitmap2D> ReadLinearTexture(StaticTexture2D texture)
        {
            Check(texture.PreferredProfile.Value == ColorProfile.Linear, "Packed masks use linear data");
            using var stream = await root.Engine.LocalDB.TryOpenAsset(texture.URL.Value);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            memory.Position = 0;
            return Bitmap2D.Load(memory, ".webp", false);
        }
        Task<Bitmap2D> ReadPacked(XiexeToonMaterial material) =>
            ReadLinearTexture((StaticTexture2D)material.MetallicGlossMap.Target);
        var directOutline = (StaticTexture2D)(await Build(outlineGuid)).OutlineMask.Target;
        var tiledOutline = (StaticTexture2D)(await Build(tiledOutlineGuid)).OutlineMask.Target;
        Check(tiledOutline != directOutline && directOutline.PreferredProfile.Value == ColorProfile.sRGB &&
              new[] { directOutline, tiledOutline }.All(mask => mask.WrapModeU.Value == TextureWrapMode.Repeat &&
                  mask.WrapModeV.Value == TextureWrapMode.Repeat && mask.FilterMode.Value == TextureFilterMode.Bilinear),
            "Direct and baked outline masks use linear-repeat sampling independently of the main sampler");
        var outlinePixels = await ReadLinearTexture(tiledOutline);
        Check(outlinePixels.Size == new int2(4, 1) && Enumerable.Range(0, 4).All(x =>
              Near(outlinePixels.GetPixel(x, 0).r, x % 2 == 0 ? 1f : 0.216f)),
            "Outline width uses transformed main UV and decodes sRGB red once, including in a material variant");
        async Task CheckPointMasks(string guid, Func<float, float> metal, Func<float, float> gloss, float sampleOffset = 0.25f / 16)
        {
            var material = await Build(guid);
            var bitmap = await ReadPacked(material);
            var texture = (StaticTexture2D)material.MetallicGlossMap.Target;
            bool clamp = texture.WrapModeU.Value == TextureWrapMode.Clamp;
            Check(texture.FilterMode.Value == TextureFilterMode.Point && Enumerable.Range(-64, 160).All(i =>
            {
                float u = i / 16f + sampleOffset;
                float sampleU = u * material.MetallicGlossMapScale.Value.x + material.MetallicGlossMapOffset.Value.x;
                float wrapped = clamp ? Math.Clamp(sampleU, 0f, 1f) : sampleU - MathF.Floor(sampleU);
                int x = Math.Min((int)(wrapped * bitmap.Size.x), bitmap.Size.x - 1);
                var pixel = bitmap.GetPixel(x, 0);
                return Near(pixel.r, metal(u)) && Near(pixel.a, gloss(u));
            }), $"Packed metal and gloss match source UVs inside and outside the first tile (scale {material.MetallicGlossMapScale.Value.x})");
        }
        static float PointStripe(float u) => u - MathF.Floor(u) < 0.5f ? 0f : 1f;
        await CheckPointMasks(clampedGloss, _ => 0.5f, u => u * 0.5f - 0.25f < 0.5f ? 0f : 1f);
        await CheckPointMasks(clampedPair, u => u < -1.5f ? 0f : 1f, u => u > 2 ? 0f : 1f);
        await CheckPointMasks(fixedGloss, u => PointStripe(u * -0.5f + 0.25f), _ => 1f);
        await CheckPointMasks(fractionalPair, u => PointStripe(u * 0.5f), u => PointStripe(u * -0.75f));
        await CheckPointMasks(constantGloss, u => PointStripe(u * 0.5f), _ => 1f);
        await CheckPointMasks(constantMetal, _ => 1f, u => PointStripe(u * -0.5f + 0.25f));
        Check((await ReadPacked(await Build(longPeriod))).Size.x <= 64, "A long common repeat period keeps the packed mask bounded");
        var shifted = await Build(shiftedShadow);
        var embedded = await Build(inlinePixels);
        var inlineMap = await ReadPacked(embedded);
        var sparseMaterial = await Build(sparse);
        var zeroMaterial = await Build(explicitZero);
        Check(new[] { embedded.MainTexture.Target, embedded.MetallicGlossMap.Target }.Cast<StaticTexture2D>()
            .All(t => t.WrapModeU.Value == TextureWrapMode.Clamp && t.WrapModeV.Value == TextureWrapMode.Clamp),
            "A native Texture2D's shared wrap mode reaches both the main and packed textures");
        Check(embedded.MainTexture.Target is StaticTexture2D nativeMain &&
            nativeMain.PreferredProfile.Value == ColorProfile.Linear &&
            Near(inlineMap.GetPixel(0, 0).r, 64f / 255) && Near(inlineMap.GetPixel(1, 0).r, 192f / 255),
            $"Native YAML's byte count and pixel payload decode a linear main and metallic map (R={inlineMap.GetPixel(0, 0).r})");
        Check(sparseMaterial.BlendMode.Value == BlendMode.Cutout && sparseMaterial.RenderQueue.Value == 2450 &&
            sparseMaterial.ShadowRamp.Target != null && sparseMaterial.Glossiness.Value == 1 &&
            sparseMaterial.SpecularIntensity.Value == 1 && Near(sparseMaterial.Reflectivity.Value, 0.04f) &&
            zeroMaterial.ShadowRamp.Target != null && zeroMaterial.Glossiness.Value == 0 &&
            zeroMaterial.SpecularArea.Value == 0.5f &&
            zeroMaterial.SpecularIntensity.Value == 0 && zeroMaterial.Reflectivity.Value == 0,
            "A declared lilToon shader selects the shadow and reflection defaults, and its variant can explicitly clear them");
        var mainSampler = (StaticTexture2D)shifted.MainTexture.Target;
        var border = (StaticTexture2D)shifted.OcclusionMap.Target;
        Check(border.PreferredProfile.Value == ColorProfile.Linear && border.WrapModeU.Value == TextureWrapMode.Repeat &&
            border.WrapModeV.Value == TextureWrapMode.Repeat && border.FilterMode.Value == TextureFilterMode.Bilinear &&
            shifted.OcclusionMapScale.Value == float2.One && shifted.OcclusionMapOffset.Value == new float2(0.5f, 0),
            "Shadow border uses main UV and a dedicated linear-repeat sampler even when sharing the main image");
        Check(mainSampler.FilterMode.Value == TextureFilterMode.Point && mainSampler.WrapModeU.Value == TextureWrapMode.Clamp &&
            mainSampler.WrapModeV.Value == TextureWrapMode.Clamp, "Xiexe shared sampler reads Clamp/Point from MainTexture");
        var bakedMain = (StaticTexture2D)(await Build(bakedMainGuid)).MainTexture.Target;
        Check(bakedMain.FilterMode.Value == TextureFilterMode.Point && bakedMain.WrapModeU.Value == TextureWrapMode.Clamp &&
            bakedMain.WrapModeV.Value == TextureWrapMode.Clamp && bakedMain.URL.Value != mainSampler.URL.Value,
            "A composited main texture retains the source Clamp/Point sampler");
        var shiftedPixels = await ReadLinearTexture((StaticTexture2D)shifted.ShadowRampMask.Target);
        var normalMask = (StaticTexture2D)(await Build(normalShadow)).ShadowRampMask.Target;
        var sdfMask = (StaticTexture2D)(await Build(inheritedSdf)).ShadowRampMask.Target;
        var normalPixels = await ReadLinearTexture(normalMask);
        var sdfPixels = await ReadLinearTexture(sdfMask);
        Check(Near(normalPixels.GetPixel(normalPixels.Size.x / 4, 0).r, 1) &&
            Near(sdfPixels.GetPixel(sdfPixels.Size.x / 4, 0).r, 0) &&
            Near(sdfPixels.GetPixel(3 * sdfPixels.Size.x / 4, 0).r, 0.5f),
            "Normal and inherited SDF masks sharing an image use red and linear alpha at the transformed UV");
        Check((await Build(flatShadow)).ShadowRampMask.Target == sparseMaterial.ShadowRampMask.Target &&
            (await Build(resetShadow)).ShadowRampMask.Target == normalMask,
            "Flat shadow keeps full ramp strength and a variant can restore normal mask sampling");
        var identityPixels = await ReadLinearTexture((StaticTexture2D)(await Build(identitySdf)).ShadowRampMask.Target);
        Check(identityPixels.Size.x == 2 && Near(identityPixels.GetPixel(0, 0).r, 0.5f) &&
            Near(identityPixels.GetPixel(1, 0).r, 0), "SDF masks use alpha even with identity UV and bilinear repeat");
        Check(Near(shiftedPixels.GetPixel(shiftedPixels.Size.x / 4, 0).r, 1) &&
            Near(shiftedPixels.GetPixel(3 * shiftedPixels.Size.x / 4, 0).r, 0) &&
            shifted.ShadowRampMaskScale.Value == float2.One && shifted.ShadowRampMaskOffset.Value == float2.Zero,
            "Raw UV0 samples shadow strength with the main texture transform even when the mask has its own transform");
        var phase = await ReadPacked(await Build(shiftedMetal));
        Check(phase.Size.x == 4 && Enumerable.Range(0, 4).All(x =>
            Near(phase.GetPixel(x, 0).r, x == 1 || x == 2 ? 1 : 0) && Near(phase.GetPixel(x, 0).a, x >= 2 ? 1 : 0)),
            "Point masks retain independent quarter-tile boundaries");
        var glossFallback = await ReadPacked(await Build(invalidMetal));
        var metalFallback = await ReadPacked(await Build(invalidGloss));
        Check(Enumerable.Range(0, 2).All(x => Near(glossFallback.GetPixel(x, 0).r, 1) &&
            Near(glossFallback.GetPixel(x, 0).a, x) && Near(metalFallback.GetPixel(x, 0).r, x) &&
            Near(metalFallback.GetPixel(x, 0).a, 1)), "A failed subasset or image decode drops only its own mask channel");
        var missingMain = await Build(invalidMain);
        Check(missingMain.MainTexture.Target == null && missingMain.MetallicGlossMap.Target != null,
            "An unsupported native main texture preserves the material and its valid reflection masks");
        var linearMaterial = await Build(shiftedLinear);
        var reused = await Build(shiftedLinearOther);
        Check(reused.MetallicGlossMap.Target == linearMaterial.MetallicGlossMap.Target &&
            Near(reused.MetallicGlossMapOffset.Value.x - linearMaterial.MetallicGlossMapOffset.Value.x, 0.5f),
            "Cached reflection masks keep the sampling grid and apply each material's main offset");
        var linearPixels = await ReadPacked(linearMaterial);
        static float Stripe(float u) => Math.Abs(2 * (u + 0.25f - MathF.Floor(u + 0.25f)) - 1);
        static (float Metal, float Gloss) SampleLinear(XiexeToonMaterial material, Bitmap2D pixels, float u)
        {
            int width = pixels.Size.x;
            float x = (u * material.MetallicGlossMapScale.Value.x + material.MetallicGlossMapOffset.Value.x) * width - 0.5f;
            int left = (int)MathF.Floor(x);
            int wrapped = (left % width + width) % width;
            color a = pixels.GetPixel(wrapped, 0), b = pixels.GetPixel((wrapped + 1) % width, 0);
            return (a.r + (b.r - a.r) * (x - left), a.a + (b.a - a.a) * (x - left));
        }
        Check(Enumerable.Range(-32, 97).All(i =>
        {
            float u = i / 64f;
            var sample = SampleLinear(linearMaterial, linearPixels, u);
            return Near(sample.Metal, Stripe(u + 0.375f)) && Near(sample.Gloss, Stripe(u + 0.125f));
        }), "Bilinear packed channels preserve both shifted gradients and their repeat seams");
        foreach (var (guid, width, fineGloss) in new[] { (detailedGloss, 8192, true), (detailedMetal, 6144, false) })
        {
            var material = await Build(guid);
            var pixels = await ReadPacked(material);
            Check(pixels.Size.x == width && Enumerable.Range(-1, width + 2).All(i =>
            {
                float u = i / (float)width;
                var sample = SampleLinear(material, pixels, u);
                return Near(fineGloss ? sample.Gloss : sample.Metal, i & 1) &&
                    Near(fineGloss ? sample.Metal : sample.Gloss, Stripe(u + 0.25f / width));
            }), $"Packing a 2-texel mask preserves all {width} alternating texels of the other channel");
        }
        await CheckPointMasks(sharedPhase, u => PointStripe(u + 1f / 1024), u => PointStripe(u + 0.25f + 1f / 1024),
            sampleOffset: -0.5f / 1024);
        var packed = await ReadPacked(reflection);
        var dangling = await Build(brokenReference);
        var tiny = await ReadPacked(await Build(tinyPhase));
        var fine = await ReadLinearTexture((StaticTexture2D)(await Build(shiftedFine)).ShadowRampMask.Target);
        // These original UVs become the centers of a black and a white texel after adding the half-texel shift.
        float AtU(float u)
        {
            float x = u * fine.Size.x - 0.5f;
            int left = (int)MathF.Floor(x);
            float a = fine.GetPixel(left, 0).r, b = fine.GetPixel(left + 1, 0).r;
            return a + (b - a) * (x - left);
        }
        float blackStrength = AtU(0.5f), whiteStrength = AtU(0.5f + 1f / 512);
        Check(dangling.MainTexture.Target == null && dangling.MetallicGlossMap.Target != null,
            "A missing native texture fileID cannot import its enclosing .asset as an image");
        Check(tiny.Size.x <= 64 && Near(tiny.GetPixel(tiny.Size.x / 4, 0).r, 0) &&
            Near(tiny.GetPixel(3 * tiny.Size.x / 4, 0).a, 1),
            $"A small phase difference on two texels keeps both masks within a bounded grid (width {tiny.Size.x})");
        Check(blackStrength < 0.18f && whiteStrength > 0.82f,
            $"A half-texel shift preserves alternating shadow strengths at 512 texels (black {blackStrength}, white {whiteStrength})");
        Check(Near(packed.GetPixel(0, 0).r, 0.215f) && Near(packed.GetPixel(0, 0).a, 1) &&
              Near(packed.GetPixel(1, 0).r, 1) && Near(packed.GetPixel(1, 0).a, 0),
            "Metallic R is linearized, smoothness R becomes alpha, and zero gloss preserves metallic");
        var glossPixels = await ReadPacked(glossOnly);
        Check(Near(glossPixels.GetPixel(0, 0).r, 1) && Near(glossPixels.GetPixel(1, 0).a, 0) &&
              tintMaterial.MetallicGlossMap.Target == null,
            "Variants can clear the metallic mask and retain inherited gloss with a neutral metallic channel");
        var tiledReflection = await Build(tiledReflectionGuid);
        var tiledMasks = await ReadPacked(tiledReflection);
        Check(tiledMasks.Size.y == 4096 && tiledReflection.MetallicGlossMapScale.Value == new float2(2, 4) &&
            Enumerable.Range(0, 4).All(band =>
            {
                color sample = tiledMasks.GetPixel(0, band * 1024 + 512);
                return Near(sample.r, ((band + 3) % 4) / 3f) && Near(sample.a, band / 3f);
            }), "4096-row masks keep shared vertical tiling live and shift metallic by +0.25 in Unity V");
        Check(tiledReflection.ShadowRampMask.Target is StaticTexture2D strengthMask &&
            strengthMask.PreferredProfile.Value == ColorProfile.Linear,
            "A linear strength mask keeps its numeric red value as the ramp V coordinate");
        var mixed = await ReadPacked(await Build(mixedTilingGuid));
        color mixedSample = mixed.GetPixel(0, 3686); // V ~= 0.55
        Check(mixed.Size.y == 8192 && Near(mixedSample.r, 2f / 3) && Near(mixedSample.a, 1f / 3),
            "Independent 4x and 3x tiling keeps both mask channels at the bake resolution limit");
        var alphaMaterial = await Build(alphaOnlyGuid);
        var colorMaterial = await Build(colorAlphaGuid);
        var tint = new colorX(0.2f, 0.3f, 0.4f, 0.5f, ColorProfile.sRGB);
        var cameraMaterial = await Build(cameraMaterialGuid);
        var embeddedCamera = await Build(nativeCameraMaterial);
        Check(embeddedCamera.MainTexture.Target == null && embeddedCamera.Color.Value == tint &&
            embeddedCamera.MainTextureScale.Value == new float2(2, 3),
            "A native RenderTexture subasset retains the dynamic main texture fallback without baking its layers");
        Check(cameraMaterial.MainTexture.Target == null && cameraMaterial.Color.Value == tint &&
              cameraMaterial.MainTextureScale.Value == new float2(2, 3) &&
              cameraMaterial.EmissionMap.Target is StaticTexture2D white && white.Slot.Name.Contains("White"),
            "Dynamic main texture retains tint and UVs and uses the white emission fallback");
        Check(tintMaterial.Color.Value == tint && tintMaterial.MainTextureScale.Value == new float2(2, 3),
            "Production no-bake path retains material tint and texture transform");
        Check(alphaMaterial.Color.Value == new colorX(0.2f, 0.3f, 0.4f, 1f, ColorProfile.sRGB) &&
              alphaMaterial.MainTextureScale.Value == float2.One &&
              alphaMaterial.MainTextureOffset.Value == new float2(0.05f, 0),
            "Production alpha-only path retains RGB tint and the transformed alpha mask boundaries");
        Check(colorMaterial.Color.Value == new colorX(1, 1, 1, 1, ColorProfile.sRGB) &&
              colorMaterial.MainTextureScale.Value == float2.One,
            "Production color+alpha path resets tint to white, preventing double multiplication");
        var missingAlphaMaterial = await Build(missingAlphaGuid);
        Check(missingAlphaMaterial.Color.Value == new colorX(1, 1, 1, 1, ColorProfile.sRGB) &&
              missingAlphaMaterial.MainTextureScale.Value == float2.One,
            "Missing alpha mask does not prevent production color baking");
        var withLayer = await Build(corruptAlphaWithLayer);
        Check(withLayer.Color.Value == missingAlphaMaterial.Color.Value &&
            withLayer.MainTextureScale.Value == float2.One && withLayer.MainTextureOffset.Value == missingAlphaMaterial.MainTextureOffset.Value &&
            ((StaticTexture2D)withLayer.MainTexture.Target).URL.Value ==
            ((StaticTexture2D)missingAlphaMaterial.MainTexture.Target).URL.Value,
            "A corrupt alpha mask preserves the same baked layer pixels and tint as a missing alpha mask");
        var withoutLayer = await Build(corruptAlphaOnly);
        Check(withoutLayer.MainTexture.Target == tintMaterial.MainTexture.Target && withoutLayer.Color.Value == tint &&
            withoutLayer.MainTextureScale.Value == new float2(2, 3) && withoutLayer.MainTextureOffset.Value == new float2(0.1f, 0.2f),
            "A corrupt alpha-only mask retains the cached source texture, RGBA tint and UV transform");

        async Task<XiexeToonMaterial> Build(string guid) => (XiexeToonMaterial)await VrchatMaterialBuilder.BuildMaterial(
            root, VrchatMaterialBuilder.ResolveMaterialInfo(guid, package), package, textureCache, reflectionCache);

        void SaveMaterial(string guid, int alphaMode, bool second, string alphaGuid = maskGuid,
            string mainGuid = redGuid, bool emission = false, long mainFileId = 2800000)
        {
            string path = Path.Combine(folder, "Assets", guid + ".mat");
            File.WriteAllText(path, $$"""
                --- !u!21 &2100000
                Material:
                  m_Name: Bake {{guid}}
                  m_SavedProperties:
                    m_Floats:
                    - _lilToonVersion: 44
                    - _UseOutline: 0
                    - _AlphaMaskMode: {{alphaMode}}
                    - _UseMain2ndTex: {{(second ? 1 : 0)}}
                    - _UseEmission: {{(emission ? 1 : 0)}}
                    - _EmissionMainStrength: 1
                    m_Colors:
                    - _Color: {r: 0.2, g: 0.3, b: 0.4, a: 0.5}
                    - _Color2nd: {r: 0.3, g: 0.4, b: 0.5, a: 0.6}
                    m_TexEnvs:
                    - _MainTex:
                        m_Texture: {fileID: {{mainFileId}}, guid: {{mainGuid}}}
                        m_Scale: {x: 2, y: 3}
                        m_Offset: {x: 0.1, y: 0.2}
                    - _AlphaMask:
                        m_Texture: {fileID: 2800000, guid: {{alphaGuid}}}
                """);
            File.WriteAllText(path + ".meta", "guid: " + guid);
        }

        void Save(string name, string guid, params color[] pixels)
        {
            var bitmap = new Bitmap2D(pixels.Length, 1, TextureFormat.RGBA32, false, ColorProfile.sRGB);
            for (int x = 0; x < pixels.Length; x++) bitmap.SetPixel(x, 0, pixels[x]);
            string path = Path.Combine(folder, "Assets", name + ".png");
            if (!bitmap.Save(path)) throw new Exception("Could not save texture fixture");
            File.WriteAllText(path + ".meta", $"guid: {guid}\nTextureImporter:\n  textureSettings:\n    filterMode: 0\n");
        }
    }

    private static YamlDocument Doc(string properties) => UnityYaml.ParseDocuments(
        "--- !u!21 &2100000\nMaterial:\n  m_Name: Layer test\n  m_SavedProperties:\n" +
        string.Join("\n", properties.Split('\n').Select(line => "  " + line))).Single();
    private static bool Near(float a, float b) => MathF.Abs(a - b) < 0.008f;
    private static void Check(bool success, string message)
    {
        if (!success) throw new Exception(message);
        Console.WriteLine("PASS: " + message);
    }
}
