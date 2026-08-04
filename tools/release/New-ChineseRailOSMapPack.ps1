[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $SourceDirectory,
    [string] $ManifestName = 'map-pack.json',
    [Parameter(Mandatory)][ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+(?:[-+][0-9A-Za-z.-]+)?$')]
    [string] $Version,
    [string] $RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,
    [string] $OutputDirectory = (Join-Path ([IO.Path]::GetTempPath()) 'ChineseRailOS-map-release')
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'ReleaseTools.psm1') -Force

function Assert-OutsideRepository([string] $Path, [string] $Label) {
    $full = [IO.Path]::GetFullPath($Path).TrimEnd('\')
    $repo = [IO.Path]::GetFullPath($RepoRoot).TrimEnd('\')
    if ($full.Equals($repo, [StringComparison]::OrdinalIgnoreCase) -or
        $full.StartsWith($repo + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "$Label must remain outside the Git working tree: $full"
    }
    if ($full -match '(?i)(^|\\)(steamapps|workshop)(\\|$)') {
        throw "$Label must be a manually curated redistribution directory, not a Steam/Workshop path."
    }
    $full
}

$source = Assert-OutsideRepository (Resolve-Path -LiteralPath $SourceDirectory).Path 'Map source'
$output = Assert-OutsideRepository ([IO.Path]::GetFullPath($OutputDirectory)) 'Map output'
$sourceItem = Get-Item -LiteralPath $source -Force
if (-not $sourceItem.PSIsContainer) { throw 'Map source must be a directory.' }
if (($sourceItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
    throw 'Map source directory cannot be a link/reparse point.'
}
if ($output.StartsWith($source + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Map output must not be placed inside the external source directory.'
}
if ([IO.Path]::GetFileName($ManifestName) -cne $ManifestName) {
    throw 'ManifestName must be a filename, not a path.'
}
$manifestPath = Join-Path $source $ManifestName
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) { throw "Map manifest not found: $manifestPath" }
$manifestItem = Get-Item -LiteralPath $manifestPath -Force
if (($manifestItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
    throw 'Map manifest cannot be a link/reparse point.'
}
$input = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
if ($input.schemaVersion -ne 1 -or [string]$input.version -cne $Version -or
    [string]$input.packId -notmatch '^[a-z0-9]+(?:-[a-z0-9]+)*$' -or
    $input.redistributionAllowed -ne $true -or
    [string]::IsNullOrWhiteSpace([string]$input.title) -or
    [string]::IsNullOrWhiteSpace([string]$input.copyright) -or
    [string]::IsNullOrWhiteSpace([string]$input.license) -or
    [string]::IsNullOrWhiteSpace([string]$input.source) -or
    [string]::IsNullOrWhiteSpace([string]$input.permissionEvidence)) {
    throw 'External map manifest is incomplete, version-mismatched, or lacks explicit redistribution permission.'
}
try { $sourceTimestamp = [DateTimeOffset]::Parse([string]$input.sourceDateUtc).ToUniversalTime() }
catch { throw 'External map manifest sourceDateUtc is invalid.' }

$files = @($input.files)
if ($files.Count -eq 0) { throw 'External map manifest contains no files.' }
$seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$canonicalFiles = [Collections.Generic.List[object]]::new()
$railwayCount = 0
foreach ($item in $files) {
    $relative = [string]$item.path
    if (-not (Test-SafeRelativeReleasePath $relative) -or -not $seen.Add($relative) -or
        [string]::IsNullOrWhiteSpace([string]$item.displayName) -or
        [string]$item.sha256 -notmatch '^[0-9a-f]{64}$') {
        throw "Unsafe or incomplete external map entry: $relative"
    }
    $extension = [IO.Path]::GetExtension($relative)
    if ($extension -notmatch '(?i)^\.(rly|ttb)$') { throw "Only operational .rly/.ttb files may be released: $relative" }
    if ($extension -ieq '.rly') { $railwayCount++ }
    $path = [IO.Path]::GetFullPath((Join-Path $source $relative))
    if (-not $path.StartsWith($source + '\', [StringComparison]::OrdinalIgnoreCase) -or
        -not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Map entry is missing or escapes source directory: $relative" }
    $file = Get-Item -LiteralPath $path -Force
    if (($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Map entry cannot be a link/reparse point: $relative" }
    if ((Get-Sha256 $path) -cne [string]$item.sha256) { throw "External map hash mismatch: $relative" }
    $canonicalFiles.Add([ordered]@{
        path = $relative
        displayName = [string]$item.displayName
        sha256 = [string]$item.sha256
    })
}
if ($railwayCount -eq 0) { throw 'At least one operational .rly file is required.' }

New-Item -ItemType Directory -Path $output -Force | Out-Null
$packageName = "ChineseRailOS-Maps-$([string]$input.packId)-$Version"
$package = Join-Path $output $packageName
if (Test-Path -LiteralPath $package) { Remove-Item -LiteralPath $package -Recurse -Force }
New-Item -ItemType Directory -Path (Join-Path $package 'Maps') -Force | Out-Null
foreach ($item in $canonicalFiles) {
    $from = Join-Path $source ([string]$item.path)
    $to = Join-Path $package ("Maps/" + [string]$item.path)
    New-Item -ItemType Directory -Path (Split-Path -Parent $to) -Force | Out-Null
    Copy-Item -LiteralPath $from -Destination $to
}
$canonical = [ordered]@{
    schemaVersion = 1
    packId = [string]$input.packId
    version = $Version
    title = [string]$input.title
    copyright = [string]$input.copyright
    license = [string]$input.license
    source = [string]$input.source
    permissionEvidence = [string]$input.permissionEvidence
    redistributionAllowed = $true
    sourceDateUtc = $sourceTimestamp.ToString('o')
    files = @($canonicalFiles)
}
$canonical | ConvertTo-Json -Depth 6 |
    Set-Content -LiteralPath (Join-Path $package 'MAP-PACK-MANIFEST.json') -Encoding utf8NoBOM
$readme = @"
ChineseRailOS 独立地图包
名称：$([string]$input.title)
版本：$Version
许可证：$([string]$input.license)
来源：$([string]$input.source)

将 Maps 目录中的 .rly/.ttb 文件复制到 ChineseRailOS 的线路/时刻表目录。
本包不包含 Rail Route、Steam Workshop 原始文件或 .bytes/.dev 转换草稿。
详细文件哈希和再分发依据见 MAP-PACK-MANIFEST.json。
"@
[IO.File]::WriteAllText((Join-Path $package 'README_ZH_CN.txt'), $readme, [Text.UTF8Encoding]::new($false))
Write-Sha256Manifest $package
$verified = Assert-ChineseRailOSMapPack $package
$zip = Join-Path $output "$packageName.zip"
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
New-DeterministicZip -PackageDirectory $package -DestinationPath $zip -Timestamp $sourceTimestamp
[pscustomobject]@{
    PackId = [string]$verified.packId
    Version = $Version
    Package = $package
    Zip = $zip
    Sha256 = Get-Sha256 $zip
}
