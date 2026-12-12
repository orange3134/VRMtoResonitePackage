namespace VrmToResonitePackage;

public sealed record ConversionRunResult(int ExitCode, IReadOnlyList<string> OutputFiles, string LogPath, int Failures)
{
    public const int RestartAfterTimeout = 4;
}
