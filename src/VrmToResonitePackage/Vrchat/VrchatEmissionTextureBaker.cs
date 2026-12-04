using System.Numerics;
using Elements.Assets;
using Elements.Core;
using FrooxEngine;
using VrmToResonitePackage.Unity;
using ColorProfile = Renderite.Shared.ColorProfile;
using TextureFormat = Renderite.Shared.TextureFormat;

namespace VrmToResonitePackage.Vrchat;

internal static partial class VrchatMaterialBuilder
{
    private static async Task<StaticTexture2D> BakeEmissionMap(Slot assets, UnityPackage package,
        LilToonInfo info, Bitmap2D bakedMain, Dictionary<string, StaticTexture2D> textureCache)
    {
        bool Exists(string guid) => package.ByGuid(guid) is { IsRenderTexture: false, HasContent: true };
        bool hasMask = Exists(info.EmissionBlendMaskGuid);
        bool usesMain = info.EmissionMainStrength > 0 && (bakedMain != null || Exists(info.MainTexGuid));
        // A map alone already supports its own ST and UV selection; keep the cached source texture.
        if (!hasMask && !usesMain) return null;
        // A usable non-UV0 map wins. Import it once into the same cache used by the direct assignment.
        if (info.EmissionMapUVMode != 0 && Exists(info.EmissionMapGuid) &&
            await GetProcessedColorTexture(assets, package, info.EmissionMapGuid, textureCache, "EmissionMap") != null)
        {
            UniLog.Warning($"Emission bake on {info.Name} skipped: UV mode {info.EmissionMapUVMode} " +
                "cannot be combined with UV0 mask/main textures. Retaining the emission map and transform.");
            return null;
        }

        var engine = assets.Engine;
        Uri uri = null;
        ColorProfile profile = ColorProfile.sRGB;
        try
        {
            await default(ToBackground);
            var bitmap = CompositeEmissionMap(package, info, bakedMain);
            if (bitmap != null)
            {
                profile = bitmap.Profile;
                uri = await engine.LocalDB.SaveAssetAsync(bitmap);
            }
        }
        catch (Exception ex)
        {
            UniLog.Warning($"Failed to bake emission on {info.Name}: {ex.Message}. Retaining the emission fallback.");
        }
        await default(ToWorld);
        if (uri == null) return null;
        var texture = assets.AddSlot($"EmissionMap Baked: {info.Name}").AttachComponent<StaticTexture2D>();
        texture.URL.Value = uri;
        texture.PreferredProfile.Value = profile;
        UniLog.Log($"Baked emission on {info.Name}.");
        return texture;
    }

