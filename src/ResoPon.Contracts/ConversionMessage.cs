using System;

namespace ResoPon.Contracts
{
    public enum ConversionStage
    {
        InitializingEngine,
        LoadingAvatar,
        LoadingMeshes,
        BuildingRig,
        ConvertingMaterials,
        BuildingPhysics,
        BuildingExpressions,
        ExportingPackage,
    }

    public static class ConversionMessage
    {
        public const string OutputPrefix = "RESOPON_OUTPUT:";
        public const string LogPrefix = "RESOPON_LOG:";
        public const string UnityLogDirectoryVariable = "RESOPON_UNITY_LOG_DIRECTORY";
        public const string ProgressPrefix = "RESOPON_PROGRESS:";
        public const string SetupSkipped = "RESOPON_SETUP_SKIPPED";

        public static bool TryReadStage(string line, out ConversionStage stage)
        {
            stage = default;
            if (!line.StartsWith(ProgressPrefix, StringComparison.Ordinal)) return false;
            string name = line.Substring(ProgressPrefix.Length);
            return Enum.IsDefined(typeof(ConversionStage), name) && Enum.TryParse(name, out stage);
        }
    }
}
