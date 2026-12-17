using System.Globalization;

namespace VrmToResonitePackage.Unity;

/// <summary>Applies Unity serialized property paths without depending on a component type.</summary>
internal static class UnityPropertyOverrides
{
    internal const int MaxArrayLength = 1_000_000;

    // A resize specifies the exact length. An element write specifies a minimum length.
    internal static (int? Index, int Length) ReadArrayEdit(string element, YamlNode value, string path)
    {
        if (element == "size")
        {
            if (int.TryParse(value?.AsString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int length) &&
                length is >= 0 and <= MaxArrayLength) return (null, length);
            throw new InvalidDataException($"Invalid prefab array size: {path}");
        }
        if (element.StartsWith("data[", StringComparison.Ordinal) && element.EndsWith(']') &&
            int.TryParse(element.AsSpan(5, element.Length - 6), NumberStyles.None, CultureInfo.InvariantCulture, out int index) &&
            index < MaxArrayLength) return (index, index + 1);
        throw new InvalidDataException($"Invalid array property: {path}");
    }

    public static YamlNode Clone(YamlNode node) => node == null ? null : new YamlNode
    {
        ScalarValue = node.ScalarValue,
        Bytes = node.Bytes?.ToArray(),
        Map = node.Map?.ToDictionary(pair => pair.Key, pair => Clone(pair.Value)),
        Seq = node.Seq?.Select(Clone).ToList(),
    };

    public static YamlDocument Clone(YamlDocument document) => new()
    {
        ClassId = document.ClassId, FileId = document.FileId, TypeName = document.TypeName,
        Stripped = document.Stripped, Root = Clone(document.Root),
    };

    public static void Apply(YamlDocument document, YamlNode modification, string declaringGuid)
    {
        string path = modification["propertyPath"]?.AsString();
        if (string.IsNullOrEmpty(path)) throw new InvalidDataException("Empty prefab property path.");
        string[] parts = path.Split('.');
        Set(document.Root, 0);

        void Set(YamlNode parent, int offset)
        {
            if (parent?.Map == null)
                throw new InvalidDataException($"Cannot traverse prefab property: {path}");
            string key = parts[offset];
            parent.Map.TryGetValue(key, out var current);
            if (offset == parts.Length - 1)
            {
                parent.Map[key] = Value(current);
                return;
            }
            if (parts[offset + 1] == "Array")
            {
                if (offset + 2 >= parts.Length) throw new InvalidDataException($"Invalid array property: {path}");
                // Unity serializes some int arrays as a little-endian hexadecimal scalar.
                bool packed = current?.ScalarValue is { Length: > 0 } scalar &&
                    scalar.Length % 8 == 0 && scalar.All(Uri.IsHexDigit);
                var items = current?.Seq ?? (packed ? Decode(current.ScalarValue) : new List<YamlNode>());
                var (index, size) = ReadArrayEdit(parts[offset + 2], modification["value"], path);
                YamlNode template = items.FirstOrDefault();
                // Mesh replacement and sparse prefab overrides can grow a renderer's
                // weight array beyond the channels present on its original mesh.
                bool zeroFill = packed || (document.ClassId == 137 && offset == 0 && key == "m_BlendShapeWeights");
                while (items.Count < size) items.Add(Default(template, zeroFill));
                if (index == null)
                {
                    if (items.Count > size) items.RemoveRange(size, items.Count - size);
                }
                else if (offset + 3 == parts.Length) items[size - 1] = Value(items[size - 1]);
                else
                {
                    if (items[size - 1]?.Map == null) items[size - 1] = new YamlNode { Map = new() };
                    Set(items[size - 1], offset + 3);
                }
                parent.Map[key] = packed ? new YamlNode { ScalarValue = Convert.ToHexString(items
                    .SelectMany(item => BitConverter.GetBytes(item.AsInt())).ToArray()).ToLowerInvariant() }
                    : new YamlNode { Seq = items };
                return;
            }
            if (current?.Map == null) parent.Map[key] = current = new YamlNode { Map = new() };
            Set(current, offset + 1);
        }

        YamlNode Value(YamlNode current)
        {
            var reference = modification["objectReference"];
            bool isReference = current?.FileID != null || reference?.Guid != null ||
                (reference?.FileID ?? 0) != 0 ||
                ((current == null || (current.Map == null && current.Seq == null && current.ScalarValue == null)) &&
                 reference?.FileID != null && string.IsNullOrEmpty(modification["value"]?.AsString()));
            if (!isReference) return Clone(modification["value"]) ?? new YamlNode { ScalarValue = "" };
            var result = Clone(reference) ?? new YamlNode { Map = new() { ["fileID"] = new() { ScalarValue = "0" } } };
            // References introduced by an outer variant belong to that variant, not the base document.
            if ((result.FileID ?? 0) != 0 && string.IsNullOrEmpty(result.Guid))
                result.Map["guid"] = new YamlNode { ScalarValue = declaringGuid };
            return result;
        }
    }

    private static List<YamlNode> Decode(string hex)
    {
        byte[] data = Convert.FromHexString(hex);
        return Enumerable.Range(0, data.Length / 4).Select(i => new YamlNode
            { ScalarValue = BitConverter.ToInt32(data, i * 4).ToString(CultureInfo.InvariantCulture) }).ToList();
    }

    private static YamlNode Default(YamlNode template, bool zeroFill)
        => zeroFill ? new() { ScalarValue = "0" } : template?.FileID != null
            ? new() { Map = new() { ["fileID"] = new() { ScalarValue = "0" } } }
            : template?.Map != null ? new() { Map = new() } : template?.Seq != null
                ? new() { Seq = new() } : new();
}
