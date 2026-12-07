using System.Numerics;
using Elements.Assets;
using Elements.Core;
using FrooxEngine;
using VrmToResonitePackage.Unity;
using ColorProfile = Renderite.Shared.ColorProfile;
using TextureFormat = Renderite.Shared.TextureFormat;
using TextureWrapMode = Renderite.Shared.TextureWrapMode;

namespace VrmToResonitePackage.Vrchat;

internal static partial class VrchatMaterialBuilder
{
    private static async Task<(StaticTexture2D Texture, Vector2 Scale, Vector2 Offset)> BakeEmissionMap(Slot assets, UnityPackage package,
        LilToonInfo info, BakedImage bakedMain, Dictionary<string, StaticTexture2D> textureCache)
    {
        bool Exists(string guid) => package.ByGuid(guid) is { IsRenderTexture: false, HasContent: true };
        bool hasMask = Exists(info.EmissionBlendMaskGuid);
        bool usesMain = info.EmissionMainStrength > 0 && (bakedMain != null || Exists(info.MainTexGuid));
        // A map alone already supports its own ST and UV selection; keep the cached source texture.
        if (!hasMask && !usesMain) return default;
        // A usable non-UV0 map wins. Import it once into the same cache used by the direct assignment.
        if (info.EmissionMapUVMode != 0 && Exists(info.EmissionMapGuid) &&
            await GetProcessedColorTexture(assets, package, info.EmissionMapGuid, textureCache, "EmissionMap") != null)
        {
            UniLog.Warning($"Emission bake on {info.Name} skipped: UV mode {info.EmissionMapUVMode} " +
                "cannot be combined with UV0 mask/main textures. Retaining the emission map and transform.");
            return default;
        }

        var engine = assets.Engine;
        Uri uri = null;
        BakedImage image = null;
        try
        {
            await default(ToBackground);
            image = CompositeEmissionMap(package, info, bakedMain);
            if (image != null) uri = await engine.LocalDB.SaveAssetAsync(image.Pixels);
        }
        catch (Exception ex)
        {
            UniLog.Warning($"Failed to bake emission on {info.Name}: {ex.Message}. Retaining the emission fallback.");
        }
        await default(ToWorld);
        if (uri == null) return default;
        var texture = assets.AddSlot($"EmissionMap Baked: {info.Name}").AttachComponent<StaticTexture2D>();
        texture.URL.Value = uri;
        texture.PreferredProfile.Value = image.Pixels.Profile;
        UniLog.Log($"Baked emission on {info.Name}.");
        return (texture, image.Scale, image.Offset);
    }

