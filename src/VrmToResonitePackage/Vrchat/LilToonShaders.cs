namespace VrmToResonitePackage.Vrchat;

internal sealed record LilToonRenderDefaults(int Queue, int SrcBlend = 1, int DstBlend = 0,
    bool AlphaToMask = false, int Cull = 0, bool ZWrite = true, string ReplaceBlendMode = null);

// Shader names, .meta GUIDs and declared render defaults of lilToon 2.4.1 (e698a2f).
// Copyright (c) 2020-present lilxyzw, MIT. See THIRD-PARTY-NOTICES.md.
// Material packages often reference the installed shaders without including their source.
internal static class LilToonShaders
{
    // With One/Zero blending the fragment pass still controls which pixels survive.
    private static readonly LilToonRenderDefaults Opaque = new(2000, ReplaceBlendMode: "opaque");
    private static readonly LilToonRenderDefaults Cutout = new(2450, AlphaToMask: true, ReplaceBlendMode: "cutout");
    private static readonly LilToonRenderDefaults Transparent = new(2460, DstBlend: 10, ReplaceBlendMode: "cutout");
    private static readonly LilToonRenderDefaults LiteOpaque = Opaque with { Cull = 2 };
    private static readonly LilToonRenderDefaults LiteCutout = Cutout with { Cull = 2 };
    private static readonly LilToonRenderDefaults LiteTransparent = Transparent with { Cull = 2 };
    private static readonly LilToonRenderDefaults Fur = Transparent with { Queue = 3000 };
    private static readonly LilToonRenderDefaults Refraction = new(2900, ReplaceBlendMode: "transparent");
    private static readonly LilToonRenderDefaults Gem = new(2900, DstBlend: 1, ZWrite: false);
    private static readonly LilToonRenderDefaults FakeShadow = new(2505, SrcBlend: 2, Cull: 2);

