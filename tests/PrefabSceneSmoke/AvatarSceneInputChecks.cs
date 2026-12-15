using Elements.Assets;
using Elements.Core;
using FrooxEngine;
using ResoPon.Contracts;
using VrmToResonitePackage;
using VrmToResonitePackage.Vrchat;

internal static class AvatarSceneInputChecks
{
    public static async Task Run(Slot parent)
    {
        var root = parent.AddSlot("Indexed scene");
        var assets = root.AddSlot("Assets");
        var mesh = new MeshX { HasBoneBindings = true };
        mesh.AddBone("Joint").BindPose = root.GlobalToLocal * root.LocalToGlobal;
        foreach (var point in new[] { float3.Zero, new float3(1, 0, 0), new float3(0, 1, 0) })
        {
            var vertex = mesh.AddVertex(point);
            vertex.BoneBinding = new BoneBinding { boneIndex0 = 0, weight0 = 1 };
        }
        mesh.AddSubmesh<TriangleSubmesh>().AddTriangle(0, 1, 2);
        mesh.AddDenseBlendShape("Fit").AddFrame(1).SetPositionDelta(0, new float3(0.03f, 0, 0));
        var asset = await AvatarMeshAsset.StoreAsync(root.Engine.LocalDB, "Shared", mesh);
        await default(ToWorld);

        static AvatarNode Node(string name, int parent, bool active = true) => new()
        {
            Name = name, Parent = parent, Active = active, Position = [0, 0, 0], Rotation = [0, 0, 0, 1], Scale = [1, 1, 1]
        };
        var editor = new AvatarInput
        {
            Nodes = [Node(root.Name, -1), Node("Joint", 0, false), Node("Joint", 0), Node("Body", 0), Node("Copy", 0)],
            Renderers =
            [
                new() { Node = 3, Mesh = 0, Skinned = true, Enabled = true, Bones = [2], Weights = [25] },
                new() { Node = 4, Mesh = 0, Skinned = true, Enabled = false, Bones = [1], Weights = [75] }
            ]
        };
        var built = await AvatarSceneInput.FromEditor(editor, [asset]).Build(root, assets);
        var body = (SkinnedMeshRenderer)built.Renderers[0];
        var copy = (SkinnedMeshRenderer)built.Renderers[1];
        if (body.Mesh.Target == null || copy.Mesh.Target != body.Mesh.Target || !body.Enabled || copy.Enabled ||
            body.Bones[0] != built.Nodes[2] || copy.Bones[0] != built.Nodes[1] || body.Bones[0] == copy.Bones[0] ||
            body.BlendShapeWeights[0] != 0.25f || copy.BlendShapeWeights[0] != 0.75f || !built.Nodes[1].ActiveSelf)
            throw new Exception("Indexed renderer bindings lost joint identity, shared mesh or per-renderer state.");
        built.ApplyActiveStates();
        if (built.Nodes[1].ActiveSelf || !built.Nodes[2].ActiveSelf)
            throw new Exception("A same-name sibling received the wrong active state.");

        var model = new AvatarModel();
        model.NodeTargets[42] = new VrchatBoneTarget("model", "Joint", "Joint");
        var weights = new Dictionary<SkinnedMeshRenderer, IReadOnlyList<(int, float)>> { [body] = [(0, 50)] };
        var imported = await AvatarSceneInput.FromImport(root, model, _ => built.Nodes[2], weights).Build(root, assets);
        if (imported.Nodes[42] != body.Bones[0] || imported.Renderers.Length != 2 || !imported.Renderers.Contains(body) ||
            !imported.Renderers.Contains(copy) || body.BlendShapeWeights[0] != 0.5f || copy.BlendShapeWeights[0] != 0.75f ||
            assets.GetComponentsInChildren<StaticMesh>().Count() != 1 || root.GetComponentsInChildren<MeshRenderer>().Count() != 2)
            throw new Exception("Reusing import bindings duplicated assets or changed an unrelated renderer.");
        var mirror = root.AddSlot("First person copy").AttachComponent<MeshRenderer>();
        mirror.Mesh.Target = body.Mesh.Target;
        mirror.EnabledField.DriveFrom(body.EnabledField);
        await MeshLoadingSetup.Apply(root);
        await default(ToWorld);
        for (int i = 0; i < 10; i++) await default(NextUpdate);
        if (!body.Enabled || copy.Enabled || !mirror.Enabled)
            throw new Exception($"Mesh loading changed renderer visibility: body={body.Enabled}, copy={copy.Enabled}, mirror={mirror.Enabled}.");
        if (mirror.Slot.GetComponent<DynamicValueVariableDriver<bool>>() != null)
            throw new Exception("Mesh loading tried to drive an already linked first-person renderer.");
        root.Destroy();
        Console.WriteLine("PASS: Indexed scenes retain shared meshes, same-name joints and imported renderer identities");
    }
}