    private static Bitmap2D CompositeEmissionMap(UnityPackage package, LilToonInfo info, Bitmap2D bakedMain)
    {
        BakeTexture Read(string guid, string role) => ReadOptionalBakeTexture(package, guid, info.Name, role, null);
        var emission = info.EmissionMapUVMode == 0 ? Read(info.EmissionMapGuid, "emission map") : null;
        var mask = Read(info.EmissionBlendMaskGuid, "emission blend mask");
        float strength = Math.Clamp(info.EmissionMainStrength, 0f, 1f);
        // Baked main pixels already use identity ST and the material's main sampler.
        if (strength > 0 && bakedMain != null && emission == null && mask == null)
            return BakeEmissionMultiplier(bakedMain, srgb: true, strength);
        BakeTexture main = null;
        if (strength > 0)
        {
            main = bakedMain == null ? Read(info.MainTexGuid, "emission main texture")
                : new BakeTexture(bakedMain, srgb: true, ReadSampler(ReadTextureImporter(package.ByGuid(info.MainTexGuid))));
        }
        if (mask == null && main == null) return null;
        Vector2 mainScale = bakedMain != null ? Vector2.One : info.MainTexScale;
        Vector2 mainOffset = bakedMain != null ? Vector2.Zero : info.MainTexOffset;
        double requiredWidth = 1, requiredHeight = 1;
        Include(emission, info.EmissionMapScale, info.EmissionMapOffset, "emission map");
        Include(mask, info.EmissionBlendMaskScale, info.EmissionBlendMaskOffset, "blend mask");
        Include(main, mainScale, mainOffset, "main image");
        const int maxDimension = 8192;
        if (!double.IsFinite(requiredWidth) || !double.IsFinite(requiredHeight) ||
            requiredWidth > maxDimension || requiredHeight > maxDimension)
            throw new InvalidOperationException($"Transformed emission bake requires {requiredWidth}x{requiredHeight} " +
                $"texels, exceeding the {maxDimension} per-axis limit");
        int width = (int)Math.Ceiling(requiredWidth), height = (int)Math.Ceiling(requiredHeight);
        bool srgb = emission?.SourceIsSrgb ?? true;
        var output = new Bitmap2D(width, height, TextureFormat.RGBA32, mipmaps: false,
            srgb ? ColorProfile.sRGB : ColorProfile.Linear);
        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                var uv = new Vector2((x + 0.5f) / width, (y + 0.5f) / height);
                var source = emission?.Sample(uv * info.EmissionMapScale + info.EmissionMapOffset) ?? Vector4.One;
                var rgb = new Vector3(source.X, source.Y, source.Z);
                // Match the SDK's Multiply layers: layer alpha is the blend weight,
                // and only the base emission map contributes output alpha.
                if (mask != null)
                {
                    var value = mask.Sample(uv * info.EmissionBlendMaskScale + info.EmissionBlendMaskOffset);
                    rgb *= EmissionMultiplier(value, 1f);
                }
                if (main != null)
                {
                    var value = main.Sample(uv * mainScale + mainOffset);
                    rgb *= EmissionMultiplier(value, strength);
                }
                // Match the direct map's RGB-times-alpha operation in its own encoding.
                if (srgb) rgb = new Vector3(ToSrgb(rgb.X), ToSrgb(rgb.Y), ToSrgb(rgb.Z));
                var pixel = new color(rgb.X * source.W, rgb.Y * source.W, rgb.Z * source.W, source.W);
                output.SetPixel(x, height - 1 - y, in pixel);
            }
        });
        return output;

        void Include(BakeTexture texture, Vector2 scale, Vector2 offset, string input)
        {
            if (texture == null) return;
            if (!float.IsFinite(scale.X) || !float.IsFinite(scale.Y) ||
                !float.IsFinite(offset.X) || !float.IsFinite(offset.Y))
                throw new InvalidOperationException($"Emission bake {input} has a nonfinite texture transform");
            // The output repeats every mesh-UV unit, including outside [0,1]. Each
            // input must have that period too; more pixels cannot fix a different domain.
            if (!RepeatsPerTile(texture.Width, scale.X, texture.Sampler.WrapU) ||
                !RepeatsPerTile(texture.Height, scale.Y, texture.Sampler.WrapV))
                throw new InvalidOperationException($"Emission bake {input} is not periodic over one UV0 tile " +
                    $"(scale={scale}, wrapU={texture.Sampler.WrapU}, wrapV={texture.Sampler.WrapV})");
            requiredWidth = Math.Max(requiredWidth, Math.Abs((double)scale.X) * texture.Width);
            requiredHeight = Math.Max(requiredHeight, Math.Abs((double)scale.Y) * texture.Height);
        }

        static bool RepeatsPerTile(int size, float scale, int wrap) => size == 1 || scale == 0 || wrap switch
        {
            1 or 3 => false, // Clamp / MirrorOnce are not periodic for a varying axis.
            2 => scale % 2 == 0, // Mirror needs a full forward + reverse cycle.
            _ => scale == MathF.Truncate(scale), // Repeat, including the default sampler.
        };
    }

    private static Vector3 EmissionMultiplier(Vector4 value, float strength) =>
        Vector3.Lerp(Vector3.One, new Vector3(value.X, value.Y, value.Z), strength * value.W);

    // A lone mask or main image can keep its own ST on the material, even when
    // its tiling cannot be baked into one repeating UV0 tile.
    private static Bitmap2D BakeEmissionMultiplier(Bitmap2D input, bool srgb, float strength)
    {
        var output = new Bitmap2D(input.Size.x, input.Size.y, TextureFormat.RGBA32, mipmaps: false, ColorProfile.sRGB);
        Parallel.For(0, input.Size.y, y =>
        {
            for (int x = 0; x < input.Size.x; x++)
            {
                var p = input.GetPixel(x, y);
                var value = new Vector4(p.r, p.g, p.b, p.a);
                var rgb = EmissionMultiplier(srgb ? LinearColor(value) : value, strength);
                output.SetPixel(x, y, new color(ToSrgb(rgb.X), ToSrgb(rgb.Y), ToSrgb(rgb.Z), 1));
            }
        });
        return output;
    }
}
