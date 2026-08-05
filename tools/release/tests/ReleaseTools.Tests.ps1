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
    $bytes = [byte[]]::new(1024)
    $bytes[0] = 0x4d; $bytes[1] = 0x5a
    [BitConverter]::GetBytes([UInt32]128).CopyTo($bytes, 0x3c)
    $bytes[128] = 0x50; $bytes[129] = 0x45
    [BitConverter]::GetBytes($Machine).CopyTo($bytes, 132)
    [BitConverter]::GetBytes([UInt16]1).CopyTo($bytes, 134)
    $optionalSize = if ($Machine -eq 0x8664) { 240 } else { 224 }
    [BitConverter]::GetBytes([UInt16]$optionalSize).CopyTo($bytes, 148)
    $optional = 152
    $magic = if ($Machine -eq 0x8664) { [UInt16]0x20b } else { [UInt16]0x10b }
    [BitConverter]::GetBytes($magic).CopyTo($bytes, $optional)
    $directoryOffset = if ($Machine -eq 0x8664) { 112 } else { 96 }
    [BitConverter]::GetBytes([UInt32]16).CopyTo($bytes, $optional + $directoryOffset - 4)
    $section = $optional + $optionalSize
    [Text.Encoding]::ASCII.GetBytes('.rdata').CopyTo($bytes, $section)
    [BitConverter]::GetBytes([UInt32]0x200).CopyTo($bytes, $section + 8)
    [BitConverter]::GetBytes([UInt32]0x1000).CopyTo($bytes, $section + 12)
    [BitConverter]::GetBytes([UInt32]0x200).CopyTo($bytes, $section + 16)
    [BitConverter]::GetBytes([UInt32]0x200).CopyTo($bytes, $section + 20)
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
function New-FakeApplicationPackage(
    [string] $Parent, [string] $Version, [string] $Commit, [string] $Architecture,
    [string] $ExecutableSource, [DateTimeOffset] $Timestamp) {
    $packageName = "ChineseRailOS-$Version-$Architecture"
    $packageRoot = Join-Path $Parent $packageName
    New-Item -ItemType Directory -Path (Join-Path $packageRoot 'Locales') -Force | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $packageRoot 'Docs') -Force | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $packageRoot 'tests\localization') -Force | Out-Null
    Copy-Item $ExecutableSource (Join-Path $packageRoot 'ChineseRailOS.exe')
    Copy-Item (Join-Path $repoRoot 'LICENSE') $packageRoot
    foreach ($docName in @(
        'BUILDING_CHINESE_COMMUNITY_EDITION.md','ACCEPTANCE_TEST_PLAN_ZH_CN.md',
        'BUG_REPORT_TEMPLATE_ZH_CN.md','QUICK_START_ZH_CN.md','LOCALIZATION.md',
        'VOICE_SERVICE.md','THIRD_PARTY_NOTICES.md','WINDOWS_SERVER_TEST_ZH_CN.md'
    )) { Copy-Item (Join-Path $repoRoot "Docs\$docName") (Join-Path $packageRoot "Docs\$docName") }
    Copy-Item (Join-Path $releaseRoot 'Validate-PackagedLocales.ps1') `
        (Join-Path $packageRoot 'tests\localization\Validate-Locales.ps1')
    [IO.File]::WriteAllText((Join-Path $packageRoot 'Locales\en-GB.json'), '{"test.caption":"Test"}', [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText((Join-Path $packageRoot 'Locales\zh-CN.json'), '{"test.caption":"测试"}', [Text.UTF8Encoding]::new($false))
    Set-Content (Join-Path $packageRoot 'SOURCE.txt') 'offline test source'
    [ordered]@{ product='ChineseRailOS'; version=$Version; commit=$Commit; architecture=$Architecture } |
        ConvertTo-Json | Set-Content (Join-Path $packageRoot 'VERSION.json')
    [ordered]@{ bdsVersion='23.0'; architecture=$Architecture; runtimeFiles=@(); externalSystemModules=@() } |
        ConvertTo-Json | Set-Content (Join-Path $packageRoot 'RUNTIME-DEPENDENCIES.json')
    Write-Sha256Manifest $packageRoot
    Assert-ReleasePackage $packageRoot
    $zip = Join-Path $Parent "$packageName.zip"
    New-DeterministicZip -PackageDirectory $packageRoot -DestinationPath $zip -Timestamp $Timestamp
    $zip
}
function New-FakeConverterPackage(
    [string] $Parent, [string] $Version, [string] $Commit,
    [string] $ExecutableSource, [DateTimeOffset] $Timestamp) {
    $packageName = "ChineseRailOS-RailRouteConverter-$Version-win-x64"
    $packageRoot = Join-Path $Parent $packageName
    New-Item -ItemType Directory -Path $packageRoot | Out-Null
    Copy-Item $ExecutableSource (Join-Path $packageRoot 'RailRouteConverter.Cli.exe')
    foreach ($name in @('RailRouteConverter.Cli.dll','coreclr.dll','hostfxr.dll','hostpolicy.dll')) {
        Set-Content (Join-Path $packageRoot $name) "offline fixture $name"
    }
    Set-Content (Join-Path $packageRoot 'RailRouteConverter.Cli.deps.json') '{}'
    Set-Content (Join-Path $packageRoot 'RailRouteConverter.Cli.runtimeconfig.json') '{}'
    Copy-Item (Join-Path $repoRoot 'tools\RailRouteConverter\LICENSE') (Join-Path $packageRoot 'LICENSE')
    Copy-Item (Join-Path $repoRoot 'tools\RailRouteConverter\README.md') (Join-Path $packageRoot 'README.md')
    [ordered]@{
        product='ChineseRailOS RailRouteConverter'; version=$Version; commit=$Commit
        runtimeIdentifier='win-x64'; selfContained=$true
    } | ConvertTo-Json | Set-Content (Join-Path $packageRoot 'CONVERTER-VERSION.json')
    Write-Sha256Manifest $packageRoot
    Assert-RailRouteConverterPackage $packageRoot
    $zip = Join-Path $Parent "$packageName.zip"
    New-DeterministicZip -PackageDirectory $packageRoot -DestinationPath $zip -Timestamp $Timestamp
    $zip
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

    $redistFixture = Join-Path $testRoot 'redist-index'
    New-Item -ItemType Directory -Path (Join-Path $redistFixture 'nested') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $redistFixture 'vcl290.bpl') -Value 'same runtime'
    Set-Content -LiteralPath (Join-Path $redistFixture 'nested\vcl290.bpl') -Value 'same runtime'
    $redistIndex = New-RedistFileIndex $redistFixture
    $indexedRuntime = Find-UniqueRedistFile -RedistDirectory $redistFixture -Name 'VCL290.BPL' -Index $redistIndex
    Assert-Equal (Join-Path $redistFixture 'vcl290.bpl') $indexedRuntime.FullName `
        'indexed Redist lookup did not select the deterministic shortest path'
    Set-Content -LiteralPath (Join-Path $redistFixture 'late290.bpl') -Value 'late runtime'
    $lateRuntime = Find-UniqueRedistFile -RedistDirectory $redistFixture -Name 'late290.bpl' -Index $redistIndex
    Assert-Equal $null $lateRuntime 'indexed Redist lookup unexpectedly rescanned the directory'

    $package = Join-Path $testRoot 'package'
    New-Item -ItemType Directory -Path (Join-Path $package 'Locales') -Force | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $package 'Docs') -Force | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $package 'tests\localization') -Force | Out-Null
    Copy-Item $pe64 (Join-Path $package 'ChineseRailOS.exe')
    Copy-Item (Join-Path $repoRoot 'LICENSE') $package
    foreach ($name in @(
        'BUILDING_CHINESE_COMMUNITY_EDITION.md','ACCEPTANCE_TEST_PLAN_ZH_CN.md',
        'BUG_REPORT_TEMPLATE_ZH_CN.md','QUICK_START_ZH_CN.md','LOCALIZATION.md',
        'VOICE_SERVICE.md','THIRD_PARTY_NOTICES.md','WINDOWS_SERVER_TEST_ZH_CN.md'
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
    $runtimeGap = Join-Path $testRoot 'runtime-gap-package'
    Copy-Item -LiteralPath $package -Destination $runtimeGap -Recurse
    Copy-Item -LiteralPath $peImport -Destination (Join-Path $runtimeGap 'ChineseRailOS.exe') -Force
    Set-Content (Join-Path $runtimeGap 'VERSION.json') '{"architecture":"Win32"}'
    Set-Content (Join-Path $runtimeGap 'RUNTIME-DEPENDENCIES.json') `
        '{"bdsVersion":"23.0","architecture":"Win32","runtimeFiles":[],"externalSystemModules":[]}'
    Write-Sha256Manifest $runtimeGap
    Assert-Throws { Assert-ReleasePackage $runtimeGap } 'runtime is missing' 'missing imported BPL was accepted'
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

    $alphaVersion = '0.1.0-alpha.1'
    $alphaCommit = '0123456789abcdef0123456789abcdef01234567'
    $assets = Join-Path $testRoot 'alpha-assets'
    New-Item -ItemType Directory -Path $assets | Out-Null
    $null = New-FakeApplicationPackage $assets $alphaVersion $alphaCommit 'Win32' $pe32 $fixed
    $null = New-FakeApplicationPackage $assets $alphaVersion $alphaCommit 'Win64' $pe64 $fixed
    $null = New-FakeConverterPackage $assets $alphaVersion $alphaCommit $pe64 $fixed

    $mapSource = Join-Path $testRoot 'external-map-input'
    New-Item -ItemType Directory -Path $mapSource | Out-Null
    [IO.File]::WriteAllBytes((Join-Path $mapSource '授权测试.rly'), [Text.Encoding]::UTF8.GetBytes('synthetic authorized railway'))
    $mapHash = Get-Sha256 (Join-Path $mapSource '授权测试.rly')
    [ordered]@{
        schemaVersion=1; packId='authorized-test'; version=$alphaVersion; title='授权合成测试地图'
        copyright='Offline test authors'; license='CC0-1.0'; source='Synthetic offline fixture'
        permissionEvidence='Created by this offline test under CC0-1.0'; redistributionAllowed=$true
        sourceDateUtc=$fixed.ToString('o'); files=@([ordered]@{path='授权测试.rly';displayName='授权测试';sha256=$mapHash})
    } | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $mapSource 'map-pack.json') -Encoding utf8NoBOM
    $mapResult = & (Join-Path $releaseRoot 'New-ChineseRailOSMapPack.ps1') `
        -SourceDirectory $mapSource -Version $alphaVersion -OutputDirectory $assets -RepoRoot $repoRoot
    if (-not (Test-Path -LiteralPath $mapResult.Zip)) { throw 'External map pack was not created.' }
    Assert-Throws {
        & (Join-Path $releaseRoot 'New-ChineseRailOSMapPack.ps1') -SourceDirectory $mapSource `
            -ManifestName '..\map-pack.json' -Version $alphaVersion -OutputDirectory $assets -RepoRoot $repoRoot
    } 'must be a filename' 'map manifest path traversal was accepted'
    $badMapSource = Join-Path $testRoot 'external-map-bad-bytes'
    New-Item -ItemType Directory -Path $badMapSource | Out-Null
    Set-Content (Join-Path $badMapSource 'savedMap.bytes') 'forbidden workshop source'
    $badHash = Get-Sha256 (Join-Path $badMapSource 'savedMap.bytes')
    [ordered]@{
        schemaVersion=1; packId='bad-bytes'; version=$alphaVersion; title='Forbidden bytes'
        copyright='Offline test'; license='CC0-1.0'; source='Synthetic'
        permissionEvidence='Synthetic negative fixture'; redistributionAllowed=$true
        sourceDateUtc=$fixed.ToString('o'); files=@([ordered]@{path='savedMap.bytes';displayName='bad';sha256=$badHash})
    } | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $badMapSource 'map-pack.json') -Encoding utf8NoBOM
    Assert-Throws {
        & (Join-Path $releaseRoot 'New-ChineseRailOSMapPack.ps1') -SourceDirectory $badMapSource `
            -Version $alphaVersion -OutputDirectory $assets -RepoRoot $repoRoot
    } 'Only operational' '.bytes map source was accepted'
    Assert-Throws {
        & (Join-Path $releaseRoot 'New-ChineseRailOSMapPack.ps1') -SourceDirectory $repoRoot `
            -Version $alphaVersion -OutputDirectory $assets -RepoRoot $repoRoot
    } 'outside the Git working tree' 'repository map source was accepted'
    Assert-Throws {
        & (Join-Path $releaseRoot 'New-ChineseRailOSMapPack.ps1') -SourceDirectory $mapSource `
            -Version $alphaVersion -OutputDirectory $repoRoot -RepoRoot $repoRoot
    } 'outside the Git working tree' 'repository map-pack output was accepted'
    Assert-Throws {
        & (Join-Path $releaseRoot 'New-ChineseRailOSRelease.ps1') -Version $alphaVersion `
            -Architecture Win64 -Win64Executable $pe64 -OutputDirectory $repoRoot -SkipChecks
    } 'outside the Git working tree' 'repository application output was accepted'
    Assert-Throws {
        & (Join-Path $releaseRoot 'New-RailRouteConverterRelease.ps1') -Version $alphaVersion `
            -OutputDirectory $repoRoot -RepoRoot $repoRoot
    } 'outside the Git working tree' 'repository converter output was accepted'
    Assert-Throws {
        & (Join-Path $releaseRoot 'New-ReleaseAssetManifest.ps1') -AssetDirectory $assets `
            -Version $alphaVersion -Commit $alphaCommit -RequireConverter -RequireAuthorizedTestMaps
    } 'Missing authorized converter test-map asset' 'required authorized test maps were not enforced'
    $wrongTestMaps = Join-Path $testRoot 'wrong-test-maps.zip'
    Set-Content -LiteralPath $wrongTestMaps -Value 'not a package'
    Assert-Throws {
        & (Join-Path $releaseRoot 'New-ReleaseAssetManifest.ps1') -AssetDirectory $assets `
            -Version $alphaVersion -Commit $alphaCommit -RequireConverter `
            -AuthorizedTestMapsZipPath $wrongTestMaps
    } 'must be directly in AssetDirectory' 'authorized test-map asset naming/location was not enforced'

    & (Join-Path $releaseRoot 'New-ReleaseAssetManifest.ps1') -AssetDirectory $assets `
        -Version $alphaVersion -Commit $alphaCommit -RequireMapPack -RequireConverter
    & (Join-Path $releaseRoot 'New-ReleaseAssetManifest.ps1') -AssetDirectory $assets `
        -Version $alphaVersion -Commit $alphaCommit -RequireMapPack -RequireConverter -VerifyOnly
    Set-Content (Join-Path $assets 'SHA256SUMS-release.txt') 'tampered'
    Assert-Throws {
        & (Join-Path $releaseRoot 'New-ReleaseAssetManifest.ps1') -AssetDirectory $assets `
            -Version $alphaVersion -Commit $alphaCommit -RequireMapPack -RequireConverter -VerifyOnly
    } 'SHA256SUMS' 'tampered release-level checksums were accepted'

    $alphaWorkflow = Get-Content -LiteralPath (Join-Path $repoRoot '.github\workflows\alpha-prerelease.yml') -Raw
    foreach ($contract in @(
        'workflow_dispatch:', 'chineserailos-builder', 'New-ChineseRailOSRelease.ps1',
        'New-RailRouteConverterRelease.ps1', 'New-ChineseRailOSMapPack.ps1',
        'New-ReleaseAssetManifest.ps1', 'RequireConverter', 'actions/upload-artifact@v4',
        'actions/download-artifact@v4', 'environment: alpha-release', 'gh release create', '--prerelease'
    )) { if (-not $alphaWorkflow.Contains($contract)) { throw "Alpha workflow contract is missing: $contract" } }
    if ($alphaWorkflow -match '(?i)[A-Z]:\\|/Users/|/home/') { throw 'Alpha workflow contains a host-specific absolute path.' }
    foreach ($contract in @('authorized_test_maps_zip', 'RequireAuthorizedTestMaps', 'has_authorized_test_maps')) {
        if (-not $alphaWorkflow.Contains($contract)) { throw "Alpha authorized-test-map workflow contract is missing: $contract" }
    }
    $qualityWorkflow = Get-Content -LiteralPath (Join-Path $repoRoot '.github\workflows\quality-gates.yml') -Raw
    if (-not $qualityWorkflow.Contains('workflow_call:')) { throw 'Quality-gates workflow is not reusable by alpha release.' }
    $assetManifestSource = Get-Content -LiteralPath (Join-Path $releaseRoot 'New-ReleaseAssetManifest.ps1') -Raw
    foreach ($contract in @('Test-AuthorizedMapTestPackage.ps1', 'converter-test-maps', 'RequireAuthorizedTestMaps')) {
        if (-not $assetManifestSource.Contains($contract)) { throw "Authorized test-map release contract is missing: $contract" }
    }
    $applicationReleaseSource = Get-Content -LiteralPath (Join-Path $releaseRoot 'New-ChineseRailOSRelease.ps1') -Raw
    if (-not $applicationReleaseSource.Contains('& $env:ComSpec /d /s /c $buildCommand') -or
        $applicationReleaseSource.Contains('/d /s /c $command')) {
        throw 'C++Builder release build must avoid the Invoke-Checked Command parameter shadowing the command line.'
    }

    if (-not [string]::IsNullOrWhiteSpace($env:CHINESERAILOS_AUTHORIZED_TEST_MAP_ZIP)) {
        $authorizedSource = (Resolve-Path -LiteralPath $env:CHINESERAILOS_AUTHORIZED_TEST_MAP_ZIP).Path
        $authorizedAsset = Join-Path $assets "ChineseRailOS-$alphaVersion-TestMaps.zip"
        Copy-Item -LiteralPath $authorizedSource -Destination $authorizedAsset
        dotnet build (Join-Path $repoRoot 'tools\RailRouteConverter\RailRouteConverter.sln') --configuration Release | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'Converter build for authorized map integration test failed.' }
        & (Join-Path $releaseRoot 'New-ReleaseAssetManifest.ps1') -AssetDirectory $assets `
            -Version $alphaVersion -Commit $alphaCommit -RequireMapPack -RequireConverter `
            -AuthorizedTestMapsZipPath $authorizedAsset -RequireAuthorizedTestMaps
        & (Join-Path $releaseRoot 'New-ReleaseAssetManifest.ps1') -AssetDirectory $assets `
            -Version $alphaVersion -Commit $alphaCommit -RequireMapPack -RequireConverter `
            -AuthorizedTestMapsZipPath $authorizedAsset -RequireAuthorizedTestMaps -VerifyOnly
        $releaseManifest = Get-Content -LiteralPath (Join-Path $assets 'RELEASE-MANIFEST.json') -Raw | ConvertFrom-Json
        $authorizedRecord = @($releaseManifest.assets | Where-Object kind -eq 'converter-test-maps')
        if ($authorizedRecord.Count -ne 1 -or $authorizedRecord[0].name -cne "ChineseRailOS-$alphaVersion-TestMaps.zip") {
            throw 'Authorized test maps were not recorded in the unified release manifest.'
        }
    }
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
