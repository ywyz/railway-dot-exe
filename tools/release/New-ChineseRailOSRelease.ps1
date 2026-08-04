[CmdletBinding()]
param(
    [string] $RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,
    [Parameter(Mandatory)][ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+(?:[-+][0-9A-Za-z.-]+)?$')]
    [string] $Version,
    [ValidateSet('Win32','Win64')][string[]] $Architecture = @('Win32','Win64'),
    [ValidateSet('Debug','Release')][string] $Configuration = 'Release',
    [string] $Win32Executable,
    [string] $Win64Executable,
    [string] $BdsRoot = 'C:\Program Files (x86)\Embarcadero\Studio\23.0',
    [string] $OutputDirectory = (Join-Path ([IO.Path]::GetTempPath()) 'ChineseRailOS-release'),
    [switch] $SkipChecks
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'ReleaseTools.psm1') -Force
$repositoryPath = [IO.Path]::GetFullPath($RepoRoot).TrimEnd('\')
$releaseOutputPath = [IO.Path]::GetFullPath($OutputDirectory).TrimEnd('\')
if ($releaseOutputPath.Equals($repositoryPath, [StringComparison]::OrdinalIgnoreCase) -or
    $releaseOutputPath.StartsWith($repositoryPath + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Application release output must remain outside the Git working tree.'
}
$OutputDirectory = $releaseOutputPath

function Invoke-Checked([string] $Label, [scriptblock] $Command) {
    Write-Host "==> $Label"
    $global:LASTEXITCODE = 0
    & $Command | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$Label failed with exit code $LASTEXITCODE" }
}

function Invoke-RailOsBuild([string] $Arch) {
    $rsvars = Join-Path $BdsRoot 'bin\rsvars.bat'
    if (-not (Test-Path -LiteralPath $rsvars)) { throw "rsvars.bat not found: $rsvars" }
    $project = Join-Path $RepoRoot 'railway.cbproj'
    # Do not name this variable $command: Invoke-Checked has a scriptblock
    # parameter with that name and PowerShell's dynamic scoping would shadow
    # the command line inside the nested scriptblock.
    $buildCommand = "call `"$rsvars`" && MSBuild `"$project`" /t:Build /p:Config=$Configuration /p:Platform=$Arch /v:minimal"
    Push-Location $RepoRoot
    # PowerShell 7's native-argument passing can reinterpret a quoted command
    # string when cmd.exe is resolved by name.  Invoke the operating system's
    # configured command processor explicitly so paths containing parentheses
    # (the normal BDS installation path) reach CALL/MSBuild unchanged.
    try { Invoke-Checked "C++Builder $Arch $Configuration build" { & $env:ComSpec /d /s /c $buildCommand } }
    finally { Pop-Location }
    $built = Join-Path $RepoRoot 'railway.exe'
    if (-not (Test-Path -LiteralPath $built -PathType Leaf)) { throw "Build did not produce $built" }
    $built
}

if (-not $SkipChecks) {
    Invoke-Checked 'locale validation' {
        & (Join-Path $RepoRoot 'tests\localization\Validate-Locales.ps1')
    }
    Invoke-Checked 'standalone packaged-locale validation' {
        & (Join-Path $PSScriptRoot 'Validate-PackagedLocales.ps1') -Locales (Join-Path $RepoRoot 'Locales')
    }
    Invoke-Checked 'localization-audit tooling tests' {
        & (Join-Path $RepoRoot 'tests\localization\LocalizationAudit.Tests.ps1')
    }
    Invoke-Checked 'voice contract validation' {
        & (Join-Path $RepoRoot 'tests\VoiceServiceContract.Tests.ps1')
    }
    Invoke-Checked 'voice-pack validation tooling tests' {
        & (Join-Path $RepoRoot 'tests\VoicePack.Tests.ps1')
    }
    Invoke-Checked 'converter build' {
        dotnet build (Join-Path $RepoRoot 'tools\RailRouteConverter\RailRouteConverter.sln') --configuration Release
    }
    Invoke-Checked 'converter tests' {
        dotnet run --project (Join-Path $RepoRoot 'tools\RailRouteConverter\tests\RailRouteConverter.Tests') --configuration Release
    }
    Invoke-Checked 'tracked-content release boundary' {
        & (Join-Path $PSScriptRoot 'Test-ReleaseBoundary.ps1') -Path $RepoRoot -TrackedRepository
    }
    Invoke-Checked 'release tooling offline tests' {
        & (Join-Path $PSScriptRoot 'tests\ReleaseTools.Tests.ps1')
    }
    Invoke-Checked 'upstream-scope tooling tests' {
        & (Join-Path $RepoRoot 'tests\upstream\Test-UpstreamLocalizationScope.Tests.ps1')
    }
}

$commit = (git -C $RepoRoot rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Unable to determine git commit.' }
$sourceUrl = (git -C $RepoRoot remote get-url origin).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Unable to determine source repository URL.' }
$commitEpoch = [Int64](git -C $RepoRoot show -s --format=%ct HEAD).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Unable to determine git commit timestamp.' }
$sourceTimestamp = [DateTimeOffset]::FromUnixTimeSeconds($commitEpoch)
$tdump = Join-Path $BdsRoot 'bin\tdump.exe'
$outputs = [Collections.Generic.List[object]]::new()

foreach ($arch in $Architecture) {
    $provided = if ($arch -eq 'Win32') { $Win32Executable } else { $Win64Executable }
    $exe = if ([string]::IsNullOrWhiteSpace($provided)) { Invoke-RailOsBuild $arch } else {
        (Resolve-Path -LiteralPath $provided).Path
    }
    $detected = Get-PeArchitecture $exe
    if ($detected -ne $arch) { throw "$exe is $detected, not requested $arch" }

    $redist = Join-Path $BdsRoot "Redist\$($arch.ToLowerInvariant())"
    if (-not (Test-Path -LiteralPath $redist -PathType Container)) { throw "Redist directory not found: $redist" }
    $dependencies = Resolve-RedistDependencies -Executable $exe -RedistDirectory $redist -TdumpPath $tdump
    $packageName = "ChineseRailOS-$Version-$arch"
    $package = Join-Path $OutputDirectory $packageName
    if (Test-Path -LiteralPath $package) { Remove-Item -LiteralPath $package -Recurse -Force }
    New-Item -ItemType Directory -Path $package | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $package 'Docs') | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $package 'tests\localization') -Force | Out-Null

    Copy-Item -LiteralPath $exe -Destination (Join-Path $package 'ChineseRailOS.exe')
    Copy-Item -LiteralPath (Join-Path $RepoRoot 'Locales') -Destination $package -Recurse
    Copy-Item -LiteralPath (Join-Path $RepoRoot 'LICENSE') -Destination $package
    foreach ($doc in @(
        'BUILDING_CHINESE_COMMUNITY_EDITION.md','ACCEPTANCE_TEST_PLAN_ZH_CN.md',
        'BUG_REPORT_TEMPLATE_ZH_CN.md','QUICK_START_ZH_CN.md','LOCALIZATION.md',
        'VOICE_SERVICE.md','ONLINE_TTS_PLUGIN.md','IMPLEMENTATION_STATUS.md',
        'THIRD_PARTY_NOTICES.md','WINDOWS_SERVER_TEST_ZH_CN.md'
    )) {
        Copy-Item -LiteralPath (Join-Path $RepoRoot "Docs\$doc") -Destination (Join-Path $package "Docs\$doc")
    }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Validate-PackagedLocales.ps1') `
        -Destination (Join-Path $package 'tests\localization\Validate-Locales.ps1')

    $runtimeItems = [Collections.Generic.List[object]]::new()
    foreach ($runtime in @($dependencies.RuntimeFiles)) {
        $destination = Join-Path $package $runtime.Name
        Copy-Item -LiteralPath $runtime.FullName -Destination $destination
        $runtimeItems.Add([ordered]@{
            name = $runtime.Name
            sha256 = Get-Sha256 $destination
            redistRelativePath = [IO.Path]::GetRelativePath($redist, $runtime.FullName).Replace('\','/')
        })
    }
    $runtimeManifest = [ordered]@{
        schemaVersion = 1
        bdsVersion = '23.0'
        architecture = $arch
        generatedBy = 'tools/release/New-ChineseRailOSRelease.ps1'
        runtimeFiles = @($runtimeItems)
        externalSystemModules = @($dependencies.ExternalSystemModules)
    }
    $runtimeManifest | ConvertTo-Json -Depth 5 |
        Set-Content -LiteralPath (Join-Path $package 'RUNTIME-DEPENDENCIES.json') -Encoding utf8NoBOM

    [ordered]@{
        product = 'ChineseRailOS'
        version = $Version
        commit = $commit
        architecture = $arch
        configuration = $Configuration
        sourceCommitTimeUtc = $sourceTimestamp.UtcDateTime.ToString('o')
        executableSha256 = Get-Sha256 (Join-Path $package 'ChineseRailOS.exe')
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $package 'VERSION.json') -Encoding utf8NoBOM

    $sourceText = @"
ChineseRailOS corresponding source
Repository: $sourceUrl
Commit: $commit
License: GPL-3.0-only (see LICENSE)

The locale files are accompanied by their validator source at
tests/localization/Validate-Locales.ps1. No Workshop map, derived map,
commercial translation, or recorded voice is included in this package.
"@
    [IO.File]::WriteAllText((Join-Path $package 'SOURCE.txt'), $sourceText, [Text.UTF8Encoding]::new($false))
    Write-Sha256Manifest $package
    Assert-ReleasePackage $package

    $zip = Join-Path $OutputDirectory "$packageName.zip"
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
    New-DeterministicZip -PackageDirectory $package -DestinationPath $zip -Timestamp $sourceTimestamp
    $outputs.Add([pscustomobject]@{ Architecture=$arch; Package=$package; Zip=$zip; Sha256=(Get-Sha256 $zip) })
}

$outputs
