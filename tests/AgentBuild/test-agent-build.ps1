$ErrorActionPreference = 'Stop'
$repo = (Get-Item -LiteralPath "$PSScriptRoot/../..").FullName
. (Join-Path $repo 'scripts/agent-build.ps1')

function Invoke-FixtureGit {
    & git @args
    if ($LASTEXITCODE -ne 0) { throw "Fixture git command failed: $args" }
}

function Assert-RejectedBuild {
    param([string]$Root, [switch]$SkipBuild)
    try {
        $unexpected = Open-AgentBuild -RepoRoot $Root -Project PrefabInputSmoke -SkipBuild:$SkipBuild
    } catch {
        if ($SkipBuild -and $_.Exception.Message -like '*Run without -SkipBuild*') { return }
        if (!$SkipBuild -and $_.Exception.GetBaseException() -is [IO.IOException]) { return }
        throw
    }
    $unexpected.Lock.Dispose()
    throw "Unexpectedly acquired build for $Root (SkipBuild=$SkipBuild)."
}

function Assert-FixtureOutput {
    param($Build, [string]$Expected)
    $actual = & dotnet (Join-Path $Build.Directory 'PrefabInputSmoke.dll')
    if ($LASTEXITCODE -ne 0 -or $actual -cne $Expected) { throw "Expected '$Expected', got '$actual'." }
    $copied = Get-Content -LiteralPath (Join-Path $Build.Directory 'marker.txt')
    if ($copied -cne $Expected) { throw "Expected copied content '$Expected', got '$copied'." }
}

$tempRoot = [IO.Path]::GetFullPath((Join-Path $repo '.tmp_verify'))
$fixture = Join-Path $tempRoot ('ab-' + [IO.Path]::GetRandomFileName())
$main = Join-Path $fixture ('main tree ' + [char]0x3042)
$linked = Join-Path $fixture 'linked'
$project = 'tests/PrefabInputSmoke'
$sourceDir = [IO.Directory]::CreateDirectory((Join-Path $main $project)).FullName
Write-Host "Agent build fixture: $fixture"
Set-Content -LiteralPath (Join-Path $main 'NuGet.Config') -Encoding ASCII -Value '<configuration><packageSources><clear /></packageSources></configuration>'
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net11.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
  <ItemGroup><None Update="marker.txt" CopyToOutputDirectory="PreserveNewest" /></ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $sourceDir 'PrefabInputSmoke.csproj') -Encoding ASCII
Set-Content -LiteralPath (Join-Path $sourceDir 'Program.cs') -Encoding ASCII -Value 'System.Console.WriteLine("first");'
Set-Content -LiteralPath (Join-Path $sourceDir 'marker.txt') -Encoding ASCII -Value 'first'
Invoke-FixtureGit -C $main init --quiet
Invoke-FixtureGit -C $main config core.autocrlf false
Invoke-FixtureGit -C $main add -- .
Invoke-FixtureGit -C $main -c user.name=Fixture -c user.email=fixture@example.invalid -c commit.gpgsign=false commit --quiet -m fixture
Invoke-FixtureGit -C $main worktree add --quiet --detach $linked HEAD

$encoding = [Console]::OutputEncoding
try {
    [Console]::OutputEncoding = [Text.Encoding]::GetEncoding(932)
    foreach ($name in 'ResoPon', 'PrefabInputSmoke', 'PrefabSceneSmoke', 'ExpressionSmoke') {
        $subpath = if ($name -eq 'ResoPon') { '.tmp_verify/test-build' } else { ".tmp_verify/smoke-build/$name" }
        $expected = [IO.Path]::GetFullPath((Join-Path $main $subpath))
        foreach ($tree in $main, $linked) {
            $actual = Get-AgentBuildDirectory -RepoRoot $tree -Project $name
            if ([IO.Path]::GetFullPath($actual) -ne $expected) { throw "Expected $expected, got $actual." }
        }
    }
} finally {
    [Console]::OutputEncoding = $encoding
}

$unpacked = [IO.Directory]::CreateDirectory((Join-Path $main '.tmp_verify/source-zip')).FullName
Copy-Item -LiteralPath (Join-Path $main 'tests') -Destination $unpacked -Recurse
try {
    $unexpected = Open-AgentBuild -RepoRoot $unpacked -Project PrefabInputSmoke
    $unexpected.Lock.Dispose()
    throw 'Accepted an unpacked source directory inside another checkout.'
} catch {
    if ($_.Exception.Message -notlike '*Git worktree root*') { throw }
}
if (Test-Path -LiteralPath (Join-Path $main '.tmp_verify/smoke-build')) {
    throw 'The unpacked source directory wrote to the parent checkout build directory.'
}

