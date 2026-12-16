# Local release script.
# Build and verify both assets locally before creating the GitHub Release.
param(
    [Parameter(Mandatory = $true)][string]$Tag,
    [string]$ResonitePath = "",
    [string]$Output = "$PSScriptRoot\publish",
    [string]$AssetName = "ResoPon.exe",
    [switch]$CreateTag,
    [switch]$PushTag,
    [switch]$Prerelease
)

$ErrorActionPreference = "Stop"
if (Test-Path variable:PSNativeCommandUseErrorActionPreference) {
    $PSNativeCommandUseErrorActionPreference = $false
}

$gh = Get-Command gh -ErrorAction SilentlyContinue
if ($null -eq $gh) {
    throw "GitHub CLI 'gh' was not found. Install it and run 'gh auth login' first."
}

$publishScript = Join-Path $PSScriptRoot "publish.ps1"
if (-not (Test-Path $publishScript)) {
    throw "publish.ps1 was not found: $publishScript"
}

$number = '(0|[1-9][0-9]*)'
$identifier = "($number|[0-9A-Za-z-]*[A-Za-z-][0-9A-Za-z-]*)"
if ($Tag -cnotmatch "^v$number\.$number\.$number(-$identifier(\.$identifier)*)?\z") {
    throw "Expected vMAJOR.MINOR.PATCH with an optional prerelease suffix."
}
$version = $Tag.Substring(1)
if ($version.Contains("-") -ne [bool]$Prerelease) {
    throw "Use -Prerelease and a suffix such as -rc.1 together."
}
if ($AssetName -cne "ResoPon.exe") {
    throw "The updater requires ResoPon.exe."
}
$packageScript = Join-Path $PSScriptRoot "vpm\package.py"
Get-Command python -ErrorAction Stop | Out-Null
& $publishScript -Version $version -ResonitePath $ResonitePath -Output $Output
if ($LASTEXITCODE -ne 0) {
    throw "publish.ps1 failed with exit code $LASTEXITCODE."
}

$exePath = Join-Path $Output $AssetName
if (-not (Test-Path $exePath)) {
    throw "Release asset was not found: $exePath"
}

$actual = [System.Diagnostics.FileVersionInfo]::GetVersionInfo((Resolve-Path $exePath)).ProductVersion
if ($actual -cne $version) {
    throw "Expected ResoPon.exe $version but found $actual."
}

$zipPath = Join-Path $Output "ResoPon.Unity-$version.zip"
& python $packageScript $Tag --output $Output
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $zipPath -PathType Leaf)) {
    throw "Failed to build and verify the VPM package for $Tag."
}

$head = git rev-parse HEAD
if ($LASTEXITCODE -ne 0) { throw "Could not determine release commit." }
if ($CreateTag) {
    git tag $Tag
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to create git tag: $Tag"
    }
}

if ($PushTag) {
    git push origin $Tag
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to push git tag: $Tag"
    }
}

$releaseTitle = "ResoPon $Tag"

$notes = "Use ResoPon.exe from this release with the matching Unity extension $version. " +
    "VPM only updates the extension. " +
    "https://github.com/orange3134/VRMtoResonitePackage/releases/download/$Tag/ResoPon.exe"
$releaseArgs = @("release", "create", $Tag, $exePath, $zipPath, "--target", $head,
    "--title", $releaseTitle, "--notes", $notes)
if ($Prerelease) {
    $releaseArgs += @("--prerelease", "--latest=false")
}
gh @releaseArgs

if ($LASTEXITCODE -ne 0) {
    throw "Release creation failed. Check GitHub for a draft and verify both assets before retrying."
}

Write-Host ""
Write-Host "Uploaded: $exePath"
Write-Host "Uploaded: $zipPath"
