using VrmToResonitePackage.Unity;

internal static class FbxImportScaleChecks
{
    internal static void Run(UnityAsset asset, bool ascii)
    {
        // Unity 2022.3 keeps useFileUnits in the meta even when Convert Units is off.
        Check(asset, "useFileUnits: 1\n    useFileScale: 0", 2f);
        Check(asset, "useFileUnits: 0\n    useFileScale: 1", .02f);
        Check(asset, "useFileUnits: 0", 2f);
        Check(asset, "", .02f);

        if (ascii)
        {
            var lines = File.ReadAllLines(asset.DiskPath).ToList();
            lines.RemoveAll(line => line.TrimStart().StartsWith("P: \"OriginalUnitScaleFactor\"", StringComparison.Ordinal));
            int unit = lines.FindIndex(line => line.TrimStart().StartsWith("P: \"UnitScaleFactor\"", StringComparison.Ordinal));
            var copy = new UnityAsset { DiskPath = asset.DiskPath + ".units.fbx", LogicalPath = asset.LogicalPath, MetaPath = asset.MetaPath };
            lines.Insert(unit, "\t\tP: \"OriginalUnitScaleFactor\", \"double\", \"Number\", \"\", 100");
            lines[unit + 1] = "\t\tP: \"UnitScaleFactor\", \"double\", \"Number\", \"\", 2.54";
            File.WriteAllLines(copy.DiskPath, lines);
            Check(copy, "", .0508f);
            lines.RemoveAt(unit + 1);
            File.WriteAllLines(copy.DiskPath, lines);
            Check(copy, "", .02f);
        }
        Console.WriteLine($"PASS: Unity Convert Units, global scale and FBX unit defaults ({(ascii ? "ASCII" : "binary")})");
    }

    private static void Check(UnityAsset asset, string flags, float expected)
    {
        File.WriteAllText(asset.MetaPath, $"ModelImporter:\n  meshes:\n    globalScale: 2\n    {flags}\n");
        var model = new UnityModelFileIdResolver(asset);
        if (Math.Abs(model.ImportScale - expected) > 1e-6f || model.UpAxis != "Y+")
            throw new Exception($"Unexpected FBX scale or axis in {asset.DiskPath}: {model.ImportScale}, {model.UpAxis}; expected {expected}, Y+ ({flags})");
    }
}
