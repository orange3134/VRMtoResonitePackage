using Elements.Assets;
using Elements.Core;
using FrooxEngine;
using Renderite.Shared;
using VrmToResonitePackage.Unity;
using VrmToResonitePackage.Vrchat;

internal static class OutlineExclusionSceneChecks
{
    public static async Task Run(Slot parent, string temp)
    {
        string folder = Path.Combine(temp, "OutlineFixture");
        Directory.CreateDirectory(Path.Combine(folder, "Assets"));
        Directory.CreateDirectory(Path.Combine(folder, "ProjectSettings"));
        string prefab = Path.Combine(folder, "Assets/Test.prefab");
        File.WriteAllText(prefab, "%YAML 1.1\n");
        File.WriteAllText(prefab + ".meta", "guid: 11223344556677889900112233445566");
        const string maskGuid = "22334455667788990011223344556677";
        var bitmap = new Bitmap2D(2, 2, TextureFormat.RGBA32, false, ColorProfile.Linear);
        bitmap.SetPixel(0, 0, new color(0, 0, 0, 1)); bitmap.SetPixel(1, 0, new color(1, 1, 1, 1));
        bitmap.SetPixel(0, 1, new color(1, 1, 1, 1)); bitmap.SetPixel(1, 1, new color(1, 1, 1, 1));
        string path = Path.Combine(folder, "Assets/Mask.png");
        if (!bitmap.Save(path)) throw new Exception("Cannot save outline fixture");
        File.WriteAllText(path + ".meta", $"guid: {maskGuid}\nTextureImporter:\n  textureSettings:\n    filterMode: 0\n    wrapU: 1\n");
        const string outlineGuid = "aca3df74bead48179680337ebcc00048";
        string outlinePath = Path.Combine(folder, "Assets/Outline.mat");
        File.WriteAllText(outlinePath, """
            --- !u!21 &2100000
            Material:
              m_Name: Outline
              m_Shader: {fileID: 4800000, guid: efa77a80ca0344749b4f19fdd5891cbe, type: 3}
              m_SavedProperties:
                m_Floats:
                - _OutlineWidth: 1
            """);
        File.WriteAllText(outlinePath + ".meta", "guid: " + outlineGuid);
        using var package = UnityPackage.Open(prefab);
        await CheckSkinnedWidths(parent, package, outlineGuid);
        Slot root = parent.AddSlot("Outline exclusion regression"), assets = root.AddSlot("Assets");
        var material = assets.AddSlot("Outlined").AttachComponent<XiexeToonMaterial>();
        material.Outline.Value = XiexeToonMaterial.OutlineStyle.Lit;
        material.OutlineWidth.Value = 0.15f;
        material.Color.Value = new colorX(0.3f, 0.4f, 0.5f, 1, ColorProfile.Linear);
        var controlMaterial = assets.AddSlot("Control").AttachComponent<XiexeToonMaterial>();
        controlMaterial.Outline.Value = XiexeToonMaterial.OutlineStyle.Lit;
        var mesh = new MeshX { HasUV0s = true };
        for (int i = 0; i < 6; i++)
        {
            mesh.AddVertex(new float3(i % 3, i / 3, 0));
            mesh.RawUV0s[i] = new float2(i < 3 ? 0.75f : 0.25f, 0.75f);
        }
        mesh.AddSubmesh<TriangleSubmesh>().AddTriangle(0, 1, 2);
        ((TriangleSubmesh)mesh.GetSubmesh(0)).AddTriangle(3, 4, 5);
        mesh.AddBlendShape("Eye").AddFrame(1).RawPositions[0] = new float3(0, 0, 1);
        var provider = assets.AddSlot("Shared mesh").AttachComponent<StaticMesh>();
        var engine = root.Engine;
        await default(ToBackground);
        var uri = await engine.LocalDB.SaveAssetAsync(mesh).ConfigureAwait(false);
        await default(ToWorld);
        provider.URL.Value = uri;
        var first = Skin("First", material); var second = Skin("Second", material);
        var control = Skin("Control", controlMaterial);
        for (int i = 0; i < 7200 && !provider.IsAssetAvailable; i++) await default(NextUpdate);
        if (!provider.IsAssetAvailable) throw new Exception("Outline source mesh not loaded");
        var info = new LilToonInfo { OutlineDeleteMesh = true, OutlineWidth = 0.15f,
            OutlineMaskGuid = maskGuid, MainTexOffset = new System.Numerics.Vector2(0.5f, 0) };
        await VrchatMaterialBuilder.ApplyOutlineExclusions(root, assets, package,
            new Dictionary<XiexeToonMaterial, LilToonInfo> { [material] = info });
        Check(first.Materials.Count == 2 && second.Materials.Count == 2 && control.Materials.Count == 1 &&
            control.Mesh.Target == provider && provider.Asset.Data.SubmeshCount == 1,
            "outline exclusions isolate mesh providers and preserve an unrelated shared mesh/material user");
        var plain = first.Materials[1] as XiexeToonMaterial;
        Check(plain != null && plain.Outline.Value == XiexeToonMaterial.OutlineStyle.None &&
            plain.Color.Value == material.Color.Value && plain.Culling.Value == material.Culling.Value &&
            second.Materials[1] == plain && material.Outline.Value == XiexeToonMaterial.OutlineStyle.Lit,
            "outline-free material preserves surface properties and is reused without changing the original");
        Check(first.Mesh.Asset.Data.GetSubmesh(1).RawIndicies.Take(3).SequenceEqual(new[] { 0, 1, 2 }) &&
            first.Mesh.Asset.Data.BlendShapes.Single().Frames.Single().RawPositions[0] == new float3(0, 0, 1),
            "outline mask sampling honors bottom-left UVs, main transform and repeat, with blendshapes preserved after asset reload");
        // No mask means shader white; width zero still discards the outline of the whole submesh.
        info.OutlineMaskGuid = null; info.OutlineWidth = 0;
        await VrchatMaterialBuilder.ApplyOutlineExclusions(root, assets, package,
            new Dictionary<XiexeToonMaterial, LilToonInfo> { [controlMaterial] = info });
        Check(control.Mesh.Target == provider && control.Materials.Count == 1 &&
            ((XiexeToonMaterial)control.Materials[0]).Outline.Value == XiexeToonMaterial.OutlineStyle.None,
            "fully excluded submesh needs no geometry rewrite");

        SkinnedMeshRenderer Skin(string name, XiexeToonMaterial mat)
        {
            var skin = root.AddSlot(name).AttachComponent<SkinnedMeshRenderer>();
            skin.Mesh.Target = provider; skin.Materials.Add(mat); return skin;
        }
        root.Destroy();
    }

