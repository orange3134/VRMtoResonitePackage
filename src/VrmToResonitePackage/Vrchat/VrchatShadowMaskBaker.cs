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
    private static Task<StaticTexture2D> GetLilToonLinearRepeatMask(Slot assets, UnityPackage package,
        string guid, Dictionary<string, StaticTexture2D> cache, string label)
    {
        var importer = ReadTextureImporter(package.ByGuid(guid));
        return GetTexture(assets, package, guid, cache, label, sampler: new BakeSampler(0, 0),
            preferredProfile: IsSrgbTexture(importer) ? ColorProfile.sRGB : ColorProfile.Linear);
    }

    private static async Task<StaticTexture2D> GetLilToonShadowMask(Slot assets, UnityPackage package,
        LilToonInfo info, BakeSampler mainSampler, Dictionary<string, StaticTexture2D> cache)
    {
        string guid = info.ShadowStrengthMaskGuid;
        if (guid == null) return null;
        Vector2 scale = info.MainTexScale, offset = info.MainTexOffset;
        string key = $"shadow-strength|{guid}|{scale}|{offset}|{mainSampler}";
        if (cache.TryGetValue(key, out var cached)) return cached;
        var engine = assets.Engine;
        Uri uri = null;
        try
        {
            if (scale == Vector2.One && offset == Vector2.Zero && !mainSampler.Point &&
                mainSampler.WrapU <= 0 && mainSampler.WrapV <= 0)
            {
                return await GetLilToonLinearRepeatMask(assets, package, guid, cache, "ShadowStrengthMask");
            }
            await default(ToBackground);
            // lilToon uses linear-repeat on uvMain; Xiexe samples raw UV0 with the main sampler.
            var source = ReadBakeTexture(package, guid, sampler: new BakeSampler(0, 0), bottomUp: true);
            if (source != null)
            {
                int Dimension(int pixels, float tiling, float shift, int wrap)
                {
                    if (!float.IsFinite(tiling) || !float.IsFinite(shift))
                        throw new InvalidDataException("Non-finite shadow strength mask UV transform.");
                    if (pixels == 1 || tiling == 0) return 1;
                    double density = Math.Abs((double)tiling) * pixels;
                    int n = (int)Math.Clamp(Math.Ceiling(density), 1, 8192);
                    // A denser grid also approximates linear sampling when the main sampler is Point
                    // or the source texel centers land between output texel centers.
                    double phase = (double)shift * pixels;
                    if (!mainSampler.Point && wrap <= 0 && tiling == MathF.Truncate(tiling) &&
                        density == n && Math.Abs(phase - Math.Round(phase)) < 1e-6)
                        return n;
                    // An odd multiple retains aligned centers. A single sample per input texel
                    // averages alternating texels to gray when their phase is shifted by half a texel.
                    int factor = Math.Clamp(1024 / n, 3, 17);
                    return Math.Min(8192, n * (factor % 2 == 0 ? factor - 1 : factor));
                }
                int width = Dimension(source.Width, scale.X, offset.X, mainSampler.WrapU);
                int height = Dimension(source.Height, scale.Y, offset.Y, mainSampler.WrapV);
                var output = new Bitmap2D(width, height, TextureFormat.RGBA32, false, ColorProfile.Linear);
                Parallel.For(0, height, y =>
                {
                    for (int x = 0; x < width; x++)
                    {
                        Vector2 uv = new((x + 0.5f) / width, (y + 0.5f) / height);
                        float r = source.Sample(uv * scale + offset).X;
                        output.SetPixel(x, height - 1 - y, new color(r, r, r, 1));
                    }
                });
                uri = await engine.LocalDB.SaveAssetAsync(output);
            }
        }
        catch (Exception ex)
        {
            UniLog.Warning($"Could not import shadow strength mask {guid} on {info.Name}: {ex.Message}");
        }
        await default(ToWorld);
        if (uri == null) return null;
        var texture = assets.AddSlot($"ShadowStrengthMask: {info.Name}").AttachComponent<StaticTexture2D>();
        texture.URL.Value = uri;
        texture.PreferredProfile.Value = ColorProfile.Linear;
        cache[key] = texture;
        return texture;
    }
}
