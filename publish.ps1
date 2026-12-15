# Distribution build script.
# Output: publish\ResoPon.exe (single file, requires the .NET 11 Desktop Runtime for x64).
# Resonite DLLs are NOT bundled; they are loaded from the installed Resonite at runtime.
param(
    [string]$ResonitePath = "",
    [string]$Output = "$PSScriptRoot\publish",
    [string]$Version = "0.0.0-dev"
)

$project = Join-Path $PSScriptRoot "src\VrmToResonitePackage\VrmToResonitePackage.csproj"

$publishArgs = @(
    "publish", $project,
    "-p:Version=$Version",
    "-c", "Release",
    "-r", "win-x64",
    "--self-contained", "false",
    "-p:PublishSingleFile=true",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-o", $Output
)
if ($ResonitePath -ne "") {
    $publishArgs += "-p:ResonitePath=$ResonitePath"
}

& dotnet $publishArgs

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

Write-Host ""
Write-Host "Output: $Output\ResoPon.exe"
