param(
    [string]$Tag,
    [string]$ResonitePath = "",
    [string]$Output = "$PSScriptRoot\publish",
    [string]$AssetName = "ResoPon.exe",
    [switch]$CreateTag,
    [switch]$PushTag,
    [switch]$Prerelease,
    [ValidateSet("Patch", "Minor", "Major", "Alpha", "Beta", "RC", "Stable")]
    [string]$Bump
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

if ($Tag -and $Bump) { throw "Specify either -Tag or -Bump." }
if (-not $CreateTag -and -not $Tag) { throw "Specify -Tag or use -CreateTag." }
Get-Command python -ErrorAction Stop | Out-Null
$repo = git rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0 -or (Convert-Path -LiteralPath $repo) -ne $PSScriptRoot) {
    throw "Run release.ps1 from its own checkout."
}
$versionScript = Join-Path $PSScriptRoot "vpm\release_version.py"
$interactive = $CreateTag -and -not $Tag -and -not $Bump
if (-not $Tag) {
    $json = & python -B $versionScript
    if ($LASTEXITCODE -ne 0 -or -not $json) { throw "Could not read local and origin tags." }
    $plan = $json | ConvertFrom-Json
    if ($interactive) {
        Write-Host "Latest stable: $($plan.stable)    Current: $($plan.current)"
        $options = @($plan.choices.PSObject.Properties)
        for ($i = 0; $i -lt $options.Count; $i++) {
            Write-Host ("[{0}] {1,-8} {2}" -f ($i + 1), $options[$i].Name, $options[$i].Value)
        }
        Write-Host "[$($options.Count + 1)] Custom"
        Write-Host "[0] Cancel"
        $answer = Read-Host "Select [1]"
        if ($answer -eq "") { $answer = "1" }
        if ($answer -eq "0") { return }
        if ($answer -notmatch '^[1-9][0-9]*$' -or [int]$answer -gt ($options.Count + 1)) {
            throw "Invalid selection."
        }
        if ([int]$answer -eq $options.Count + 1) {
            $Tag = (Read-Host "Custom tag (e.g. v1.2.3)").Trim()
            if (-not $Tag) { return }
            if ($Tag -cmatch '^[0-9]') { $Tag = "v$Tag" }
        } else {
            $Tag = $options[([int]$answer - 1)].Value
        }
    } else {
        $Tag = $plan.choices.$Bump
        if (-not $Tag) { throw "Bump $Bump unavailable. Choose: $($plan.choices.PSObject.Properties.Name -join ', ')" }
    }
}

$checkArgs = @("-B", $versionScript, "--check-tag=$Tag")
if ($CreateTag) { $checkArgs += "--create" }
$head = & python @checkArgs
if ($LASTEXITCODE -ne 0 -or -not $head) {
    throw "Could not verify the release commit for $Tag."
}
$version = $Tag.Substring(1)
$isPrerelease = $version.Contains("-")
if ($Prerelease -and -not $isPrerelease) {
    throw "-Prerelease requires a version suffix such as -rc.1."
}
if ($AssetName -cne "ResoPon.exe") {
    throw "The updater requires ResoPon.exe."
}
$kind = if ($isPrerelease) { "Prerelease" } else { "Stable" }
Write-Host "Release: $Tag ($kind)"
Write-Host "Create tag: $CreateTag    Push tag: $PushTag"
Write-Host "Assets: $AssetName, ResoPon.Unity-$version.zip"
if ($interactive -and (Read-Host "Continue? [y/N]") -notmatch '^(y|yes)$') { return }

$packageScript = Join-Path $PSScriptRoot "vpm\package.py"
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

git diff --quiet $head --
if ($LASTEXITCODE -ne 0) { throw "Release sources changed during the build." }
if ($CreateTag) {
    git tag $Tag $head
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to create git tag: $Tag"
    }
}

if ($PushTag) {
    git push origin "refs/tags/$Tag"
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
if ($isPrerelease) {
    $releaseArgs += @("--prerelease", "--latest=false")
}
gh @releaseArgs

if ($LASTEXITCODE -ne 0) {
    throw "Release creation failed. Check GitHub for a draft and verify both assets before retrying."
}

Write-Host ""
Write-Host "Uploaded: $exePath"
Write-Host "Uploaded: $zipPath"
