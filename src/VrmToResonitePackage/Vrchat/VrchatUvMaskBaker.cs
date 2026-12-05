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
    private static readonly BakeSampler LinearRepeatSampler = new(0, 0, Renderite.Shared.TextureFilterMode.Bilinear);

    private static Task<StaticTexture2D> GetLilToonLinearRepeatMask(Slot assets, UnityPackage package,
        string guid, Dictionary<string, StaticTexture2D> cache, string label)
    {
        var importer = ReadTextureImporter(package.ByGuid(guid));
        return GetTexture(assets, package, guid, cache, label, sampler: LinearRepeatSampler,
            preferredProfile: IsSrgbTexture(importer) ? ColorProfile.sRGB : ColorProfile.Linear);
    }

    private static async Task<StaticTexture2D> GetLilToonUv0Mask(Slot assets, UnityPackage package,
        LilToonInfo info, string guid, string label, BakeSampler targetSampler, Dictionary<string, StaticTexture2D> cache,
        bool useAlpha = false)
    {
        if (guid == null) return null;
        Vector2 scale = info.MainTexScale, offset = info.MainTexOffset;
        string key = $"uv0-mask|{guid}|{scale}|{offset}|{targetSampler}|{useAlpha}";
        if (cache.TryGetValue(key, out var cached)) return cached;
        var engine = assets.Engine;
        Uri uri = null;
        try
        {
            if (!useAlpha && scale == Vector2.One && offset == Vector2.Zero && !targetSampler.Point &&
                targetSampler.WrapU <= 0 && targetSampler.WrapV <= 0)
            {
                return await GetLilToonLinearRepeatMask(assets, package, guid, cache, label);
            }
            await default(ToBackground);
            // lilToon samples uvMain; these Xiexe slots sample untransformed UV0.
            var source = ReadBakeTexture(package, guid, sampler: LinearRepeatSampler);
            if (source != null)
            {
                int Dimension(int pixels, float tiling, float shift, int wrap)
                {
                    if (!float.IsFinite(tiling) || !float.IsFinite(shift))
                        throw new InvalidDataException($"Non-finite {label} UV transform.");
                    if (pixels == 1 || tiling == 0) return 1;
                    double density = Math.Abs((double)tiling) * pixels;
                    int n = (int)Math.Clamp(Math.Ceiling(density), 1, 8192);
                    // A denser grid also approximates linear sampling when the target sampler is Point
                    // or the source texel centers land between output texel centers.
                    double phase = (double)shift * pixels;
                    if (!targetSampler.Point && wrap <= 0 && tiling == MathF.Truncate(tiling) &&
                        density == n && Math.Abs(phase - Math.Round(phase)) < 1e-6)
                        return n;
                    // An odd multiple retains aligned centers. A single sample per input texel
                    // averages alternating texels to gray when their phase is shifted by half a texel.
                    int factor = Math.Clamp(1024 / n, 3, 17);
                    return Math.Min(8192, n * (factor % 2 == 0 ? factor - 1 : factor));
                }
                int width = Dimension(source.Width, scale.X, offset.X, targetSampler.WrapU);
                int height = Dimension(source.Height, scale.Y, offset.Y, targetSampler.WrapV);
                var output = new Bitmap2D(width, height, TextureFormat.RGBA32, false, ColorProfile.Linear);
                Parallel.For(0, height, y =>
                {
                    for (int x = 0; x < width; x++)
                    {
                        Vector2 uv = new((x + 0.5f) / width, (y + 0.5f) / height);
                        var sample = source.Sample(uv * scale + offset);
                        float r = useAlpha ? sample.W : sample.X;
                        output.SetPixel(x, height - 1 - y, new color(r, r, r, 1));
                    }
                });
                uri = await engine.LocalDB.SaveAssetAsync(output);
            }
        }
        catch (Exception ex)
        {
            UniLog.Warning($"Could not import {label} {guid} on {info.Name}: {ex.Message}");
        }
        await default(ToWorld);
        if (uri == null) return null;
        var texture = assets.AddSlot($"{label}: {info.Name}").AttachComponent<StaticTexture2D>();
        texture.URL.Value = uri;
        texture.PreferredProfile.Value = ColorProfile.Linear;
        targetSampler.Apply(texture);
        cache[key] = texture;
        return texture;
    }
}
