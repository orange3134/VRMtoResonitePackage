using System.Globalization;
using System.Text.Json;

namespace VrmToResonitePackage.Unity;

public sealed partial class UnityPackage
{
    private sealed record EditorSceneObject(int Id, int Owner, int Parent, string Data,
        string ScriptGuid, long ScriptId, EditorReference[] References);
    private sealed record EditorReference(string Path, int Target);

    // Instance IDs are local to this snapshot. Persistent references already have GUIDs and file IDs.
    private static UnityScene ReadEditorScene(EditorSceneObject[] objects)
    {
        if (objects is not { Length: > 0 })
            throw new InvalidDataException("Unity から GameObject を取得できませんでした。");
        var documents = new Dictionary<int, YamlDocument>();
        foreach (var item in objects)
        {
            using var json = JsonDocument.Parse(item.Data);
            var component = json.RootElement.EnumerateObject().Single();
            int classId = component.Name switch
            {
                "GameObject" => 1, "Transform" => 4, "MeshRenderer" => 23, "MeshFilter" => 33,
                "Animator" => 95, "MonoBehaviour" => 114, "SkinnedMeshRenderer" => 137, "RectTransform" => 224,
                _ => throw new InvalidDataException($"未対応のオブジェクトです: {component.Name}"),
            };
            var references = item.References?.ToDictionary(r => r.Path, r => r.Target);
            var root = ReadEditorField(component.Value, "", references);
            if (classId == 1)
                root.Map["m_Component"] = new() { Seq = new() };
            else
                root.Map["m_GameObject"] = Reference(item.Owner);
            if (classId is 4 or 224)
            {
                root.Map["m_Father"] = Reference(item.Parent);
                root.Map["m_Children"] = new() { Seq = new() };
            }
            if (classId == 114 && !string.IsNullOrEmpty(item.ScriptGuid))
            {
                var script = Reference(item.ScriptId);
                script.Map["guid"] = new() { ScalarValue = item.ScriptGuid };
                root.Map["m_Script"] = script;
            }
            documents.Add(item.Id, new YamlDocument
            {
                ClassId = classId, FileId = item.Id, TypeName = component.Name, Root = root,
            });
        }
        foreach (var item in objects)
        {
            if (item.Owner != 0)
                documents[item.Owner].Root["m_Component"].Seq.Add(new()
                    { Map = new() { ["component"] = Reference(item.Id) } });
            if (item.Parent != 0)
                documents[item.Parent].Root["m_Children"].Seq.Add(Reference(item.Id));
        }
        return UnityScene.FromDocuments(documents.Values);
    }

    private static YamlNode Reference(long id) => new()
    {
        Map = new() { ["fileID"] = new() { ScalarValue = id.ToString(CultureInfo.InvariantCulture) } },
    };

    private static YamlNode ReadEditorField(JsonElement field, string path, Dictionary<string, int> references)
    {
        if (references != null && references.TryGetValue(path, out int target)) return Reference(target);
        switch (field.ValueKind)
        {
            case JsonValueKind.Object:
                if (field.TryGetProperty("instanceID", out _)) return Reference(0);
                var map = new Dictionary<string, YamlNode>();
                foreach (var property in field.EnumerateObject())
                {
                    string child = path.Length == 0 ? property.Name : path + "." + property.Name;
                    map[property.Name] = ReadEditorField(property.Value, child, references);
                }
                return new() { Map = map };
            case JsonValueKind.Array:
                var items = new List<YamlNode>();
                foreach (var child in field.EnumerateArray())
                    items.Add(ReadEditorField(child, $"{path}.Array.data[{items.Count}]", references));
                return new() { Seq = items };
            case JsonValueKind.True: return new() { ScalarValue = "1" };
            case JsonValueKind.False: return new() { ScalarValue = "0" };
            default: return new() { ScalarValue = field.ToString() };
        }
    }
}