    internal static BakedImage CompositeEmissionMap(UnityPackage package, LilToonInfo info, BakedImage bakedMain)
    {
        var mainSampler = ReadSampler(ReadTextureImporter(package.ByGuid(info.MainTexGuid)));
        var emission = info.EmissionMapUVMode == 0
            ? ReadOptionalBakeTexture(package, info.EmissionMapGuid, info.Name, "emission map", null) : null;
        // lilToon samples the blend mask with sampler_MainTex, including its filter and per-axis wrap.
        var mask = ReadOptionalBakeTexture(package, info.EmissionBlendMaskGuid, info.Name, "emission blend mask", mainSampler);
        float strength = Math.Clamp(info.EmissionMainStrength, 0f, 1f);
        // Preserve the grid of a lone baked main, including a shifted origin.
        if (strength > 0 && bakedMain != null && emission == null && mask == null)
            return bakedMain with { Pixels = BakeEmissionMultiplier(bakedMain.Pixels, srgb: true, strength) };
        BakeTexture main = null;
        if (strength > 0)
        {
            main = bakedMain == null
                ? ReadOptionalBakeTexture(package, info.MainTexGuid, info.Name, "emission main texture", mainSampler)
                : new BakeTexture(bakedMain.Pixels, srgb: true, mainSampler);
        }
        if (mask == null && main == null) return null;
        Vector2 mainScale = bakedMain?.Scale ?? info.MainTexScale;
        Vector2 mainOffset = bakedMain?.Offset ?? info.MainTexOffset;
        (BakeTexture Image, Vector2 Scale, Vector2 Offset)[] inputs = [
            (emission, info.EmissionMapScale, info.EmissionMapOffset),
            (mask, info.EmissionBlendMaskScale, info.EmissionBlendMaskOffset), (main, mainScale, mainOffset)];
        var u = OutputAxis(0, (TextureWrapMode)mainSampler.WrapU);
        var v = OutputAxis(1, (TextureWrapMode)mainSampler.WrapV);
        var outputScale = new Vector2(u.Scale, v.Scale);
        var outputOffset = new Vector2(u.Offset, v.Offset);
        var layout = new TextureBakeLayout();
        for (int i = 0; i < inputs.Length; i++)
        {
            var (image, scale, offset) = inputs[i];
            scale /= outputScale;
            offset -= outputOffset * scale;
            inputs[i] = (image, scale, offset);
            layout.Include(image, scale, offset);
        }
        var emissionUv = inputs[0];
        var maskUv = inputs[1];
        var mainUv = inputs[2];
        var grid = layout.Resolve("emission bake", mainSampler);
        bool srgb = emission?.SourceIsSrgb ?? true;
        var output = new Bitmap2D(grid.Width, grid.Height, TextureFormat.RGBA32, mipmaps: false,
            srgb ? ColorProfile.sRGB : ColorProfile.Linear);
        Parallel.For(0, grid.Height, y =>
        {
            for (int x = 0; x < grid.Width; x++)
            {
                var uv = grid.SourceUV(x, y);
                var source = emission?.Sample(uv * emissionUv.Scale + emissionUv.Offset) ?? Vector4.One;
                var rgb = new Vector3(source.X, source.Y, source.Z);
                // Match the SDK's Multiply layers: layer alpha is the blend weight,
                // and only the base emission map contributes output alpha.
                if (mask != null)
                {
                    var value = mask.Sample(uv * maskUv.Scale + maskUv.Offset);
                    rgb *= EmissionMultiplier(value, 1f);
                }
                if (main != null)
                {
                    var value = main.Sample(uv * mainUv.Scale + mainUv.Offset);
                    rgb *= EmissionMultiplier(value, strength);
                }
                // Match the direct map's RGB-times-alpha operation in its own encoding.
                if (srgb) rgb = new Vector3(ToSrgb(rgb.X), ToSrgb(rgb.Y), ToSrgb(rgb.Z));
                var pixel = new color(rgb.X * source.W, rgb.Y * source.W, rgb.Z * source.W, source.W);
                output.SetPixel(x, grid.Height - 1 - y, in pixel);
            }
        });
        return new(output, outputOffset + grid.Offset) { Scale = outputScale };

        (float Scale, float Offset) OutputAxis(int axis, TextureWrapMode outputWrap)
        {
            var varying = new List<(TextureWrapMode Wrap, float Scale, float Offset, int Pixels)>(inputs.Length);
            foreach (var (image, tiling, shift) in inputs)
            {
                if (image == null) continue;
                float scale = tiling[axis], offset = shift[axis];
                if (!float.IsFinite(scale) || !float.IsFinite(offset))
                    throw new InvalidOperationException("Emission bake has a nonfinite texture transform");
                int pixels = axis == 0 ? image.VaryingWidth : image.VaryingHeight;
                if (scale == 0 || pixels == 0) continue;
                var wrap = (TextureWrapMode)(axis == 0 ? image.Sampler.WrapU : image.Sampler.WrapV);
                varying.Add((wrap, scale, offset, pixels));
            }
            if (varying.Count == 0) return (1f, 0f);

            if (outputWrap == TextureWrapMode.Clamp && varying.All(v => v.Wrap is TextureWrapMode.Clamp or TextureWrapMode.MirrorOnce))
            {
                // Clamp holds the edge colors outside the union of the inputs' varying intervals.
                double start = double.PositiveInfinity, end = double.NegativeInfinity;
                foreach (var (wrap, scale, offset, _) in varying)
                {
                    double a = ((wrap == TextureWrapMode.MirrorOnce ? -1d : 0d) - offset) / scale;
                    double b = (1d - offset) / scale;
                    start = Math.Min(start, Math.Min(a, b));
                    end = Math.Max(end, Math.Max(a, b));
                }
                float resultScale = (float)(1d / (end - start)), resultOffset = (float)(-start / (end - start));
                if (!float.IsFinite(resultScale) || resultScale <= 0 || !float.IsFinite(resultOffset))
                    throw new InvalidOperationException("Emission clamp interval exceeds UV precision");
                return (resultScale, resultOffset);
            }

            var first = varying[0];
            bool sharedTransform = varying.All(v => v.Wrap == outputWrap && v.Scale == first.Scale && v.Offset == first.Offset);
            if (outputWrap == TextureWrapMode.Repeat && varying.All(v => v.Wrap is TextureWrapMode.Repeat or TextureWrapMode.Mirror))
            {
                double frequency = 0, density = 0;
                foreach (var (wrap, scale, _, pixels) in varying)
                {
                    // One Mirror cycle spans two input tiles.
                    frequency = TextureBakeAxis.CommonFrequency(frequency, wrap == TextureWrapMode.Mirror ? scale * 0.5d : scale);
                    density = Math.Max(density, pixels * Math.Abs((double)scale));
                }
                if (frequency == Math.Truncate(frequency) && density <= TextureBakeAxis.Limit) return (1f, 0f);
                if (sharedTransform) return (first.Scale, first.Offset);
                if ((float)frequency > 0 && density / frequency <= Math.Min(TextureBakeAxis.Limit, Math.Max(64, density * 4)))
                    return ((float)frequency, 0f);
                throw new InvalidOperationException($"Emission repeat period exceeds the bake budget or UV precision on axis {axis}");
            }

            if (sharedTransform) return (first.Scale, first.Offset);
            if (outputWrap == TextureWrapMode.Mirror && varying.All(v => v.Wrap == outputWrap &&
                v.Scale == MathF.Truncate(v.Scale) && v.Offset == MathF.Truncate(v.Offset))) return (1f, 0f);
            if (outputWrap == TextureWrapMode.MirrorOnce && varying.All(v => v.Wrap == outputWrap &&
                v.Offset == 0 && Math.Abs(v.Scale) >= 1)) return (1f, 0f);
            throw new InvalidOperationException($"Emission bake cannot preserve wrap on axis {axis} with output {outputWrap}");
        }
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
