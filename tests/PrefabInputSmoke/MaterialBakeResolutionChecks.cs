using System.Numerics;
using System.Reflection;
using Elements.Assets;
using Elements.Core;
using Renderite.Shared;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;

internal static class MaterialBakeResolutionChecks
{
    public static void Run()
    {
        string folder = Path.Combine(Environment.CurrentDirectory, ".tmp_verify", "bake-resolution", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "Assets"));
        Directory.CreateDirectory(Path.Combine(folder, "ProjectSettings"));
        string prefab = Path.Combine(folder, "Assets/Test.prefab");
        File.WriteAllText(prefab, "%YAML 1.1\n");
        File.WriteAllText(prefab + ".meta", "guid: aabbccddeeff11223344556677889900\n");
        const string stripeGuid = "11111111111111111111111111111111";
        string imagePath = Path.Combine(folder, "Assets/Stripe.png");
        var stripe = new Bitmap2D(2, 1, TextureFormat.RGBA32, false, ColorProfile.sRGB);
        stripe.SetPixel(0, 0, new color(0, 0, 0, 1));
        stripe.SetPixel(1, 0, new color(1, 1, 1, 1));
        if (!stripe.Save(imagePath)) throw new Exception("Could not save stripe fixture");
        File.WriteAllText(imagePath + ".meta", $"guid: {stripeGuid}\nTextureImporter:\n  textureSettings:\n    filterMode: 0\n");
        string rowGuid = Guid.NewGuid().ToString("N");
        string rowPath = Path.Combine(folder, "Assets/Rows.png");
        var rows = new Bitmap2D(1, 4, TextureFormat.RGBA32, false, ColorProfile.sRGB);
        color[] bands = { new(1, 0, 0, 1), new(0, 1, 0, 1), new(0, 0, 1, 1), color.White };
        for (int row = 0; row < bands.Length; row++) rows.SetPixel(0, row, bands[row]);
        if (!rows.Save(rowPath)) throw new Exception("Could not save row fixture");
        File.WriteAllText(rowPath + ".meta", $"guid: {rowGuid}\n");
        string Texture(string name, color left, color right, bool srgb, int wrap, int filter)
        {
            string guid = Guid.NewGuid().ToString("N");
            string path = Path.Combine(folder, "Assets", name + ".png");
            var bitmap = new Bitmap2D(2, 2, TextureFormat.RGBA32, false, ColorProfile.sRGB);
            for (int y = 0; y < 2; y++)
                for (int x = 0; x < 2; x++) bitmap.SetPixel(x, y, x == y ? left : right);
            if (!bitmap.Save(path)) throw new Exception("Could not save " + name);
            File.WriteAllText(path + ".meta", $"guid: {guid}\nTextureImporter:\n  mipmaps:\n    sRGBTexture: {(srgb ? 1 : 0)}\n  textureSettings:\n    wrapU: {wrap}\n    wrapV: {wrap}\n    filterMode: {filter}\n");
            return guid;
        }
        string mainPoint = Texture("MainPoint", new color(1, 1, 1, 0.8f), new color(1, 1, 1, 0.8f), true, 0, 0);
        string mainLinear = Texture("MainLinear", new color(1, 1, 1, 0.8f), new color(1, 1, 1, 0.8f), true, 0, 1);
        string clampedMask = Texture("ClampedMask", new color(0, 0, 0, 1), new color(1, 1, 1, 1), false, 1, 1);
        string pointMask = Texture("PointMask", new color(0, 0, 0, 1), new color(1, 1, 1, 1), false, 1, 0);
        string grayLinear = Texture("GrayLinear", new color(0.3f, 0.3f, 0.3f, 1), new color(0.3f, 0.3f, 0.3f, 1), false, 1, 0);
        string graySrgb = Texture("GraySrgb", new color(0.3f, 0.3f, 0.3f, 1), new color(0.3f, 0.3f, 0.3f, 1), true, 1, 0);
        string redMask = Texture("ConstantRed", new color(0.3f, 0, 1, 0.5f), new color(0.3f, 1, 0, 1), false, 0, 0);
        using var package = UnityPackage.Open(prefab);
        Bitmap2D Bake(LilToonInfo info) => VrchatMaterialBuilder.CompositeMainLayers(package, info,
            LilToonMainTextureBakePlan.Create(info))?.Pixels;
        var failures = new List<string>();
        void Check(bool passed, string message)
        {
            Console.WriteLine((passed ? "PASS: " : "FAIL: ") + message);
            if (!passed) failures.Add(message);
        }
        // Distinct primaries make the alpha mix and the sRGB transfer independently observable.
        var shadow = LilToonConverter.Parse(UnityYaml.ParseDocuments("""
            --- !u!21 &2100000
            Material:
              m_SavedProperties:
                m_Floats:
                - _UseShadow: 1
                - _ShadowBorder: 0.75
                - _ShadowBlur: 0
                - _Shadow2ndBorder: 0.25
                - _Shadow2ndBlur: 0.5
                - _ShadowStrength: 1
                m_Colors:
                - _ShadowColor: {r: 1, g: 0, b: 0, a: 1}
                - _Shadow2ndColor: {r: 0, g: 0, b: 1, a: 0.5}
                - _ShadowBorderColor: {r: 0, g: 0, b: 0, a: 1}
            """).Single());
        color dark = VrchatMaterialBuilder.SampleLilToonShadow(shadow, 0f);
        color middle = VrchatMaterialBuilder.SampleLilToonShadow(shadow, 0.25f);
        color first = VrchatMaterialBuilder.SampleLilToonShadow(shadow, 0.5f);
        color light = VrchatMaterialBuilder.SampleLilToonShadow(shadow, 0.75f);
        Check(Math.Abs(dark.r - 0.5f) < 0.0001f && Math.Abs(dark.b - dark.r) < 0.0001f &&
            Math.Abs(middle.r - 0.75f) < 0.0001f && Math.Abs(middle.b - 0.25f) < 0.0001f &&
            first.r > 0.999f && first.b == 0f && light.g > 0.999f,
            "Second shadow uses its own opacity and blur in linear light; zero first blur makes a hard edge");
        var shadowRamp = VrchatMaterialBuilder.BakeShadowRamp(shadow);
        int shadowColumn = shadowRamp.Size.x / 2;
        float MaskedGreen(int row) => shadowRamp.GetPixel(shadowColumn, row).g;
        // R=128/255 blends black with white in linear light, giving sRGB byte 187.
        Check(MaskedGreen(0) == 0f && Math.Abs(MaskedGreen(127) - 187 / 255f) < 0.001f &&
            MaskedGreen(shadowRamp.Size.y - 1) == 1f,
            "White, gray and black mask values select full, partial and neutral shading from top to bottom");
        var shadowVariant = LilToonConverter.Parse(UnityYaml.ParseDocuments("""
            --- !u!21 &2100000
            Material:
              m_SavedProperties:
                m_Floats:
                - _Shadow2ndBlur: 0
                - _ShadowStrength: 0
            """).Single(), shadow);
        Check(shadowVariant.Shadow2ndColor == shadow.Shadow2ndColor && shadowVariant.Shadow2ndBorder == 0.25f &&
            shadowVariant.Shadow2ndBlur == 0f && VrchatMaterialBuilder.SampleLilToonShadow(shadowVariant, 0f).g > 0.999f,
            "Material variants inherit the second shadow and honor explicit zero blur and shadow strength");
        var clearShadow = LilToonConverter.Parse(UnityYaml.ParseDocuments("""
            --- !u!21 &2100000
            Material:
              m_SavedProperties:
                m_Colors:
                - _Shadow2ndColor: {r: 0, g: 1, b: 0, a: 0}
            """).Single(), shadow);
        Check(clearShadow.Shadow2ndColor.W == 0f && shadow.Shadow2ndColor.W == 0.5f,
            "A variant can disable its inherited second shadow without changing the parent");
        clearShadow.ShadowStrength = 0.5f;
        var disabled = VrchatMaterialBuilder.BakeShadowRamp(clearShadow);
        clearShadow.Shadow2ndColor = clearShadow.ShadowColor with { W = 0.0001f };
        var barelyEnabled = VrchatMaterialBuilder.BakeShadowRamp(clearShadow);
        Check(disabled.Size == barelyEnabled.Size && Math.Abs(disabled.GetPixel(0, 0).g - 188 / 255f) < 0.001f &&
            Enumerable.Range(0, disabled.Size.x).All(x => disabled.GetPixel(x, 0) == barelyEnabled.GetPixel(x, 0)),
            "Enabling an identical second tint keeps the entire first-shadow ramp");
        var minimal = UnityYaml.ParseDocuments("--- !u!21 &2100000\nMaterial:\n  m_SavedProperties:\n    m_Floats:\n    - _UseShadow: 1\n").Single();
        var defaults = LilToonConverter.Parse(minimal);
        var lite = LilToonConverter.Parse(minimal, null, false, false, "Hidden/lilToonLite");
        Check(defaults.Shadow2ndColor == new Vector4(0.68f, 0.66f, 0.79f, 1f) &&
            defaults.ShadowColor == new Vector4(0.82f, 0.76f, 0.85f, 1f) && lite.Shadow2ndColor.W == 0f,
            "Omitted colors use the regular lilToon shader defaults only for the regular shader");
        var tiled = new LilToonInfo { MainTexGuid = stripeGuid, MainTexScale = new Vector2(2, 1),
            Main2nd = new() { Enabled = true, Color = Vector4.Zero } };
        var baked = Bake(tiled);
        Check(baked.Size.x >= 4 && Enumerable.Range(0, 4).All(x =>
            Math.Abs(baked.GetPixel(x * baked.Size.x / 4, 0).r - x % 2) < 0.01f),
            $"Tiled main retains black/white/black/white with transparent overlay (size {baked.Size})");
        tiled.MainTexScale = new Vector2(-2, 1);
        tiled.MainTexOffset = new Vector2(1, 0);
        baked = Bake(tiled);
        Check(baked.Size.x >= 4 && Enumerable.Range(0, 4).All(x =>
            Math.Abs(baked.GetPixel(x * baked.Size.x / 4, 0).r - (1 - x % 2)) < 0.01f),
            "Negative main tiling and offset preserve reversed stripes");
        foreach (bool third in new[] { false, true })
        {
            var rotated = new LilToonInfo();
            var layer = third ? rotated.Main3rd : rotated.Main2nd;
            layer.Enabled = true;
            layer.TextureGuid = stripeGuid;
            layer.Angle = MathF.PI / 2;
            baked = Bake(rotated);
            Check(baked.Size.y >= 2 && baked.GetPixel(0, 0).r < 0.01f &&
                baked.GetPixel(0, baked.Size.y - 1).r > 0.99f,
                $"A +90 degree {(third ? "3rd" : "2nd")} layer samples left (black) at the top and right (white) at the bottom");
        }
        var shifted = new LilToonInfo { MainTexGuid = rowGuid, MainTexOffset = new Vector2(0, 0.25f),
            AlphaMaskGuid = rowGuid, AlphaMaskMode = 1, AlphaMaskTexOffset = new Vector2(0, -0.25f) };
        baked = Bake(shifted);
        Check(baked.Size == new int2(1, 4) && Enumerable.Range(0, 4).All(row =>
        {
            var expected = bands[(row + 3) % 4];
            return baked.GetPixel(0, row) == new color(expected.r, expected.g, expected.b, bands[row].r);
        }),
            "Positive V wraps the bottom color to the top; the opposite alpha mask offset restores the unshifted alpha pattern");
        var masked = new LilToonInfo { MainTexScale = new Vector2(2, 1),
            Main2nd = new() { Enabled = true, Color = new Vector4(0, 0, 0, 1), MaskGuid = stripeGuid,
                Scale = new Vector2(100, 100) } };
        baked = Bake(masked);
        Check(baked.Size.x == 4 && baked.GetPixel(0, 0).r > 0.99f && baked.GetPixel(1, 0).r < 0.01f,
            "Layer blend mask density follows main UV, not the color-only layer transform");
        var alpha = new LilToonInfo { MainTexScale = new Vector2(2, 1),
            AlphaMaskGuid = stripeGuid, AlphaMaskMode = 1, AlphaMaskTexScale = new Vector2(3, 1) };
        baked = Bake(alpha);
        Check(baked.Size.x == 12 && Enumerable.Range(0, 12).All(x =>
            Math.Abs(baked.GetPixel(x, 0).a - x % 2) < 0.01f),
            "Alpha mask density includes both main and mask tiling");
        var adjusted = new LilToonInfo { MainTexScale = new Vector2(2, 1),
            MainTexHSVG = new Vector4(0, 1, 0, 1), MainColorAdjustMaskGuid = stripeGuid };
        baked = Bake(adjusted);
        Check(baked.Size.x == 4 && baked.GetPixel(0, 0).r > 0.99f && baked.GetPixel(1, 0).r < 0.01f,
            "Color-adjust mask density includes main tiling");
        tiled.MainTexScale = Vector2.One;
        tiled.MainTexOffset = Vector2.Zero;
        baked = Bake(tiled);
        Check(baked.Size == new int2(2, 1) && baked.GetPixel(0, 0).r < 0.01f && baked.GetPixel(1, 0).r > 0.99f,
            "Identity transforms preserve original resolution and pixels");
        var maskedStripe = Bake(new LilToonInfo { MainTexGuid = stripeGuid, AlphaMode = "transparent",
            AlphaMaskGuid = redMask, AlphaMaskMode = 1, AlphaMaskTexScale = new Vector2(5000) });
        Check(maskedStripe.Size == new int2(2, 1) && maskedStripe.GetPixel(0, 0).r == 0 &&
            maskedStripe.GetPixel(1, 0).r == 1 && Math.Abs(maskedStripe.GetPixel(1, 0).a - 0.3f) < 0.01f,
            "A tiled alpha mask with constant red preserves the main image and applies its red value");
        foreach (float scale in new[] { 5000f, float.PositiveInfinity, float.NaN })
        {
            tiled.MainTexScale = new Vector2(scale, 1);
            bool rejected = false;
            try { Bake(tiled); }
            catch (InvalidOperationException)
            {
                rejected = true;
            }
            Check(rejected && tiled.MainTexGuid == stripeGuid && tiled.MainTexScale.X.Equals(scale),
                $"Unrepresentable density ({scale}) rejects the bake without mutating the source texture or transform");
        }
        foreach (var (mode, expected) in new[] { (1, 0.3f), (2, 0.12f), (3, 0.7f), (4, 0.1f) })
        {
            var tinted = new LilToonInfo { MainTexGuid = mainPoint, AlphaMode = "transparent",
                Color = new Vector4(0.2f, 0.4f, 0.6f, 0.5f), AlphaMaskGuid = grayLinear, AlphaMaskMode = mode };
            var alphaOnly = Bake(tinted).GetPixel(0, 0);
            var materialColor = LilToonMainTextureBakePlan.Create(tinted).MaterialColorAfterBake(tinted.Color);
            Check(materialColor == new Vector4(0.2f, 0.4f, 0.6f, 1) &&
                Math.Abs(alphaOnly.a * materialColor.W - expected) < 0.01f,
                $"Alpha mask mode {mode} retains RGB material tint and does not multiply alpha twice");
            tinted.Main2nd = new() { Enabled = true, Color = Vector4.Zero };
            var withLayer = Bake(tinted).GetPixel(0, 0);
            Check(LilToonMainTextureBakePlan.Create(tinted).MaterialColorAfterBake(tinted.Color) == Vector4.One,
                "Color bake resets the entire material tint");
            Check(Math.Abs(alphaOnly.a - expected) < 0.01f && Math.Abs(withLayer.a - expected) < 0.01f,
                $"Alpha mask mode {mode} applies tint before mask with or without an invisible layer (expected {expected}, got {alphaOnly.a}/{withLayer.a})");
            Check(alphaOnly.r > 0.99f && alphaOnly.g > 0.99f && alphaOnly.b > 0.99f,
                "Alpha-only bake leaves RGB tint for the material");
        }
        foreach (string kind in new[] { "alpha", "blend", "adjust" })
        {
            LilToonInfo Masked(string mainGuid, string maskGuid) => new()
            {
                MainTexGuid = mainGuid, MainTexScale = new Vector2(2, 2),
                AlphaMaskGuid = kind == "alpha" ? maskGuid : null, AlphaMaskMode = kind == "alpha" ? 1 : 0,
                Main2nd = new() { Enabled = kind == "blend", Color = new Vector4(0, 0, 0, 1), MaskGuid = maskGuid },
                MainTexHSVG = new Vector4(0, 1, kind == "adjust" ? 0 : 1, 1),
                MainColorAdjustMaskGuid = kind == "adjust" ? maskGuid : null,
            };
            float Value(color pixel) => kind == "alpha" ? pixel.a : pixel.r;
            var repeat = Bake(Masked(mainPoint, clampedMask));
            float blackMaskResult = kind == "alpha" ? 0 : 1;
            Check(Math.Abs(Value(repeat.GetPixel(2, 0)) - blackMaskResult) < 0.01f &&
                Math.Abs(Value(repeat.GetPixel(0, 2)) - blackMaskResult) < 0.01f,
                $"{kind} mask inherits main Repeat on both axes despite its own Clamp");
            foreach (bool point in new[] { false, true })
            {
                var filtered = Masked(point ? mainPoint : mainLinear, point ? clampedMask : pointMask);
                filtered.MainTexOffset = new Vector2(0.125f, 0);
                float maskValue = point ? 0 : 0.25f;
                float expected = kind == "alpha" ? maskValue : 1 - maskValue;
                var result = VrchatMaterialBuilder.CompositeMainLayers(package, filtered, LilToonMainTextureBakePlan.Create(filtered));
                float actual = MaterialEquivalenceChecks.Sample(result.Pixels,
                    new Vector2(0.125f, 0.875f) + result.Offset, point, alpha: kind == "alpha");
                Check(Math.Abs(actual - expected) < 0.01f,
                    $"{kind} mask inherits main {(point ? "Point" : "Bilinear")} filtering (expected {expected}, got {actual})");
            }
        }
        foreach (var (maskGuid, expected) in new[] { (grayLinear, 0.3f), (graySrgb, 0.0732f) })
        {
            float actual = Bake(new LilToonInfo { MainTexGuid = mainPoint,
                AlphaMaskGuid = maskGuid, AlphaMaskMode = 1 }).GetPixel(0, 0).a;
            Check(Math.Abs(actual - expected) < 0.01f, "Shared main sampler retains the mask's own color space");
        }
        const string dynamicGuid = "22222222222222222222222222222222";
        bool Dynamic(string guid) => guid == dynamicGuid;
        var dynamicLayer = new LilToonInfo {
            Main2nd = new() { Enabled = true, TextureGuid = dynamicGuid },
            Main3rd = new() { Enabled = true, TextureGuid = graySrgb } };
        var dynamicPlan = LilToonMainTextureBakePlan.Create(dynamicLayer, _ => true, Dynamic);
        Check(!dynamicPlan.Main2nd && dynamicPlan.Main3rd && dynamicPlan.Warnings.Single().Contains("RenderTexture"),
            "Dynamic second layer is reported and does not prevent the static third layer");
        Check(LilToonMainTextureBakePlan.Create(dynamicLayer, guid => guid != dynamicGuid, Dynamic).Main2nd,
            "Missing RenderTexture retains Unity's null/white fallback instead of becoming a dynamic stage");
        var staticThird = VrchatMaterialBuilder.CompositeMainLayers(package, dynamicLayer, dynamicPlan).Pixels;
        Check(Math.Abs(staticThird.GetPixel(0, 0).r - 0.3f) < 0.01f,
            "Remaining static layer is actually baked without decoding the RenderTexture");
        Check(!LilToonMainTextureBakePlan.Create(new LilToonInfo {
            MainTexGuid = dynamicGuid, Main2nd = new() { Enabled = true } }, _ => true, Dynamic).Required,
            "Dynamic base prevents baking dependent stages");
        var dynamicMasks = LilToonMainTextureBakePlan.Create(new LilToonInfo {
            MainTexHSVG = new Vector4(0, 0, 1, 1), MainColorAdjustMaskGuid = dynamicGuid,
            AlphaMaskMode = 1, AlphaMaskGuid = dynamicGuid,
            Main2nd = new() { Enabled = true, MaskGuid = dynamicGuid },
            Main3rd = new() { Enabled = true, TextureGuid = stripeGuid } }, _ => true, Dynamic);
        Check(!dynamicMasks.Main && !dynamicMasks.Main2nd && !dynamicMasks.Alpha && dynamicMasks.Main3rd,
            "Dynamic masks omit only their dependent stages");
        string invalidPath = Path.Combine(folder, "Assets/Invalid.png");
        File.WriteAllText(invalidPath, "not a PNG");
        var decode = typeof(VrchatMaterialBuilder).GetMethod("DecodeBitmap", BindingFlags.Static | BindingFlags.NonPublic,
            types: [typeof(UnityAsset)])!;
        try
        {
            decode.Invoke(null, new object[] { new UnityAsset { Guid = "invalid", LogicalPath = "Assets/Invalid.png", DiskPath = invalidPath } });
            Check(false, "Invalid image must fail with texture identity");
        }
        catch (TargetInvocationException error)
        {
            Check(error.InnerException is InvalidDataException && error.InnerException.Message.Contains("Assets/Invalid.png"),
                "Invalid image reports its identity rather than a null reference");
        }
        if (failures.Count != 0) throw new Exception(string.Join("\n", failures));
    }
}
