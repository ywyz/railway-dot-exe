[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $AssetDirectory,
    [Parameter(Mandatory)][ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+-alpha\.[0-9]+$')]
    [string] $Version,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{40}$')][string] $Commit,
    [string] $AuthorizedTestMapsZipPath,
    [switch] $RequireMapPack,
    [switch] $RequireConverter,
    [switch] $RequireAuthorizedTestMaps,
    [switch] $VerifyOnly
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'ReleaseTools.psm1') -Force
$assetRoot = (Resolve-Path -LiteralPath $AssetDirectory).Path
$temporary = Join-Path ([IO.Path]::GetTempPath()) ("ChineseRailOS-asset-verify-" + [guid]::NewGuid().ToString('N'))

function Get-SinglePackageRoot([string] $ExtractionRoot, [string] $ExpectedName) {
    $items = @(Get-ChildItem -LiteralPath $ExtractionRoot -Force)
    if ($items.Count -ne 1 -or -not $items[0].PSIsContainer -or $items[0].Name -cne $ExpectedName) {
        throw "Archive must contain exactly one root directory named '$ExpectedName'."
    }
    $items[0].FullName
}

function Get-ValidatedAssets {
    $results = [Collections.Generic.List[object]]::new()
    $expectedAppNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($arch in @('Win32','Win64')) {
        $name = "ChineseRailOS-$Version-$arch.zip"
        [void]$expectedAppNames.Add($name)
        $zip = Join-Path $assetRoot $name
        if (-not (Test-Path -LiteralPath $zip -PathType Leaf)) { throw "Missing application asset: $name" }
        $extract = Join-Path $temporary $arch
        Expand-SafeReleaseZip -ZipPath $zip -DestinationDirectory $extract
        $package = Get-SinglePackageRoot $extract "ChineseRailOS-$Version-$arch"
        Assert-ReleasePackage $package
        $identity = Get-Content -LiteralPath (Join-Path $package 'VERSION.json') -Raw | ConvertFrom-Json
        if ($identity.product -cne 'ChineseRailOS' -or $identity.version -cne $Version -or
            $identity.commit -cne $Commit.ToLowerInvariant() -or $identity.architecture -cne $arch) {
            throw "Application asset identity mismatch: $name"
        }
        $results.Add([ordered]@{
            name = $name; kind = 'application'; architecture = $arch
            size = (Get-Item -LiteralPath $zip).Length; sha256 = Get-Sha256 $zip
        })
    }
    $converterName = "ChineseRailOS-RailRouteConverter-$Version-win-x64.zip"
    $converterZip = Join-Path $assetRoot $converterName
    if ($RequireConverter -and -not (Test-Path -LiteralPath $converterZip -PathType Leaf)) {
        throw "Missing self-contained converter asset: $converterName"
    }
    if (Test-Path -LiteralPath $converterZip -PathType Leaf) {
        $extract = Join-Path $temporary 'converter'
        Expand-SafeReleaseZip -ZipPath $converterZip -DestinationDirectory $extract
        $package = Get-SinglePackageRoot $extract ([IO.Path]::GetFileNameWithoutExtension($converterName))
        $converterIdentity = Assert-RailRouteConverterPackage $package
        if ($converterIdentity.version -cne $Version -or $converterIdentity.commit -cne $Commit.ToLowerInvariant()) {
            throw 'Self-contained converter asset identity mismatch.'
        }
        $results.Add([ordered]@{
            name = $converterName; kind = 'converter'; runtimeIdentifier = 'win-x64'
            size = (Get-Item -LiteralPath $converterZip).Length; sha256 = Get-Sha256 $converterZip
        })
    }
    $authorizedTestMapsName = "ChineseRailOS-$Version-TestMaps.zip"
    if ([string]::IsNullOrWhiteSpace($AuthorizedTestMapsZipPath)) {
        $AuthorizedTestMapsZipPath = Join-Path $assetRoot $authorizedTestMapsName
    }
    $authorizedTestMapsPresent = Test-Path -LiteralPath $AuthorizedTestMapsZipPath -PathType Leaf
    if ($RequireAuthorizedTestMaps -and -not $authorizedTestMapsPresent) {
        throw "Missing authorized converter test-map asset: $authorizedTestMapsName"
    }
    if ($authorizedTestMapsPresent) {
        $authorizedPath = (Resolve-Path -LiteralPath $AuthorizedTestMapsZipPath).Path
        if ([IO.Path]::GetFileName($authorizedPath) -cne $authorizedTestMapsName -or
            -not (Split-Path -Parent $authorizedPath).Equals($assetRoot, [StringComparison]::OrdinalIgnoreCase)) {
            throw "Authorized test-map ZIP must be directly in AssetDirectory as $authorizedTestMapsName"
        }
        $validator = Join-Path (Split-Path $PSScriptRoot -Parent) 'map-package\Test-AuthorizedMapTestPackage.ps1'
        if (-not (Test-Path -LiteralPath $validator -PathType Leaf)) { throw 'Authorized map-test package validator is missing.' }
        $authorizedHash = Get-Sha256 $authorizedPath
        $authorizedResult = & $validator -ZipPath $authorizedPath -ExpectedZipSha256 $authorizedHash
        if (-not $authorizedResult.Verified -or $authorizedResult.MapCount -ne 5 -or
            $authorizedResult.ZipSha256 -cne $authorizedHash) {
            throw 'Authorized map-test package did not pass complete verification.'
        }
        $results.Add([ordered]@{
            name = $authorizedTestMapsName; kind = 'converter-test-maps'; mapCount = [int]$authorizedResult.MapCount
            size = (Get-Item -LiteralPath $authorizedPath).Length; sha256 = $authorizedHash
        })
    }
    $allZips = @(Get-ChildItem -LiteralPath $assetRoot -File -Filter '*.zip')
    $mapZips = @($allZips | Where-Object { $_.Name -match '^ChineseRailOS-Maps-([a-z0-9]+(?:-[a-z0-9]+)*)-(.+)\.zip$' })
    $unknown = @($allZips | Where-Object {
        -not $expectedAppNames.Contains($_.Name) -and $_.Name -cne $converterName -and
        $_.Name -cne $authorizedTestMapsName -and
        $_.Name -notmatch '^ChineseRailOS-Maps-[a-z0-9]+(?:-[a-z0-9]+)*-.+\.zip$'
    })
    if ($unknown.Count -gt 0) { throw "Unexpected ZIP assets: $($unknown.Name -join ', ')" }
    if ($RequireMapPack -and $mapZips.Count -eq 0) { throw 'An external map pack was required but no map-pack ZIP is present.' }
    foreach ($zip in $mapZips) {
        $extract = Join-Path $temporary ("map-" + [guid]::NewGuid().ToString('N'))
        Expand-SafeReleaseZip -ZipPath $zip.FullName -DestinationDirectory $extract
        $items = @(Get-ChildItem -LiteralPath $extract -Force)
        if ($items.Count -ne 1 -or -not $items[0].PSIsContainer) { throw "Invalid map-pack root: $($zip.Name)" }
        $mapIdentity = Assert-ChineseRailOSMapPack $items[0].FullName
        $expected = "ChineseRailOS-Maps-$([string]$mapIdentity.packId)-$Version.zip"
        if ($zip.Name -cne $expected -or [string]$mapIdentity.version -cne $Version -or
            $items[0].Name -cne [IO.Path]::GetFileNameWithoutExtension($expected)) {
            throw "Map-pack asset identity mismatch: $($zip.Name)"
        }
        $results.Add([ordered]@{
            name = $zip.Name; kind = 'map-pack'; packId = [string]$mapIdentity.packId
            size = $zip.Length; sha256 = Get-Sha256 $zip.FullName
        })
    }
    @($results | Sort-Object { $_.name })
}

try {
    New-Item -ItemType Directory -Path $temporary | Out-Null
    $assets = @(Get-ValidatedAssets)
    $manifestPath = Join-Path $assetRoot 'RELEASE-MANIFEST.json'
    $sumsPath = Join-Path $assetRoot 'SHA256SUMS-release.txt'
    if ($VerifyOnly) {
        if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf) -or
            -not (Test-Path -LiteralPath $sumsPath -PathType Leaf)) {
            throw 'Release-level manifest/checksum assets are missing.'
        }
        $existing = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
        if ($existing.schemaVersion -ne 1 -or $existing.product -cne 'ChineseRailOS' -or
            $existing.version -cne $Version -or $existing.commit -cne $Commit.ToLowerInvariant()) {
            throw 'Release-level manifest identity mismatch.'
        }
        $recorded = @($existing.assets | Sort-Object name)
        if ($recorded.Count -ne $assets.Count) { throw 'Release-level manifest asset count mismatch.' }
        for ($index = 0; $index -lt $assets.Count; $index++) {
            foreach ($field in @('name','kind','size','sha256')) {
                if ([string]$recorded[$index].$field -cne [string]$assets[$index].$field) {
                    throw "Release-level manifest mismatch for $($assets[$index].name): $field"
                }
            }
        }
        $expectedSums = @($assets | ForEach-Object { "$($_.sha256)  $($_.name)" }) +
            "$(Get-Sha256 $manifestPath)  RELEASE-MANIFEST.json"
        $actualSums = @([IO.File]::ReadAllLines($sumsPath))
        if ((@($expectedSums | Sort-Object) -join "`n") -cne (@($actualSums | Sort-Object) -join "`n")) {
            throw 'Release-level SHA256SUMS does not match the verified assets.'
        }
        Write-Output "Release assets verified: $($assets.Count) ZIP files."
    }
    else {
        foreach ($path in @($manifestPath,$sumsPath)) { if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force } }
        [ordered]@{
            schemaVersion = 1; product = 'ChineseRailOS'; version = $Version
            tag = "v$Version"; commit = $Commit.ToLowerInvariant(); prerelease = $true
            assets = $assets
        } | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath $manifestPath -Encoding utf8NoBOM
        $sumLines = @($assets | ForEach-Object { "$($_.sha256)  $($_.name)" }) +
            "$(Get-Sha256 $manifestPath)  RELEASE-MANIFEST.json"
        [IO.File]::WriteAllLines($sumsPath, @($sumLines | Sort-Object), [Text.UTF8Encoding]::new($false))
        Write-Output "Release assets manifested: $($assets.Count) ZIP files."
    }
}
finally {
    if (Test-Path -LiteralPath $temporary) {
        $resolved = (Resolve-Path -LiteralPath $temporary).Path
        $tempRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path.TrimEnd('\')
        if ($resolved.StartsWith($tempRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
