param([Parameter(Mandatory)] [string]$Dump, [string]$WorkRoot)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
if (!$WorkRoot) { $WorkRoot = "$repo/.tmp_verify" }
$work = (New-Item -ItemType Directory -Path "$WorkRoot/archive-$([guid]::NewGuid())").FullName
$source = Join-Path $work 'source'
$copy = Join-Path $work 'copy'
foreach ($root in $source, $copy) {
    New-Item -ItemType Directory -Path "$root/Assets", "$root/ProjectSettings" | Out-Null
    Set-Content "$root/ProjectSettings/ProjectVersion.txt" 'fixture'
    Set-Content "$root/Assets/Test.prefab" 'avatar'
    Set-Content "$root/Assets/Test.prefab.meta" 'meta'
    Set-Content "$root/Assets/FX.controller" 'original'
}
function Get-Digest($path) { (Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant() }
function Write-Fixture($name, $data) { $data | ConvertTo-Json -Depth 8 | Set-Content "$work/$name.json" }
$archive = "$work\Test.unitypackage"
Set-Content $archive 'archive'
$guid = [guid]::NewGuid().ToString('N')
$prefab = "$source\Assets\Test.prefab"
$registered = @{ id='test'; inputPath=$archive; arguments=@(); unityResolvedCollection=@{
    coveragePath="$work/coverage.json"; resultPath="$work/result.json"
} }
$coverage = @{ id='test'; status='captured'; inputPath=$archive; inputSha256=(Get-Digest $archive)
    prefabGuid=$guid; prefabPath='Assets/Test.prefab'; prefabSha256=(Get-Digest $prefab)
    conversionArguments=@(); expectedSha256=('a' * 64) }
$files = @(Get-ChildItem "$source/Assets" | ForEach-Object { @{ path=$_.FullName; sha256=(Get-Digest $_.FullName) } })
$missing = "$source\Assets\FX.controller.meta"
$files += @{ path=$missing; sha256='' }
$selection = @{ id='test'; status='captured'; prefabPath='Assets/Test.prefab'; prefabGuid=$guid
    inputSha256=(Get-Digest $prefab); dependencyFiles=$files; expectedSha256=$coverage.expectedSha256 }

function Start-Process {
    param($FilePath, $WindowStyle, [switch]$PassThru, [switch]$Wait, $ArgumentList)
    if ($FilePath -ne 'mock-unity') { throw "Unexpected program: $FilePath" }
    $job = (Get-Content "$out/jobs.json" -Raw | ConvertFrom-Json).cases[0]
    if ($job.project -ne $copy) { throw "Selected the wrong project" }
    if ($job.dependenciesVerified) { throw "Marked verified before Unity ran" }
    New-Item -ItemType Directory -Path $job.output | Out-Null
    Write-Fixture "$scenario/test/capture" @{ id=$job.id; status='captured'; path=$job.path; guid=$job.guid
        sha256=$job.sha256; after=$job.sha256; mode='Direct' }
    if ($scenario -eq 'during') { Set-Content "$copy/Assets/FX.controller" 'changed' }
    [pscustomobject]@{ExitCode=0}
}

function Test-Capture($scenario, $expectedError) {
    $out = "$work/$scenario"
    Write-Fixture 'registry' @{ cases = @($registered) }
    Write-Fixture 'coverage' @{ cases = @($coverage) }
    Write-Fixture 'result' $selection
    Copy-Item "$source/Assets/FX.controller" "$copy/Assets/FX.controller"
    if ($scenario -eq 'before') { Set-Content "$copy/Assets/FX.controller" 'changed' }
    try {
        & "$repo/scripts/capture-avatar-inputs.ps1" -Registry "$work/registry.json" -Projects $copy -Unity mock-unity -Output $out
        if ($expectedError) { throw "Accepted invalid capture: $scenario" }
        $job = (Get-Content "$out/jobs.json" -Raw | ConvertFrom-Json).cases[0]
        if (!$job.dependenciesVerified -or $missing -notin $job.files.PSObject.Properties.Name -or $null -ne $job.files.$missing) {
            throw 'Expected verified dependencies including the missing meta'
        }
    } catch {
        if (!$expectedError -or $_.Exception.Message -ne 'Capture incomplete: test') { throw }
        $job = (Get-Content "$out/jobs.json" -Raw | ConvertFrom-Json).cases[0]
        if ($job.error -notlike $expectedError -or $job.dependenciesVerified -or ($scenario -ne 'during' -and $job.project)) {
            throw "Unexpected capture result for $scenario ($($job.error))"
        }
    }
    Write-Host "PASS: capture $scenario"
}

function Test-RejectedReplay($manifest, $name, $expectedError) {
    $report = "$work/replay-$name"
    & dotnet $Dump --input-parity "$work/$manifest" $report
    if ($LASTEXITCODE -ne 2) { throw 'Expected an unverified comparison' }
    $result = @(Get-Content "$report/summary.json" -Raw | ConvertFrom-Json)[0]
    if ($result.status -ne 'unverified' -or $result.error -notlike $expectedError) { throw "Unexpected error: $($result.error)" }
    Write-Host "PASS: rejected replay $name"
}

Test-Capture 'same'
Test-Capture 'before' '*FX.controller*'
Test-Capture 'during' '*FX.controller*'
Test-RejectedReplay 'same/project-1.json' 'interrupted-archive' '*Recapture*'

$selection.expectedSha256 = 'b' * 64
Test-Capture 'wrong-result' '*registered coverage*'
$selection.expectedSha256 = $coverage.expectedSha256
$coverage.prefabPath = 'Assets/Other.prefab'
Test-Capture 'wrong-path' '*registered coverage*'
$coverage.prefabPath = $selection.prefabPath
$coverage.prefabSha256 = 'c' * 64
Test-Capture 'wrong-hash' '*registered coverage*'
$coverage.Remove('prefabSha256')
Test-Capture 'archive-without-prefab-hash'

$registered.inputPath = $prefab
$coverage.inputPath = $prefab
$coverage.inputSha256 = Get-Digest $prefab
$coverage.Remove('prefabPath')
$coverage.dependencyFiles = @{}
foreach ($file in $files) { $coverage.dependencyFiles[$file.path] = $file.sha256 }
$settings = "$source\ProjectSettings\ProjectVersion.txt"
$coverage.projectFiles = @{ $settings=(Get-Digest $settings) }
Test-Capture 'prefab'
Test-RejectedReplay 'prefab/project-1.json' 'interrupted-prefab' '*Recapture*'
Set-Content $missing 'added'
Test-RejectedReplay 'prefab/jobs.json' 'added-meta' '*Prefab dependency changed:*FX.controller.meta'
