[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$Capture,
    [Parameter(Mandatory)] [string]$Output,
    [Parameter(Mandatory)] [string]$Dump,
    [string]$Registry,
    [switch]$AllCases
)
$ErrorActionPreference = 'Stop'
function Read-JsonFile($path) { Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json }
if (!$Registry) { $Registry = "$PSScriptRoot/../.local/avatar-tests.json" }
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
$manifest = Join-Path $Capture 'jobs.json'
$jobs = (Read-JsonFile $manifest).cases
$cases = (Read-JsonFile $Registry).cases
if ($AllCases -and (Compare-Object $cases.id $jobs.id -CaseSensitive)) { throw 'Capture does not cover the registry' }
if (Test-Path -LiteralPath $Output) { throw 'Choose a fresh report directory' }
foreach ($job in $jobs) {
    $case = @($cases | Where-Object id -ceq $job.id)
    if ($case.Count -ne 1) { throw "Missing or ambiguous case: $($job.id)" }
    $source = $case[0].inputPath
    if (![IO.Path]::IsPathRooted($source)) { $source = Join-Path (Split-Path -Parent (Resolve-Path -LiteralPath $Registry).Path) $source }
    if (($case[0].arguments -join "\0") -cne ($job.arguments -join "\0") -or
        $source -ne $job.input) { throw "Registry selection changed: $($job.id)" }
}
& dotnet $Dump --input-parity $manifest $Output
$code = $LASTEXITCODE
$summary = Join-Path $Output 'summary.json'
if (!(Test-Path -LiteralPath $summary)) { throw "Comparison failed ($code)" }
$results = @((Read-JsonFile $summary))
if ($results.Count -ne $jobs.Count) { throw 'Incomplete summary' }

$extra = @()
$dependencies = Join-Path $Output 'dependencies'
foreach ($row in $results) {
    if ($row.status -ne 'partial' -or $row.error -notlike 'MISSING_PREFAB_SOURCE:*') { continue }
    $case = $cases | Where-Object id -eq $row.id
    try {
        $collection = $case.unityResolvedCollection
        $resultPath = $collection.resultPath
        if (!$resultPath) {
            $source = (Read-JsonFile $collection.coveragePath).cases | Where-Object id -eq $row.id
            $resultPath = Join-Path (Split-Path -Parent $source.expectedPath) 'result.json'
        }
        $selection = Read-JsonFile $resultPath
        $files = @{}
        foreach ($file in $selection.dependencyFiles) {
            if ($file.path -match '\.prefab(\.meta)?$') { $files[$file.path] = $file.sha256 }
        }
        if (!$files.Count) { continue }
        $folder = [IO.Directory]::CreateDirectory($dependencies)
        [IO.File]::WriteAllText((Join-Path $folder.FullName "$($row.id).json"), ($files | ConvertTo-Json))
        $extra += $jobs | Where-Object id -eq $row.id
    } catch { Write-Warning $_.Exception.Message }
}
if ($extra.Count) {
    $selected = Join-Path $dependencies 'jobs.json'
    [IO.File]::WriteAllText($selected, (@{cases=$extra} | ConvertTo-Json -Depth 8))
    & dotnet $Dump --input-parity $selected (Join-Path $Output 'supplemented') --dependencies $dependencies
    if ($LASTEXITCODE -notin 0,1) { Write-Warning 'Some external dependencies could not be verified' }
}

$lines = @('# Avatar input comparison', '', 'Each case compares the fields listed in summary.json. Partial results exclude missing fields.', '')
foreach ($group in ($results | Group-Object mode)) {
    if (!$group.Name) {
        $lines += "## Unverified ($($group.Count))", ''
        foreach ($item in $group.Group) { $lines += "- $($item.id) $($item.error)" }
        $lines += ''
        continue
    }
    $headers = @($group.Group.compared | Sort-Object -Unique)
    $lines += "## $($group.Name) ($($group.Count))", ''
    $lines += '| Case | Status | ' + ($headers -join ' | ') + ' |'
    $lines += '|---|---|' + ('---|' * $headers.Count)
    foreach ($item in $group.Group) {
        $cells = foreach ($header in $headers) {
            if ($header -notin $item.compared) { '?' }
            elseif ($header -in $item.different) { 'diff' }
            else { 'ok' }
        }
        $link = $item.id
        if ($item.compared.Count) { $link = "[$link]($link/diff.json)" }
        $lines += "| $link | $($item.status) | " + ($cells -join ' | ') + ' |'
    }
    $lines += ''
}
foreach ($item in $results) { if ($item.mode -and $item.error) { $lines += "- $($item.id) $($item.error)" } }
$bakes = @($results | Where-Object { $_.hierarchyOrigin })
if ($bakes.Count) {
    $lines += '', '## NDMF hierarchy', '', 'Each link compares transforms and humanoid assignments before and after baking with the standalone input.', ''
    $lines += '| Case | Hierarchy difference |', '|---|---|'
    foreach ($item in $bakes) {
        $lines += "| [$($item.id)]($($item.id)/bake.json) | $($item.hierarchyOrigin) |"
    }
}
if ($extra.Count) { $lines += '', 'Additional diagnostic only: [with registered external prefabs](supplemented/summary.json)' }
[IO.File]::WriteAllLines((Join-Path $Output 'report.md'), [string[]]$lines)
Write-Host "Compared $($results.Count) cases. Report: $Output/report.md"
exit $code
