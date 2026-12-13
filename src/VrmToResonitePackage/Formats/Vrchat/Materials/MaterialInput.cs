using FrooxEngine;
using VrmToResonitePackage.Unity;

namespace VrmToResonitePackage.Vrchat;

// Identity is the index in Sources. Several Editor materials can share a GUID, path or name.
internal sealed record MaterialSource(string Guid, string Path, LilToonInfo Info);

// Bindings run in order. Missing slots keep their existing provider. A null source clears a slot.
internal readonly record struct MaterialSlot(int Index, int? Source);
internal sealed record MaterialBinding(MeshRenderer Renderer, int? SlotCount, IReadOnlyList<MaterialSlot> Slots);

internal sealed class MaterialInput : IDisposable
{
    internal IReadOnlyList<MaterialSource> Sources { get; }
    internal IReadOnlyList<MaterialBinding> Bindings { get; }
    internal UnityPackage Textures { get; }
    internal StringComparer TextureComparer { get; }
    internal IReadOnlyDictionary<Slot, float> ImportScales { get; }
    private readonly bool ownsTextures;

    // The converter owns the package and its extracted files through export.
    internal MaterialInput(IReadOnlyList<MaterialSource> sources, IReadOnlyList<MaterialBinding> bindings,
        UnityPackage package, IReadOnlyDictionary<Slot, float> importScales)
    {
        Sources = sources;
        Bindings = bindings;
        Textures = package;
        TextureComparer = StringComparer.OrdinalIgnoreCase;
        ImportScales = importScales;
    }

    // Editor image files have case-sensitive IDs and need a temporary asset lookup.
    internal MaterialInput(IReadOnlyList<MaterialSource> sources, IReadOnlyList<MaterialBinding> bindings,
        Dictionary<string, UnityAsset> textures) : this(sources, bindings, UnityPackage.FromAssets(textures), null)
    {
        TextureComparer = StringComparer.Ordinal;
        ownsTextures = true;
    }

    public void Dispose()
    {
        if (ownsTextures) Textures.Dispose();
    }
}