$first = Open-AgentBuild -RepoRoot $main -Project PrefabInputSmoke
try {
    Assert-FixtureOutput $first 'first'
    Assert-RejectedBuild -Root $linked
} finally {
    $first.Lock.Dispose()
}
Assert-RejectedBuild -Root $linked -SkipBuild

$linkedSource = Join-Path $linked $project
Set-Content -LiteralPath (Join-Path $linkedSource 'Program.cs') -Encoding ASCII -Value 'System.Console.WriteLine("second");'
Set-Content -LiteralPath (Join-Path $linkedSource 'marker.txt') -Encoding ASCII -Value 'second'
foreach ($file in 'Program.cs', 'marker.txt') {
    [IO.File]::SetLastWriteTimeUtc((Join-Path $linkedSource $file), [datetime]'2001-01-01')
}
$second = Open-AgentBuild -RepoRoot $linked -Project PrefabInputSmoke
try {
    if ($second.Exe -ne $first.Exe) { throw "The executable path changed to $($second.Exe)." }
    Assert-FixtureOutput $second 'second'
} finally {
    $second.Lock.Dispose()
}
Assert-RejectedBuild -Root $main -SkipBuild
$reused = Open-AgentBuild -RepoRoot $linked -Project PrefabInputSmoke -SkipBuild
try {
    Assert-FixtureOutput $reused 'second'
    Assert-RejectedBuild -Root $main
} finally {
    $reused.Lock.Dispose()
}
Invoke-FixtureGit -C $linked -c user.name=Fixture -c user.email=fixture@example.invalid -c commit.gpgsign=false commit --quiet -am changed
Assert-RejectedBuild -Root $linked -SkipBuild

$fixtureScripts = [IO.Directory]::CreateDirectory((Join-Path $linked 'scripts')).FullName
foreach ($script in 'run-agent-build.ps1', 'agent-build.ps1') {
    Copy-Item -LiteralPath (Join-Path $repo "scripts/$script") -Destination $fixtureScripts
}
$app = [IO.Directory]::CreateDirectory((Join-Path $linked 'src/VrmToResonitePackage')).FullName
Copy-Item -LiteralPath (Join-Path $linkedSource 'PrefabInputSmoke.csproj') -Destination (Join-Path $app 'ResoPon.csproj')
Set-Content -LiteralPath (Join-Path $app 'Program.cs') -Encoding ASCII -Value @'
System.Console.OutputEncoding = System.Text.Encoding.UTF8;
System.Console.WriteLine("\u3042" + args[0]);
System.Console.Error.WriteLine("fixture stderr");
return int.Parse(args[1]);
'@
try {
    [Console]::OutputEncoding = [Text.Encoding]::GetEncoding(932)
    foreach ($expectedCode in 0, 2) {
        $output = @(& (Join-Path $fixtureScripts 'run-agent-build.ps1') ResoPon --example $expectedCode 2>&1)
        $code = $LASTEXITCODE
        $stdout = @($output | Where-Object { $_ -is [string] })
        $stderr = @($output | Where-Object { $_ -is [Management.Automation.ErrorRecord] })
        if ($code -ne $expectedCode -or $stdout.Count -ne 1 -or $stdout[0] -cne ([char]0x3042 + '--example') -or
            $stderr.Count -ne 1 -or $stderr[0].ToString() -cne 'fixture stderr') {
            throw "Expected exit $expectedCode and both output streams, got exit $code and '$output'."
        }
        if ([Console]::OutputEncoding.CodePage -ne 932) { throw 'Launcher changed the caller code page.' }
    }
} finally {
    [Console]::OutputEncoding = $encoding
}

$missing = Join-Path $fixture 'missing.exe'
$rejected = $false
try { $null = Invoke-AgentBuildNative $missing @() 2>&1 }
catch { $rejected = $_.Exception.Message.Contains($missing) }
if (!$rejected) { throw 'Expected a launch failure for the missing executable.' }

$finished = (Get-Item -LiteralPath $fixture).FullName
if ([IO.Path]::GetDirectoryName($finished) -ne $tempRoot) { throw "Unexpected fixture path: $finished" }
Remove-Item -LiteralPath $finished -Recurse -Force
Write-Host 'Agent build worktree checks passed.'
