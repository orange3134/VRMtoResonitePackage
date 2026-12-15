param([Parameter(Mandatory)] [string]$Dump)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$work = (New-Item -ItemType Directory -Path "$repo/.tmp_verify/archive-$([guid]::NewGuid())").FullName
$source = Join-Path $work 'source'
$copy = Join-Path $work 'copy'
foreach ($root in $source, $copy) {
    New-Item -ItemType Directory -Path "$root/Assets", "$root/ProjectSettings" | Out-Null
    Set-Content "$root/ProjectSettings/ProjectVersion.txt" 'fixture'
    Set-Content "$root/Assets/Test.prefab" 'avatar'
    Set-Content "$root/Assets/FX.controller" 'original'
}
function Get-Digest($path) { (Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant() }
function Write-Fixture($name, $data) { $data | ConvertTo-Json -Depth 8 | Set-Content "$work/$name.json" }
$archive = "$work/Test.unitypackage"
Set-Content $archive 'archive'
$guid = [guid]::NewGuid().ToString('N')
Write-Fixture 'registry' @{ cases = @(@{ id='test'; inputPath=$archive; unityResolvedCollection=@{
    coveragePath="$work/coverage.json"; resultPath="$work/result.json"
} }) }
Write-Fixture 'coverage' @{ cases = @(@{ id='test'; inputSha256=(Get-Digest $archive); prefabGuid=$guid }) }
$files = @(Get-ChildItem "$source/Assets" | ForEach-Object { @{ path=$_.FullName; sha256=(Get-Digest $_.FullName) } })
Write-Fixture 'result' @{ id='test'; status='captured'; prefabPath='Assets/Test.prefab'; prefabGuid=$guid
    inputSha256=(Get-Digest "$source/Assets/Test.prefab"); dependencyFiles=$files }

function Start-Process {
    param($FilePath, $WindowStyle, [switch]$PassThru, [switch]$Wait, $ArgumentList)
    if ($FilePath -ne 'mock-unity') { throw "Unexpected program: $FilePath" }
    $job = (Get-Content "$out/jobs.json" -Raw | ConvertFrom-Json).cases[0]
    if ($job.project -ne $copy) { throw "Selected the wrong project" }
    if ($job.dependenciesVerified) { throw "Marked verified before Unity ran" }
    Copy-Item "$out/jobs.json" "$out/pending.json"
    New-Item -ItemType Directory -Path $job.output | Out-Null
    Set-Content "$($job.output)/capture.json" '{"status":"captured"}'
    if ($scenario -eq 'during') { Set-Content "$copy/Assets/FX.controller" 'changed' }
    [pscustomobject]@{ExitCode=0}
}

foreach ($scenario in 'same', 'before', 'during') {
    $out = "$work/$scenario"
    Copy-Item "$source/Assets/FX.controller" "$copy/Assets/FX.controller"
    if ($scenario -eq 'before') { Set-Content "$copy/Assets/FX.controller" 'changed' }
    try {
        & "$repo/scripts/capture-avatar-inputs.ps1" -Registry "$work/registry.json" -Projects $copy -Unity mock-unity -Output $out
        if ($scenario -ne 'same') { throw "Accepted dependency changed $scenario capture" }
        if (!(Get-Content "$out/jobs.json" -Raw | ConvertFrom-Json).cases[0].dependenciesVerified) {
            throw 'Missing verification after capture'
        }
    } catch {
        if ($scenario -eq 'same' -or $_.Exception.Message -ne 'Capture incomplete: test') { throw }
        $job = (Get-Content "$out/jobs.json" -Raw | ConvertFrom-Json).cases[0]
        if ($job.error -notlike '*FX.controller*' -or $job.dependenciesVerified -or ($scenario -eq 'before' -and $job.project)) {
            throw 'Expected a rejected dependency'
        }
    }
    Write-Host "PASS: archive dependencies $scenario"
}

& dotnet $Dump --input-parity "$work/same/pending.json" "$work/replay"
if ($LASTEXITCODE -ne 2) { throw 'Expected an unverified comparison' }
$result = @(Get-Content "$work/replay/summary.json" -Raw | ConvertFrom-Json)[0]
if ($result.status -ne 'unverified' -or $result.error -notlike '*Recapture*') { throw 'Expected a recapture request' }
Write-Host 'PASS: interrupted archive capture cannot be reused'
