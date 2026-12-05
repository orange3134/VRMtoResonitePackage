using System.Numerics;
using Elements.Assets;
using Elements.Core;
using Renderite.Shared;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;

internal static class MaterialEquivalenceChecks
{
    // Reference sampler for Repeat. Decode RGB before interpolation; alpha is always linear.
    internal static float Sample(Bitmap2D image, Vector2 uv, bool point, bool alpha = false)
    {
        float x = uv.X * image.Size.x, y = uv.Y * image.Size.y;
        float Pixel(int i, int j)
        {
            static int Wrap(int index, int size) => (index % size + size) % size;
            var c = image.GetPixel(Wrap(i, image.Size.x), image.Size.y - 1 - Wrap(j, image.Size.y));
            if (alpha) return c.a;
            if (image.Profile != ColorProfile.sRGB) return c.r;
            return c.r <= 0.04045f ? c.r / 12.92f : MathF.Pow((c.r + 0.055f) / 1.055f, 2.4f);
        }
        if (point) return Pixel((int)MathF.Floor(x), (int)MathF.Floor(y));
        x -= 0.5f; y -= 0.5f;
        int left = (int)MathF.Floor(x), bottom = (int)MathF.Floor(y);
        return float.Lerp(float.Lerp(Pixel(left, bottom), Pixel(left + 1, bottom), x - left),
            float.Lerp(Pixel(left, bottom + 1), Pixel(left + 1, bottom + 1), x - left), y - bottom);
    }