    private static async Task CheckSkinnedWidths(Slot parent, UnityPackage package, string materialGuid)
    {
        Slot root = parent.AddSlot("Skinned outline regression"), assets = root.AddSlot("Assets");
        var mesh = new MeshX { HasNormals = true, HasBoneBindings = true };
        mesh.AddBone("Bone").BindPose = float4x4.Scale(float3.One * 0.01f);
        foreach (var normal in new[] { float3.Right, float3.Up })
        {
            int start = mesh.VertexCount;
            foreach (var point in new[] { float3.Zero, float3.Right, float3.Up })
            {
                var vertex = mesh.AddVertex(point);
                vertex.Normal = normal;
                vertex.BoneBinding = new BoneBinding { weight0 = 1 };
            }
            mesh.AddSubmesh<TriangleSubmesh>().AddTriangle(start, start + 1, start + 2);
        }
        var provider = assets.AttachComponent<StaticMesh>();
        provider.URL.Value = await root.Engine.LocalDB.SaveAssetAsync(mesh);
        await default(ToWorld);
        var avatar = new VrchatAvatar { FbxGuid = "model", FbxImportScale = 0.01f };
        avatar.FbxMaterialGuids["Outline"] = materialGuid;
        var placeholder = assets.AddSlot("Outline").AttachComponent<UnlitMaterial>();
        var sources = new Dictionary<Slot, string>();
        SkinnedMeshRenderer Skin(string name, float3 boneScale)
        {
            var skin = root.AddSlot(name).AttachComponent<SkinnedMeshRenderer>();
            skin.Mesh.Target = provider;
            skin.Materials.Add(placeholder);
            skin.Materials.Add(placeholder);
            var bone = root.AddSlot(name + " bone");
            bone.LocalScale = boneScale;
            skin.Bones.Add(bone);
            sources[skin.Slot] = avatar.FbxGuid;
            return skin;
        }
        var cloth = Skin("Clothing", new float3(0.25f, 0.5f, 1f));
        var body = Skin("Body", float3.One);
        var native = Skin("Native mesh copy", float3.One * 50f);
        sources[native.Slot] = "mesh-asset";
        var timeout = DateTime.UtcNow.AddMinutes(2);
        while (provider.Asset?.Data == null)
        {
            if (DateTime.UtcNow >= timeout) throw new TimeoutException("Skinned outline mesh did not load");
            await default(NextUpdate);
        }

        await VrchatMaterialBuilder.Apply(root, assets, avatar, package, sources);
        float Width(SkinnedMeshRenderer skin, int index) => ((XiexeToonMaterial)skin.Materials[index]).OutlineWidth.Value;
        float x = Width(cloth, 0), y = Width(cloth, 1);
        Check(Math.Abs(x - 0.25f) < 0.0001f && Math.Abs(y - 0.5f) < 0.0001f &&
            Width(body, 0) == 1f && Width(body, 1) == 1f,
            $"Skinned lilToon outline widths follow submesh normals and isolate shared materials (clothing {x:G6}, {y:G6}, body {Width(body, 0):G6})");
        Check(Math.Abs(Width(native, 0) - 0.5f) < 0.0001f && Width(native, 0) == Width(native, 1),
            "Native mesh copies retain Unity units when they share a material with an FBX mesh");
        root.Destroy();
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        Console.WriteLine("PASS: " + message);
    }
}
