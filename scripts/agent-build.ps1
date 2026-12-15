function Invoke-AgentBuildNative {
    param([string]$File, [string[]]$CommandArguments)
    # Windows PowerShell treats redirected native stderr as non-terminating errors.
    $ErrorActionPreference = 'Continue'
    $PSNativeCommandUseErrorActionPreference = $false
    $global:LASTEXITCODE = $null
    # The pipeline also waits for the Windows GUI executable in PowerShell 5.1.
    & $File @CommandArguments | Write-Output
    if ($null -eq $global:LASTEXITCODE) { throw "Could not start $File." }
}

function Get-AgentBuildDirectory {
    param(
        [Parameter(Mandatory)][string]$RepoRoot,
        [Parameter(Mandatory)][ValidateSet('ResoPon', 'PrefabInputSmoke', 'PrefabSceneSmoke', 'ExpressionSmoke')][string]$Project
    )
    # Git emits unquoted paths as UTF-8, including on legacy Windows consoles.
    $encoding = [Console]::OutputEncoding
    try {
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
        $location = @(Invoke-AgentBuildNative git @('-C', $RepoRoot, 'rev-parse', '--is-inside-work-tree', '--show-prefix'))
        if ($LASTEXITCODE -ne 0 -or $location[0] -ne 'true' -or $location[1]) {
            throw "Expected a Git worktree root at $RepoRoot."
        }
        $trees = @(Invoke-AgentBuildNative git @('-C', $RepoRoot, '-c', 'core.quotepath=false', 'worktree', 'list', '--porcelain'))
    } finally {
        [Console]::OutputEncoding = $encoding
    }
    if ($LASTEXITCODE -ne 0 -or !$trees -or !$trees[0].StartsWith('worktree ')) {
        throw "Cannot locate the main Git worktree for $RepoRoot."
    }
    $main = [IO.Path]::GetFullPath($trees[0].Substring(9))
    if ($Project -eq 'ResoPon') { return Join-Path $main '.tmp_verify/test-build' }
    return Join-Path $main ".tmp_verify/smoke-build/$Project"
}

function Get-AgentLibraryHashes {
    param([string]$Directory)
    $hashes = [ordered]@{}
    foreach ($name in 'ResoPon.Core.dll', 'ResoPon.Contracts.dll') {
        $path = Join-Path $Directory $name
        if ([IO.File]::Exists($path)) { $hashes[$name] = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
    }
    return $hashes
}

function Open-AgentBuild {
    param(
        [Parameter(Mandatory)][string]$RepoRoot,
        [Parameter(Mandatory)][ValidateSet('ResoPon', 'PrefabInputSmoke', 'PrefabSceneSmoke', 'ExpressionSmoke')][string]$Project,
        [switch]$SkipBuild,
        [scriptblock]$RunBuild
    )
    $ErrorActionPreference = 'Stop'
    $repo = (Get-Item -LiteralPath $RepoRoot).FullName
    $dir = Get-AgentBuildDirectory $repo $Project
    $exe = Join-Path $dir "$Project.exe"
    $dll = Join-Path $dir "$Project.dll"
    $stamp = Join-Path $dir '.agent-build.json'
    $head = Invoke-AgentBuildNative git @('-C', $repo, 'rev-parse', 'HEAD')
    if ($LASTEXITCODE -ne 0) { throw "Cannot identify the revision in $repo." }
    [IO.Directory]::CreateDirectory($dir) | Out-Null
    $share = if ($SkipBuild) { [IO.FileShare]::Read } else { [IO.FileShare]::None }
    $lock = [IO.File]::Open((Join-Path $dir 'test.lock'), 'OpenOrCreate', 'Read', $share)
    try {
        if ($SkipBuild) {
            $saved = if ([IO.File]::Exists($stamp)) { Get-Content -LiteralPath $stamp -Raw -Encoding UTF8 | ConvertFrom-Json }
            $libraries = Get-AgentLibraryHashes $dir
            if (!$saved -or $saved.repo -ne $repo -or $saved.head -ne $head -or ![IO.File]::Exists($exe) -or
                ($saved.libraries | ConvertTo-Json -Compress) -ne ($libraries | ConvertTo-Json -Compress) -or
                ![IO.File]::Exists($dll) -or $saved.sha256 -ne (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash) {
                throw "No successful $Project build for this worktree and revision. Run without -SkipBuild."
            }
        } else {
            [IO.File]::Delete($stamp)
            $source = if ($Project -eq 'ResoPon') { 'src/VrmToResonitePackage' } else { "tests/$Project" }
            # Rebuild with the previous MSBuild file list even after a worktree
            # switch. Each executable owns its project-reference intermediates.
            $artifacts = "$dir-artifacts"
            $buildArguments = @('build', (Join-Path $repo $source), '-c', 'Release', '--force', '--no-incremental',
                '--artifacts-path', $artifacts, '-o', $dir)
            if ($RunBuild) {
                & $RunBuild $buildArguments | Out-Host
            } else {
                Invoke-AgentBuildNative dotnet $buildArguments | Out-Host
                if ($LASTEXITCODE -ne 0) { throw "Build of $Project failed (exit $LASTEXITCODE)." }
            }
            if (![IO.File]::Exists($exe)) { throw "Build did not produce $exe." }
            $hash = (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash
            $libraries = Get-AgentLibraryHashes $dir
            @{repo=$repo; head=$head; sha256=$hash; libraries=$libraries} | ConvertTo-Json | Set-Content -LiteralPath $stamp -Encoding UTF8
        }
        return [pscustomobject]@{Directory=$dir; Exe=$exe; Lock=$lock; LibraryHashes=$libraries}
    } catch {
        $lock.Dispose()
        throw
    }
}
