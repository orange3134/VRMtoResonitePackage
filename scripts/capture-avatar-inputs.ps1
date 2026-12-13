[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string[]]$Projects,
    [string]$VrmProject,
    [Parameter(Mandatory)] [string]$Output,
    [string]$Unity = 'C:\Program Files\Unity\Hub\Editor\2022.3.22f1\Editor\Unity.exe',
    [string[]]$CaseId,
    [string]$Registry
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/..").Path
function Read-JsonFile($path) { Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json }
function Get-CaseHash($path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Save-Manifest($path, $entries) {
    $json = @{cases = @($entries)} | ConvertTo-Json -Depth 8
    [IO.File]::WriteAllText($path, $json)
}

if (!$Registry) { $Registry = "$repo/.local/avatar-tests.json" }
$registryCases = (Read-JsonFile $Registry).cases
if ($CaseId) {
    foreach ($id in $CaseId) { if ($id -notin $registryCases.id) { throw "Unknown case $id" } }
    $registryCases = @($registryCases | Where-Object { $_.id -in $CaseId })
}
if (!@($registryCases).Count) { throw 'Empty registry' }
$projectsByPath = [ordered]@{}
foreach ($path in @($Projects) + @($VrmProject)) {
    if (!$path) { continue }
    $root = (Resolve-Path -LiteralPath $path).Path
    if (!$root.StartsWith("$repo\.tmp_verify\", [StringComparison]::OrdinalIgnoreCase) -or
        !(Test-Path -LiteralPath "$root/ProjectSettings/ProjectVersion.txt")) { throw "Use a test project under .tmp_verify: $root" }
    $projectsByPath[$root] = @()
}
if ($VrmProject) { $VrmProject = (Resolve-Path -LiteralPath $VrmProject).Path }
if (Test-Path -LiteralPath $Output) { throw "Choose a fresh output directory: $Output" }
$Output = (New-Item -ItemType Directory -Path $Output).FullName
$rows = @()
$seen = @{}
foreach ($case in $registryCases) {
    $id = $case.id
    if ($id -notmatch '^[\w.-]+$' -or $id -in '.', '..' -or $seen[$id]) { throw "Invalid or duplicate case ID: $id" }
    $seen[$id] = $true
    $inputFile = $case.inputPath
    if (![IO.Path]::IsPathRooted($inputFile)) { $inputFile = Join-Path (Split-Path -Parent (Resolve-Path -LiteralPath $Registry).Path) $inputFile }
    $job = [ordered]@{id=$id; input=$inputFile; arguments=@($case.arguments); output="$Output\$id"}
    try {
        $job.inputHash = Get-CaseHash $inputFile
        if ($case.inputPath -like '*.vrm') {
            if (!$VrmProject) { throw 'No UniVRM project' }
            $job.path = $inputFile
            $job.sha256 = $job.inputHash
            $job.project = $VrmProject
        } else {
            $collection = $case.unityResolvedCollection
            $selection = Read-JsonFile $collection.resultPath
            $source = @((Read-JsonFile $collection.coveragePath).cases | Where-Object id -eq $id)
            if ($source.Count -ne 1 -or $source[0].inputSha256 -ne $job.inputHash -or
                ($source[0].conversionArguments -join "\0") -cne ($case.arguments -join "\0") -or
                $selection.id -ne $id -or $selection.status -ne 'captured' -or
                $selection.prefabGuid -ne $source[0].prefabGuid -or $selection.prefabChildId) {
                throw 'Registered input or selection has changed or is not a root'
            }
            $job.path = $selection.prefabPath
            $job.sha256 = $selection.inputSha256
            $job.guid = $selection.prefabGuid
            $job.sceneRoot = $selection.sceneRootPath
            foreach ($root in $projectsByPath.Keys) {
                $asset = Join-Path $root $job.path
                if ($root -ne $VrmProject -and [IO.File]::Exists($asset) -and (Get-CaseHash $asset) -eq $job.sha256) {
                    $job.project = $root
                    break
                }
            }
            if (!$job.project) { throw "No matching imported asset: $($job.path)" }
        }
        $projectsByPath[$job.project] += $job
    } catch { $job.error = $_.Exception.Message; Write-Warning "$id $($job.error)" }
    $rows += $job
}
Save-Manifest "$Output/jobs.json" $rows

$index = 0
foreach ($root in $projectsByPath.Keys) {
    $jobs = $projectsByPath[$root]
    if (!$jobs.Count) { continue }
    $index++
    $manifest = "$Output\project-$index.json"
    Save-Manifest $manifest $jobs
    $editor = "$root\Assets\Editor\ResoPonInputTest"
    [IO.Directory]::CreateDirectory($editor) | Out-Null
    foreach ($part in 'Avatar','Physics','Mesh','Material') {
        Copy-Item -LiteralPath "$repo/tools/unity/Editor/ResoPon$($part)Exporter.cs" -Destination $editor -Force
    }
    foreach ($name in 'AvatarInput','AvatarPhysics','AvatarMesh','AvatarMaterial') {
        Copy-Item -LiteralPath "$repo/src/ResoPon.Contracts/$name.cs" -Destination $editor -Force
    }
    $script = [IO.File]::ReadAllText("$repo/tools/unity/Tests/ResoPonInputBatch.cs")
    if ($root -eq $VrmProject) { $script = "#define RESOPON_UNIVRM0" + [Environment]::NewLine + $script }
    [IO.File]::WriteAllText("$editor/ResoPonInputBatch.cs", $script)
    Write-Host "Capturing $($jobs.Count) from $root"
    $log = "$Output\unity-$index.log"
    $proc = Start-Process -FilePath $Unity -WindowStyle Hidden -PassThru -Wait -ArgumentList @(
        '-batchmode','-projectPath',('"' + $root + '"'),'-executeMethod','ResoPonInputBatch.Run',
        '-resoponInputs',('"' + $manifest + '"'),'-logFile',('"' + $log + '"'))
    if ($proc.ExitCode) { Write-Warning "Unity exited $($proc.ExitCode). See $log" }
}
$missing = @($rows | Where-Object {
    !(Test-Path -LiteralPath "$($_.output)/capture.json") -or (Read-JsonFile "$($_.output)/capture.json").status -ne 'captured'
})
Write-Host "Captured $($rows.Count - $missing.Count) of $($rows.Count) in $Output"
if ($missing.Count) { throw "Capture incomplete: $($missing.id -join ', ')" }