    private static readonly Dictionary<string, (string Name, LilToonRenderDefaults Defaults)> ByGuid =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["3b4aa19949601f046a20ca8bdaee929f"] = ("Hidden/lilToonCutoutOutline", Cutout),
            ["3b3957e6c393b114bab6f835b4ed8f5d"] = ("_lil/[Optional] lilToonOutlineOnlyCutout", Cutout),
            ["85d6126cae43b6847aff4b13f4adb8ec"] = ("Hidden/lilToonCutout", Cutout),
            ["00795bf598b44dc4e9bd363348e77085"] = ("_lil/[Optional] lilToonFakeShadow", FakeShadow),
            ["544c75f56e9af8048b29a6ace5f52091"] = ("Hidden/lilToonFurCutout", Cutout),
            ["54bc8b41278802d4a81b27fe402994e2"] = ("Hidden/lilToonFurTwoPass", Fur),
            ["55706696b2bdb5d4d8541b89e17085c8"] = ("Hidden/lilToonFur", Fur),
            ["7ec9f85eb7ee04943adfe19c2ba5901f"] = ("_lil/[Optional] lilToonFurOnlyCutout", Cutout),
            ["f8d9dfac6dbfaaf4c9c3aaf4bd8c955f"] = ("_lil/[Optional] lilToonFurOnlyTwoPass", Fur),
            ["33aad051c4a3a844a8f9330addb86a97"] = ("_lil/[Optional] lilToonFurOnlyTransparent", Fur),
            ["a8d94439709469942bc7dcc9156ba110"] = ("Hidden/lilToonGem", Gem),
            ["efa77a80ca0344749b4f19fdd5891cbe"] = ("Hidden/lilToonOutline", Opaque),
            ["7171688840c632447b22ec14e2bdef7e"] = ("Hidden/lilToonOnePassTransparentOutline", Transparent),
            ["b269573b9937b8340b3e9e191a3ba5a8"] = ("Hidden/lilToonOnePassTransparent", Transparent),
            ["fba17785d6b2c594ab6c0303c834da65"] = ("_lil/[Optional] lilToonOutlineOnly", Opaque),
            ["33e950d038b8dfd4f824f3985c2abfb7"] = ("_lil/[Optional] lilToonOverlayOnePass", Transparent),
            ["94274b8ef5d3af842b9427384cba3a8f"] = ("_lil/[Optional] lilToonOverlay", Transparent),
            ["3fb94a39b2685ee4d9817dcaf6542d99"] = ("Hidden/lilToonRefractionBlur", Refraction),
            ["dce3f3e248acc7b4daeda00daf616b4d"] = ("Hidden/lilToonRefraction", Refraction),
            ["5ba517885727277409feada18effa4a6"] = ("Hidden/lilToonTessellationCutoutOutline", Cutout),
            ["bbfffd5515b843c41a85067191cbf687"] = ("Hidden/lilToonTessellationCutout", Cutout),
            ["c6d605ee23b18fc46903f38c67db701f"] = ("Hidden/lilToonTessellationOutline", Opaque),
            ["67ed0252d63362a4ab23707a720508b7"] = ("Hidden/lilToonTessellationOnePassTransparentOutline", Transparent),
            ["90f83c35b0769a748abba5d0880f36d5"] = ("Hidden/lilToonTessellationOnePassTransparent", Transparent),
            ["9b0c2630b12933248922527d4507cfa9"] = ("Hidden/lilToonTessellationTransparentOutline", Transparent),
            ["afa1a194f5a2fd243bda3a17bca1b36e"] = ("Hidden/lilToonTessellationTransparent", Transparent),
            ["7e61dbad981ad4f43a03722155db1c6a"] = ("Hidden/lilToonTessellationTwoPassTransparentOutline", Transparent),
            ["7e398ea50f9b70045b1774e05b46a39f"] = ("Hidden/lilToonTessellationTwoPassTransparent", Transparent),
            ["3eef4aee6ba0de047b0d40409ea2891c"] = ("Hidden/lilToonTessellation", Opaque),
            ["3c79b10c7e0b2784aaa4c2f8dd17d55e"] = ("Hidden/lilToonTransparentOutline", Transparent),
            ["0c762f24b85918a49812fc5690619178"] = ("_lil/[Optional] lilToonOutlineOnlyTransparent", Transparent),
            ["165365ab7100a044ca85fc8c33548a62"] = ("Hidden/lilToonTransparent", Transparent),
            ["9cf054060007d784394b8b0bb703e441"] = ("Hidden/lilToonTwoPassTransparentOutline", Transparent),
            ["6a77405f7dfdc1447af58854c7f43f39"] = ("Hidden/lilToonTwoPassTransparent", Transparent),
            ["df12117ecd77c31469c224178886498e"] = ("lilToon", Opaque),
            ["8cf5267d397b04846856f6d3d9561da0"] = ("Hidden/lilToonLiteCutoutOutline", LiteCutout),
            ["b957dce3d03ff5445ac989f8de643c7f"] = ("Hidden/lilToonLiteCutout", LiteCutout),
            ["583a88005abb81a4ebbce757b4851a0d"] = ("Hidden/lilToonLiteOutline", LiteOpaque),
            ["701268c07d37f5441b25b2cb99fae4b3"] = ("Hidden/lilToonLiteOnePassTransparentOutline", LiteTransparent),
            ["34c2907eba944ed45a43970e0c11bcfd"] = ("Hidden/lilToonLiteOnePassTransparent", LiteTransparent),
            ["dc9ded9f9d6f16c4e92cbb8f4269ae31"] = ("_lil/[Optional] lilToonLiteOverlayOnePass", LiteTransparent),
            ["d28e4b78ba8368e49a44f86c0291df58"] = ("_lil/[Optional] lilToonLiteOverlay", LiteTransparent),
            ["1c12a37046f07ac4486881deaf0187ea"] = ("Hidden/lilToonLiteTransparentOutline", LiteTransparent),
            ["0e3ece1bd59542743bccadb21f68318e"] = ("Hidden/lilToonLiteTransparent", LiteTransparent),
            ["62df797f407281640a224388953448cc"] = ("Hidden/lilToonLiteTwoPassTransparentOutline", LiteTransparent),
            ["82226adb1a0b8c4418f574cfdcf523da"] = ("Hidden/lilToonLiteTwoPassTransparent", LiteTransparent),
            ["381af8ba8e1740a41b9768ccfb0416c2"] = ("Hidden/lilToonLite", LiteOpaque),
            ["1e50f1bc4d1b0e34cbf16b82589f6407"] = ("Hidden/lilToonMultiFur", Fur),
            ["69f861c14129e724096c0955f8079012"] = ("Hidden/lilToonMultiGem", Gem),
            ["51b2dee0ab07bd84d8147601ff89e511"] = ("Hidden/lilToonMultiOutline", Opaque),
            ["d7af54cdd86902d41b8c240e06b93009"] = ("Hidden/lilToonMultiRefraction", Refraction),
            ["9294844b15dca184d914a632279b24e1"] = ("_lil/lilToonMulti", Opaque),
        };

    private static readonly Dictionary<string, LilToonRenderDefaults> ByName =
        ByGuid.Values.ToDictionary(shader => shader.Name, shader => shader.Defaults, StringComparer.Ordinal);

    internal static string NameForGuid(string guid) =>
        guid != null && ByGuid.TryGetValue(guid, out var shader) ? shader.Name : null;

    internal static LilToonRenderDefaults DefaultsForName(string name) =>
        name == null ? null : ByName.GetValueOrDefault(name);
}
