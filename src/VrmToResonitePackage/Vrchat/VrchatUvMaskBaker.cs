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
                var layout = new TextureBakeLayout();
                layout.Include(source, scale, offset);
                var grid = layout.Resolve(label, targetSampler, canMove: false, reduceOversized: true);
                var output = new Bitmap2D(grid.Width, grid.Height, TextureFormat.RGBA32, false, ColorProfile.Linear);
                Parallel.For(0, grid.Height, y =>
                {
                    for (int x = 0; x < grid.Width; x++)
                    {
                        var uv = grid.SourceUV(x, y);
                        var sample = source.Sample(uv * scale + offset);
                        float r = useAlpha ? sample.W : sample.X;
                        output.SetPixel(x, grid.Height - 1 - y, new color(r, r, r, 1));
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
