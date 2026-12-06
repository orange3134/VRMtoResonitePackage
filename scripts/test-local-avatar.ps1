param(
    [string]$CaseId,
    [switch]$List,
    [ValidateSet('Convert', 'Dump')][string]$Mode = 'Convert',
    [switch]$SkipBuild,
    [string]$RegistryPath = (Join-Path $PSScriptRoot '../.local/avatar-tests.json')
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
if (!(Test-Path -LiteralPath $RegistryPath -PathType Leaf)) {
    throw "No local cases registered. See docs/local-avatar-tests.md: $RegistryPath"
}
$registry = Get-Content -LiteralPath $RegistryPath -Raw -Encoding UTF8 | ConvertFrom-Json
if ($registry.version -ne 1) { throw 'Unsupported local case registry version.' }
$registryDirectory = (Get-Item -LiteralPath $RegistryPath).DirectoryName
foreach ($entry in $registry.cases) {
    $entry.inputPath = [IO.Path]::GetFullPath([IO.Path]::Combine($registryDirectory, $entry.inputPath))
}
if ($List) {
    $registry.cases | Select-Object id, tags, inputPath, @{Name='Exists';Expression={
        Test-Path -LiteralPath $_.inputPath -PathType Leaf
    }} | Format-List
    exit 0
}
if ($CaseId -notmatch '^[a-z0-9][a-z0-9_-]*$') { throw 'Specify a valid -CaseId (or use -List).' }
$cases = @($registry.cases | Where-Object { $_.id -eq $CaseId })
if ($cases.Count -ne 1) { throw "Expected one registered case: $CaseId" }
$case = $cases[0]
if (!(Test-Path -LiteralPath $case.inputPath -PathType Leaf)) { throw "Input not found: $($case.inputPath)" }
$runId = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
$runDirectory = Join-Path $repoRoot ".tmp_verify/local-avatar-tests/$CaseId/$runId"
$latestDirectory = Join-Path $repoRoot '.local/avatar-test-results'
New-Item -ItemType Directory -Force -Path $runDirectory, $latestDirectory | Out-Null
$result = [ordered]@{
    caseId = $CaseId; mode = $Mode; startedUtc = [DateTime]::UtcNow.ToString('o')
    inputPath = $case.inputPath; inputSha256 = (Get-FileHash -LiteralPath $case.inputPath -Algorithm SHA256).Hash
    gitHead = $null; hasUncommittedChanges = $null; skippedBuild = [bool]$SkipBuild
    runDirectory = $runDirectory; commands = @(); status = 'running'; error = $null
}
function Invoke-Logged([string]$File, [string[]]$CommandArguments, [string]$LogName) {
    $logPath = Join-Path $runDirectory $LogName
    Write-Host "Running $LogName (log: $logPath)"
    # PowerShell 5.1 treats native stderr as ErrorRecord. Preserve it in the log
    # and use the native exit code to decide success.
    $savedPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        # A pipeline also makes Windows PowerShell wait for the GUI executable.
        & $File @CommandArguments 2>&1 | Out-File -LiteralPath $logPath
        $code = $LASTEXITCODE
    } finally { $ErrorActionPreference = $savedPreference }
    $result.commands += [ordered]@{ file = $File; arguments = $CommandArguments; log = $logPath; exitCode = $code }
    if ($code -ne 0) { throw "$LogName failed with exit code $code. See $logPath" }
}
$oldNoPause = $env:RESOPON_NOPAUSE
$buildDirectory = Join-Path $repoRoot '.tmp_verify/test-build'
$exe = Join-Path $buildDirectory 'ResoPon.exe'
$buildLock = $null
Push-Location $repoRoot
try {
    $result.gitHead = git rev-parse HEAD
    $result.hasUncommittedChanges = [bool](git status --porcelain --untracked-files=normal)
    $env:RESOPON_NOPAUSE = '1'
    # Keep the build used for conversion, hashing and inspection consistent.
    # Multiple runs may share an existing build when all specify -SkipBuild.
    New-Item -ItemType Directory -Force -Path $buildDirectory | Out-Null
    $share = if ($SkipBuild) { [IO.FileShare]::Read } else { [IO.FileShare]::None }
    $buildLock = [IO.File]::Open((Join-Path $buildDirectory 'test.lock'),
        [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::Read, $share)
    if (!$SkipBuild) {
        Invoke-Logged 'dotnet' @('build', 'src/VrmToResonitePackage', '-c', 'Release', '-o', $buildDirectory) 'build.log'
    }
    if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw "Build not found: $exe. Run without -SkipBuild first." }
    $dll = Join-Path $buildDirectory 'ResoPon.dll'
    $result.converterSha256 = (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash
    $extra = @($case.arguments | Where-Object { $null -ne $_ })
    if ($Mode -eq 'Dump') {
        $flag = if ([IO.Path]::GetExtension($case.inputPath) -eq '.vrm') { '--assimp-dump' } else { '--vrchat-dump' }
        Invoke-Logged $exe (@($flag, $case.inputPath) + $extra) 'dump.log'
    } else {
        $outputDirectory = Join-Path $runDirectory 'output'
        Invoke-Logged $exe (@($case.inputPath) + $extra + @('--output', $outputDirectory)) 'convert.log'
        $packages = @(Get-ChildItem -LiteralPath $outputDirectory -Filter '*.resonitepackage' -File)
        if ($packages.Count -ne 1) { throw "Expected one output package, found $($packages.Count)." }
        $result.outputPackage = $packages[0].FullName
        Invoke-Logged $exe @('--inspect', $packages[0].FullName) 'inspect.log'
    }
    $result.status = 'passed'
} catch {
    $result.status = 'failed'
    $result.error = $_.Exception.Message
    Write-Host $result.error
} finally {
    if ($buildLock) { $buildLock.Dispose() }
    $env:RESOPON_NOPAUSE = $oldNoPause
    Pop-Location
    $result.finishedUtc = [DateTime]::UtcNow.ToString('o')
    $json = $result | ConvertTo-Json -Depth 8
    $json | Set-Content -LiteralPath (Join-Path $runDirectory 'result.json') -Encoding UTF8
    $json | Set-Content -LiteralPath (Join-Path $latestDirectory "$CaseId.$Mode.json") -Encoding UTF8
    Write-Host "Result: $($result.status) - $runDirectory"
}
if ($result.status -ne 'passed') { exit 1 }
