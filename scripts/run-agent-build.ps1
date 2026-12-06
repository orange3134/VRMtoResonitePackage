param(
    [ValidateSet('ResoPon', 'PrefabInputSmoke', 'PrefabSceneSmoke', 'ExpressionSmoke')]
    [string]$Project
)

$ErrorActionPreference = 'Stop'
$applicationArgs = $args
. (Join-Path $PSScriptRoot 'agent-build.ps1')

$build = $null
$oldNoPause = $env:RESOPON_NOPAUSE
$oldEncoding = [Console]::OutputEncoding
try {
    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    $env:RESOPON_NOPAUSE = '1'
    $build = Open-AgentBuild -RepoRoot (Split-Path -Parent $PSScriptRoot) -Project $Project
    Invoke-AgentBuildNative $build.Exe $applicationArgs
    $code = $LASTEXITCODE
} finally {
    if ($build) { $build.Lock.Dispose() }
    $env:RESOPON_NOPAUSE = $oldNoPause
    [Console]::OutputEncoding = $oldEncoding
}
exit $code
