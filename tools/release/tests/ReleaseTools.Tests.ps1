$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$releaseRoot = Split-Path -Parent $PSScriptRoot
$repoRoot = (Resolve-Path (Join-Path $releaseRoot '..\..')).Path
Import-Module (Join-Path $releaseRoot 'ReleaseTools.psm1') -Force
$testRoot = Join-Path ([IO.Path]::GetTempPath()) ("ChineseRailOS-release-tests-" + [guid]::NewGuid().ToString('N'))

function Assert-Equal($Expected, $Actual, [string] $Message) {
    if ($Expected -cne $Actual) { throw "$Message; expected '$Expected', got '$Actual'" }
}
function Assert-Contains([string[]] $Items, [string] $Pattern, [string] $Message) {
    if (-not ($Items -match $Pattern)) { throw $Message }
}
function Assert-Throws([scriptblock] $Action, [string] $Pattern, [string] $Message) {
    try { & $Action; throw $Message }
    catch {
        if ($_.Exception.Message -eq $Message) { throw }
        if ($_.Exception.Message -notmatch $Pattern) { throw "$Message; got: $($_.Exception.Message)" }
    }
}
function New-FakePe([string] $Path, [UInt16] $Machine) {
    $bytes = [byte[]]::new(512)
    $bytes[0] = 0x4d; $bytes[1] = 0x5a
    [BitConverter]::GetBytes([UInt32]128).CopyTo($bytes, 0x3c)
    $bytes[128] = 0x50; $bytes[129] = 0x45
    [BitConverter]::GetBytes($Machine).CopyTo($bytes, 132)
    [IO.File]::WriteAllBytes($Path, $bytes)
}
function New-FakePeWithImport([string] $Path) {
    $bytes = [byte[]]::new(1024)
    $bytes[0] = 0x4d; $bytes[1] = 0x5a
    [BitConverter]::GetBytes([UInt32]128).CopyTo($bytes, 0x3c)
    $bytes[128] = 0x50; $bytes[129] = 0x45
    [BitConverter]::GetBytes([UInt16]0x014c).CopyTo($bytes, 132)
    [BitConverter]::GetBytes([UInt16]1).CopyTo($bytes, 134)
    [BitConverter]::GetBytes([UInt16]224).CopyTo($bytes, 148)
    $optional = 152
    [BitConverter]::GetBytes([UInt16]0x10b).CopyTo($bytes, $optional)
    [BitConverter]::GetBytes([UInt32]0x00400000).CopyTo($bytes, $optional + 28)
    [BitConverter]::GetBytes([UInt32]16).CopyTo($bytes, $optional + 92)
    [BitConverter]::GetBytes([UInt32]0x1000).CopyTo($bytes, $optional + 104)
    [BitConverter]::GetBytes([UInt32]40).CopyTo($bytes, $optional + 108)
    $section = $optional + 224
    [Text.Encoding]::ASCII.GetBytes('.rdata').CopyTo($bytes, $section)
    [BitConverter]::GetBytes([UInt32]0x200).CopyTo($bytes, $section + 8)
    [BitConverter]::GetBytes([UInt32]0x1000).CopyTo($bytes, $section + 12)
    [BitConverter]::GetBytes([UInt32]0x200).CopyTo($bytes, $section + 16)
    [BitConverter]::GetBytes([UInt32]0x200).CopyTo($bytes, $section + 20)
    [BitConverter]::GetBytes([UInt32]1).CopyTo($bytes, 0x200)
    [BitConverter]::GetBytes([UInt32]0x1050).CopyTo($bytes, 0x20c)
    [BitConverter]::GetBytes([UInt32]0x1060).CopyTo($bytes, 0x210)
    [Text.Encoding]::ASCII.GetBytes("rtl290.bpl`0").CopyTo($bytes, 0x250)
    [IO.File]::WriteAllBytes($Path, $bytes)
}

