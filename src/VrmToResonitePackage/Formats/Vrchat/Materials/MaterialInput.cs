using FrooxEngine;
using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

internal sealed record MaterialSource(string Guid, string Path, LilToonInfo Info);

internal readonly record struct MaterialSlot(int Index, int? SourceIndex)
{
    public static MaterialSlot Clear(int index) => new(index, null);
}

internal sealed record MaterialBinding(MeshRenderer Renderer, int? SlotCount, IReadOnlyList<MaterialSlot> Slots);

internal sealed class MaterialInput : IDisposable
{
    internal IReadOnlyList<MaterialSource> Sources { get; }
    internal IReadOnlyList<MaterialBinding> Bindings { get; }
    internal UnityPackage Textures { get; }
    internal StringComparer TextureComparer { get; }
    internal IReadOnlyDictionary<Slot, float> ImportScales { get; }
    private readonly bool ownsTextures;

    private MaterialInput(IReadOnlyList<MaterialSource> sources, IReadOnlyList<MaterialBinding> bindings,
        UnityPackage textures, StringComparer comparer, IReadOnlyDictionary<Slot, float> importScales, bool ownsTextures)
    {
        Sources = sources;
        Bindings = bindings;
        Textures = textures;
        TextureComparer = comparer;
        ImportScales = importScales;
        this.ownsTextures = ownsTextures;
    }

    internal static MaterialInput FromImport(IReadOnlyList<MaterialSource> sources, IReadOnlyList<MaterialBinding> bindings,
        UnityPackage package, IReadOnlyDictionary<Slot, float> importScales) =>
        new(sources, bindings, package, StringComparer.OrdinalIgnoreCase, importScales, ownsTextures: false);

    internal static MaterialInput FromEditor(IReadOnlyList<MaterialSource> sources, IReadOnlyList<MaterialBinding> bindings,
        Dictionary<string, UnityAsset> textures) =>
        new(sources, bindings, UnityPackage.FromAssets(textures), StringComparer.Ordinal, null, ownsTextures: true);

    public void Dispose()
    {
        if (ownsTextures) Textures.Dispose();
    }
}
