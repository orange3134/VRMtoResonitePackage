using System.Numerics;
using ResoPon.Contracts;
using VrmToResonitePackage;

internal static class EditorMaterialChecks
{
    public static void Run()
    {
        var source = new AvatarMaterial
        {
            Name = "Fabric",
            ShaderGuid = "df12117ecd77c31469c224178886498e",
            ShaderFileId = 4800000,
            RenderQueue = 2450,
            Keywords = ["USE_NORMAL_MAPS"],
            Numbers = [new() { Name = "_BumpScale", Value = 0.75f }],
            Vectors = [new() { Name = "_Color", X = 0.25f, Y = 0.5f, Z = 1, W = 0.75f }],
            Textures = [new()
            {
                Name = "_MainTex", Image = new AvatarTexture { File = "texture-1.png" },
                ScaleX = -2, ScaleY = 3, OffsetX = 0.25f, OffsetY = -0.5f
            }]
        };
        source.Numbers.Insert(0, new() { Name = "_BumpScale", Value = 1 });
        source.Vectors.Insert(0, new() { Name = "_Color", W = 1 });
        source.Textures.Insert(0, new() { Name = "_MainTex" });
        var lil = EditorMaterials.Parse(source);
        if (!lil.IsLilToon || lil.Name != source.Name || lil.RenderQueue != 2450 ||
            lil.Color != new Vector4(0.25f, 0.5f, 1, 0.75f) || lil.NormalScale != 0.75f ||
            lil.MainTexGuid != "texture-1.png" || lil.MainTexScale != new Vector2(-2, 3) ||
            lil.MainTexOffset != new Vector2(0.25f, -0.5f))
            throw new Exception("Editor material lost a lilToon property or texture transform.");

        source.ShaderGuid = "";
        source.ShaderName = "VRChat/Mobile/Toon Standard (Outline)";
        var toon = EditorMaterials.Parse(source);
        if (!toon.IsToonStandard || !toon.UseOutline || !toon.UseNormalMap || toon.Color != lil.Color)
            throw new Exception("Editor Toon Standard lost the outline variant, keywords or color.");

        source.ShaderName = "VRChat/Mobile/Toon Lit";
        var mobile = EditorMaterials.Parse(source);
        if (!mobile.IsMobileToonLit || mobile.Color != Vector4.One || mobile.MainTexGuid != lil.MainTexGuid)
            throw new Exception("Editor Toon Lit must retain the texture and ignore stale tint.");

        source.ShaderName = "Standard";
        source.ShaderGuid = "0000000000000000f000000000000000";
        source.ShaderFileId = 46;
        var standard = EditorMaterials.Parse(source);
        if (!standard.IsBuiltInStandard || standard.Color != lil.Color || standard.MainTexOffset != lil.MainTexOffset)
            throw new Exception("Editor Standard lost the built-in shader reference, tint or offset.");
        CheckShaderPass();
        Console.WriteLine("PASS: Editor material properties for lilToon, Toon Standard, Toon Lit, Standard and ShaderLab");
    }

    private static void CheckShaderPass()
    {
        var directory = Directory.CreateTempSubdirectory("ResoPonShader-");
        try
        {
            var material = new AvatarMaterial
            {
                Name = "Glitter", ShaderName = "ResoPonTest/Glitter", ShaderFile = "shader-0.shader",
                ShaderFileId = 4800000, RenderQueue = 3000, Keywords = []
            };
            File.WriteAllText(Path.Combine(directory.FullName, material.ShaderFile), """
                Shader "ResoPonTest/Glitter" {
                    SubShader {
                        Tags { "Queue"="Transparent" }
                        Pass { Blend One One ZWrite Off Cull Off }
                    }
                }
                """);
            var input = EditorMaterials.ReadMaterials(directory.FullName, [material]);
            if (input.Single().Info is not { AlphaMode: "additive", Cull: 0, ZWrite: false } ||
                EditorMaterials.TransparentChoices(directory.FullName, [material]).Count != 0)
                throw new Exception("The assigned shader must drive both conversion and Cutout choices.");
            material.ShaderFile = "../shader-0.shader";
            try { EditorMaterials.TransparentChoices(directory.FullName, [material]); }
            catch (InvalidDataException) { return; }
            throw new Exception("Accepted a shader path outside the export folder.");
        }
        finally { directory.Delete(true); }
    }
}