try {
    New-Item -ItemType Directory -Path $testRoot | Out-Null
    $pe32 = Join-Path $testRoot 'x86.exe'; New-FakePe $pe32 0x014c
    $pe64 = Join-Path $testRoot 'x64.exe'; New-FakePe $pe64 0x8664
    Assert-Equal 'Win32' (Get-PeArchitecture $pe32) 'x86 PE detection failed'
    Assert-Equal 'Win64' (Get-PeArchitecture $pe64) 'x64 PE detection failed'

    $peImport = Join-Path $testRoot 'imports.exe'; New-FakePeWithImport $peImport
    $parsedImports = @(Get-PeImportedModules $peImport)
    Assert-Equal 1 $parsedImports.Count 'PE import parser returned the wrong module count'
    Assert-Equal 'rtl290.bpl' $parsedImports[0] 'PE import parser returned the wrong module'

    $imports = @(ConvertFrom-TDumpImports @(
        "IMPORT:       rtl290.bpl='System::initialization()'",
        "IMPORT:       KERNEL32.dll='CreateFileW'",
        "IMPORT:       rtl290.bpl='System::Finalization()'"
    ))
    Assert-Equal 2 $imports.Count 'tdump imports were not deduplicated'
    Assert-Contains $imports '^rtl290\.bpl$' 'tdump parser missed rtl290.bpl'

    $package = Join-Path $testRoot 'package'
    New-Item -ItemType Directory -Path (Join-Path $package 'Locales') -Force | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $package 'Docs') -Force | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $package 'tests\localization') -Force | Out-Null
    Copy-Item $pe64 (Join-Path $package 'ChineseRailOS.exe')
    Copy-Item (Join-Path $repoRoot 'LICENSE') $package
    foreach ($name in @(
        'BUILDING_CHINESE_COMMUNITY_EDITION.md','ACCEPTANCE_TEST_PLAN_ZH_CN.md',
        'BUG_REPORT_TEMPLATE_ZH_CN.md','QUICK_START_ZH_CN.md','LOCALIZATION.md',
        'VOICE_SERVICE.md','THIRD_PARTY_NOTICES.md'
    )) {
        $source = Join-Path $repoRoot "Docs\$name"
        if (Test-Path -LiteralPath $source) { Copy-Item $source (Join-Path $package "Docs\$name") }
        else { Set-Content -LiteralPath (Join-Path $package "Docs\$name") -Value '# test' }
    }
    Copy-Item (Join-Path $releaseRoot 'Validate-PackagedLocales.ps1') `
        (Join-Path $package 'tests\localization\Validate-Locales.ps1')
    $locale = '{"test.caption":"Test"}'
    [IO.File]::WriteAllText((Join-Path $package 'Locales\en-GB.json'), $locale, [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText((Join-Path $package 'Locales\zh-CN.json'), '{"test.caption":"测试"}', [Text.UTF8Encoding]::new($false))
    Set-Content (Join-Path $package 'SOURCE.txt') 'test source'
    Set-Content (Join-Path $package 'VERSION.json') '{"architecture":"Win64"}'
    Set-Content (Join-Path $package 'RUNTIME-DEPENDENCIES.json') `
        '{"bdsVersion":"23.0","architecture":"Win64","runtimeFiles":[],"externalSystemModules":[]}'
    Write-Sha256Manifest $package
    Assert-ReleasePackage $package
    Set-Content (Join-Path $package 'SOURCE.txt') 'tampered'
    Assert-Throws { Assert-ReleasePackage $package } 'SHA256 mismatch' 'tampered package was accepted'
    Set-Content (Join-Path $package 'SOURCE.txt') 'test source'
    Write-Sha256Manifest $package

    Set-Content (Join-Path $package 'forbidden.rly') 'map'
    $violations = @(Get-ReleaseBoundaryViolations -Path $package `
        -RuntimeManifestPath (Join-Path $package 'RUNTIME-DEPENDENCIES.json'))
    Assert-Contains $violations 'map/timetable artifact' 'map artifact gate did not fail'
    Remove-Item -LiteralPath (Join-Path $package 'forbidden.rly')

    Set-Content (Join-Path $package 'voice.wav') 'audio'
    $violations = @(Get-ReleaseBoundaryViolations -Path $package `
        -RuntimeManifestPath (Join-Path $package 'RUNTIME-DEPENDENCIES.json'))
    Assert-Contains $violations 'unlicensed audio' 'unlicensed audio gate did not fail'
    Set-Content (Join-Path $package 'voice.wav.license.json') '{}'
    $violations = @(Get-ReleaseBoundaryViolations -Path $package `
        -RuntimeManifestPath (Join-Path $package 'RUNTIME-DEPENDENCIES.json'))
    Assert-Contains $violations 'audio license' 'invalid audio license metadata was accepted'
    Remove-Item -LiteralPath (Join-Path $package 'voice.wav')
    Remove-Item -LiteralPath (Join-Path $package 'voice.wav.license.json')

    Set-Content (Join-Path $package 'ide-copy.dll') 'dll'
    $violations = @(Get-ReleaseBoundaryViolations -Path $package `
        -RuntimeManifestPath (Join-Path $package 'RUNTIME-DEPENDENCIES.json'))
    Assert-Contains $violations 'DLL/BPL absent' 'undeclared DLL gate did not fail'
    Remove-Item -LiteralPath (Join-Path $package 'ide-copy.dll')

    $workshopFiles = @('steamapps/workshop/content/1124180/map.json')
    $violations = @(Get-ReleaseBoundaryViolations -Path $package -RelativeFiles $workshopFiles)
    Assert-Contains $violations 'Workshop content path' 'Workshop path gate did not fail'

    $zipOne = Join-Path $testRoot 'one.zip'; $zipTwo = Join-Path $testRoot 'two.zip'
    $fixed = [DateTimeOffset]::new(2026,1,2,3,4,6,[TimeSpan]::Zero)
    New-DeterministicZip -PackageDirectory $package -DestinationPath $zipOne -Timestamp $fixed
    New-DeterministicZip -PackageDirectory $package -DestinationPath $zipTwo -Timestamp $fixed
    Assert-Equal (Get-Sha256 $zipOne) (Get-Sha256 $zipTwo) 'deterministic ZIP hashes differ'
    Write-Output 'Release tooling offline tests passed.'
}
finally {
    if (Test-Path -LiteralPath $testRoot) {
        $resolved = (Resolve-Path -LiteralPath $testRoot).Path
        $temp = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path.TrimEnd('\')
        if ($resolved.StartsWith($temp + '\', [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