    public static void Run()
    {
        string folder = Path.Combine(Environment.CurrentDirectory, ".tmp_verify", "material-equivalence", Guid.NewGuid().ToString("N"));
        string assets = Directory.CreateDirectory(Path.Combine(folder, "Assets")).FullName;
        Directory.CreateDirectory(Path.Combine(folder, "ProjectSettings"));
        string prefab = Path.Combine(assets, "Test.prefab");
        File.WriteAllText(prefab, "%YAML 1.1\n");
        File.WriteAllText(prefab + ".meta", $"guid: {Guid.NewGuid():N}\n");
        var pattern = new Bitmap2D(2, 2, TextureFormat.RGBA32, false, ColorProfile.Linear);
        for (int y = 0; y < 2; y++)
            for (int x = 0; x < 2; x++) pattern.SetPixel(x, y, x == y ? color.Black : color.White);
        var white = new Bitmap2D(1, 1, TextureFormat.RGBA32, false, ColorProfile.Linear);
        white.SetPixel(0, 0, color.White);
        string Texture(Bitmap2D image, bool point)
        {
            string guid = Guid.NewGuid().ToString("N"), path = Path.Combine(assets, guid + ".png");
            if (!image.Save(path)) throw new IOException(path);
            File.WriteAllText(path + ".meta", $"guid: {guid}\nTextureImporter:\n  mipmaps:\n    sRGBTexture: 0\n  textureSettings:\n    filterMode: {(point ? 0 : 1)}\n");
            return guid;
        }
        string neutral = Texture(white, false), linear = Texture(pattern, false), nearest = Texture(pattern, true);
        string Material(string parent, bool? enabled, bool? assignMaps)
        {
            string guid = Guid.NewGuid().ToString("N"), path = Path.Combine(assets, guid + ".mat");
            string reference = parent == null ? "m_Shader: {fileID: 4800000, guid: df12117ecd77c31469c224178886498e}"
                : $"m_Parent: {{fileID: 2100000, guid: {parent}}}";
            string props = "";
            if (enabled.HasValue)
                props += "    m_Floats:\n" + string.Concat(new[]{"_UseEmission","_UseMatCap","_UseBumpMap"}
                    .Select(key => $"    - {key}: {(enabled.Value ? 1 : 0)}\n"));
            if (assignMaps.HasValue)
            {
                props += "    m_TexEnvs:\n";
                foreach (var (key, image) in new[] { ("_EmissionMap", linear), ("_MatCapTex", nearest), ("_BumpMap", neutral) })
                {
                    string ptr = assignMaps.Value ? $"{{fileID: 2800000, guid: {image}}}" : "{fileID: 0}";
                    props += $"    - {key}:\n        m_Texture: {ptr}\n";
                }
            }
            File.WriteAllText(path, $"--- !u!21 &2100000\nMaterial:\n  {reference}\n  m_SavedProperties:\n{props}");
            File.WriteAllText(path + ".meta", $"guid: {guid}\n");
            return guid;
        }
        string direct = Material(null, true, true);
        string disabled = Material(null, false, true);
        string toggled = Material(disabled, true, null);
        string assigned = Material(Material(null, true, null), null, true);
        string cleared = Material(toggled, null, false);
        string restored = Material(Material(direct, false, null), true, null);
        using var package = UnityPackage.Open(prefab);
        foreach (string guid in new[] { direct, disabled, toggled, assigned, restored, cleared })
        {
            var info = VrchatMaterialBuilder.ResolveMaterialInfo(guid, package);
            bool active = guid != disabled, hasMaps = guid != cleared;
            if (info.UseEmission != active || info.UseMatcap != active || info.UseNormalMap != active ||
                info.EmissionMapGuid != (hasMaps ? linear : null) || info.MatcapGuid != (hasMaps ? nearest : null) ||
                info.NormalMapGuid != (hasMaps ? neutral : null))
                throw new Exception($"Inherited and direct feature/map assignments differ for {guid}");
        }
        Console.WriteLine("PASS: Direct, inherited, re-enabled and explicitly cleared maps resolve independently of feature toggles");
        foreach (bool point in new[] { false, true })
        foreach (Vector2 scale in new[] { Vector2.One, new Vector2(-2, 1) })
        {
            Vector2 offset = new(0.25f, -0.125f);
            string image = point ? nearest : linear;
            var info = new LilToonInfo { MainTexGuid = image, MainTexScale = scale, MainTexOffset = offset,
                AlphaMaskGuid = neutral, AlphaMaskMode = 2, EmissionMapGuid = image, EmissionMapScale = scale,
                EmissionMapOffset = offset, EmissionBlendMaskGuid = neutral };
            var main = VrchatMaterialBuilder.CompositeMainLayers(package, info, LilToonMainTextureBakePlan.Create(info));
            var emission = VrchatMaterialBuilder.CompositeEmissionMap(package, info, null);
            info.EmissionMapGuid = null;
            info.EmissionMainStrength = 1;
            var fromMain = VrchatMaterialBuilder.CompositeEmissionMap(package, info, main);
            foreach (var baked in new[] { main, emission, fromMain })
            for (int i = -21; i < 27; i++)
            for (int j = -9; j < 11; j++)
            {
                Vector2 uv = new((i + 0.125f) / 16, (j + 0.375f) / 8);
                float expected = Sample(pattern, uv * scale + offset, point);
                float actual = Sample(baked.Pixels, uv * baked.Scale + baked.Offset, point);
                if (Math.Abs(expected - actual) > 0.008f)
                    throw new Exception($"Neutral mask changed sample at {uv}: {expected} vs {actual}");
            }
        }
        Console.WriteLine("PASS: Neutral masks preserve direct samples across main, emission and reused main pixels at the same mesh UV");
        // The reference pattern has two texels per axis. Measure in source texels.
        static float DistanceToEdge(float coord) => Math.Abs(coord * 2 - MathF.Round(coord * 2));
        foreach (float angle in new[] { 0f, MathF.PI / 2, MathF.PI / 6 })
        {
            var layer = new LilToonMainLayer { Enabled = true, TextureGuid = nearest,
                Angle = angle, Offset = new(0.125f, -0.25f) };
            var info = new LilToonInfo { MainTexGuid = neutral, Main2nd = layer };
            var baked = VrchatMaterialBuilder.CompositeMainLayers(package, info, LilToonMainTextureBakePlan.Create(info));
            var rotation = Matrix3x2.CreateRotation(angle, new Vector2(0.5f));
            for (int x = 0; x < 32; x++)
            for (int y = 0; y < 32; y++)
            {
                var uv = new Vector2((x + 0.5f) / 32, (y + 0.5f) / 32);
                var source = Vector2.Transform(uv + layer.Offset, rotation);
                // Check the interior of each point texel, clear of its edges and the one-tile bake seam.
                if (uv.X < 0.125f || uv.X > 0.875f || uv.Y < 0.125f || uv.Y > 0.875f) continue;
                if (DistanceToEdge(source.X) < 0.25f || DistanceToEdge(source.Y) < 0.25f) continue;
                float expected = Sample(pattern, source, point: true);
                float actual = Sample(baked.Pixels, uv + baked.Offset, point: false);
                if (Math.Abs(expected - actual) > 0.008f)
                    throw new Exception($"Point layer on bilinear main changed texel interior at {uv}, angle {angle}: {expected} vs {actual}");
            }
        }
        Console.WriteLine("PASS: Bilinear output retains solid interiors of point layers with offsets and rotation");
        foreach (var (mainTiling, layerTiling, width) in new[] { (128, 1, 256), (1, 2048, 8192) })
        {
            var info = new LilToonInfo { MainTexGuid = linear, MainTexScale = new(mainTiling, 1),
                Main2nd = new() { Enabled = true, TextureGuid = nearest, Scale = new(layerTiling, 1) } };
            var baked = VrchatMaterialBuilder.CompositeMainLayers(package, info, LilToonMainTextureBakePlan.Create(info));
            if (baked.Pixels.Size.x != width)
                throw new Exception($"Mixed filters with tilings {mainTiling}/{layerTiling} produced width {baked.Pixels.Size.x}, expected {width}");
        }
        Console.WriteLine("PASS: Finer main detail is preserved and point-layer oversampling stays within the bake limit");
        var pointMain = new LilToonInfo { MainTexGuid = nearest, MainTexScale = new(128, 1), MainTexOffset = new(0.125f, 0),
            Main2nd = new() { Enabled = true, TextureGuid = linear, Color = new(1, 1, 1, 0.5f) } };
        var mixed = VrchatMaterialBuilder.CompositeMainLayers(package, pointMain, LilToonMainTextureBakePlan.Create(pointMain));
        if (mixed.Pixels.Size.x != 256)
            throw new Exception($"A coarse bilinear overlay inflated a 256-texel point axis to {mixed.Pixels.Size.x}");
        for (int i = -8; i <= 8; i++)
        foreach (float side in new[] { -0.125f, 0.125f })
        {
            var uv = new Vector2((i - 0.25f + side) / 256, 1.5f / mixed.Pixels.Size.y - mixed.Offset.Y);
            float original = Sample(pattern, uv * pointMain.MainTexScale + pointMain.MainTexOffset, true);
            float expected = (original + Sample(pattern, uv, false)) * 0.5f;
            if (Math.Abs(expected - Sample(mixed.Pixels, uv + mixed.Offset, true)) > 0.01f)
                throw new Exception($"A bilinear overlay displaced the point main's edge at {uv}");
        }
        foreach (int turn in new[] { 1, 2, 3 })
        {
            var layer = new LilToonMainLayer { Enabled = true, TextureGuid = linear,
                Angle = turn * (MathF.PI / 2), Offset = new(0.25f, 0.125f) };
            var info = new LilToonInfo { Main2nd = layer };
            var baked = VrchatMaterialBuilder.CompositeMainLayers(package, info, LilToonMainTextureBakePlan.Create(info));
            for (int i = -14; i < 32; i++)
            {
                Vector2 uv = new(i / 16f, (i % 7) / 9f), p = uv + layer.Offset;
                Vector2 sourceUV = turn switch { 1 => new(1 - p.Y, p.X), 2 => Vector2.One - p, _ => new(p.Y, 1 - p.X) };
                if (Math.Abs(Sample(pattern, sourceUV, false) - Sample(baked.Pixels, uv + baked.Offset, false)) > 0.008f)
                    throw new Exception($"Rotated layer shifted the pattern at {uv} (quarter turns: {turn})");
            }
        }
        Console.WriteLine("PASS: Shifted quarter-turn layers match direct sampling on both axes");
    }
}
