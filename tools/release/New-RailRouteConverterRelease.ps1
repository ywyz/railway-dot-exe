[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+(?:[-+][0-9A-Za-z.-]+)?$')]
    [string] $Version,
    [string] $RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,
    [string] $OutputDirectory = (Join-Path ([IO.Path]::GetTempPath()) 'ChineseRailOS-converter-release')
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'ReleaseTools.psm1') -Force

$commit = (git -C $RepoRoot rev-parse HEAD).Trim().ToLowerInvariant()
if ($LASTEXITCODE -ne 0 -or $commit -notmatch '^[0-9a-f]{40}$') { throw 'Unable to determine source commit.' }
$epoch = [Int64](git -C $RepoRoot show -s --format=%ct HEAD).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Unable to determine source commit timestamp.' }
$timestamp = [DateTimeOffset]::FromUnixTimeSeconds($epoch)
$project = Join-Path $RepoRoot 'tools\RailRouteConverter\src\RailRouteConverter.Cli\RailRouteConverter.Cli.csproj'
$publishRoot = Join-Path ([IO.Path]::GetTempPath()) ("ChineseRailOS-converter-publish-" + [guid]::NewGuid().ToString('N'))
$packageName = "ChineseRailOS-RailRouteConverter-$Version-win-x64"
$outputRoot = [IO.Path]::GetFullPath($OutputDirectory).TrimEnd('\')
$repositoryPath = [IO.Path]::GetFullPath($RepoRoot).TrimEnd('\')
if ($outputRoot.Equals($repositoryPath, [StringComparison]::OrdinalIgnoreCase) -or
    $outputRoot.StartsWith($repositoryPath + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Self-contained converter output must remain outside the Git working tree.'
}
$package = Join-Path $outputRoot $packageName

try {
    dotnet publish $project --configuration Release --runtime win-x64 --self-contained true `
        --output $publishRoot -p:DebugType=None -p:DebugSymbols=false -p:PublishSingleFile=false
    if ($LASTEXITCODE -ne 0) { throw 'Self-contained RailRouteConverter publish failed.' }
    if (Test-Path -LiteralPath $package) { Remove-Item -LiteralPath $package -Recurse -Force }
    New-Item -ItemType Directory -Path $package -Force | Out-Null
    foreach ($file in @(Get-ChildItem -LiteralPath $publishRoot -Recurse -File | Where-Object { $_.Extension -ne '.pdb' })) {
        $relative = [IO.Path]::GetRelativePath($publishRoot, $file.FullName)
        $destination = Join-Path $package $relative
        New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $destination
    }
    Copy-Item -LiteralPath (Join-Path $RepoRoot 'tools\RailRouteConverter\LICENSE') -Destination (Join-Path $package 'LICENSE')
    Copy-Item -LiteralPath (Join-Path $RepoRoot 'tools\RailRouteConverter\README.md') -Destination (Join-Path $package 'README.md')
    [ordered]@{
        product = 'ChineseRailOS RailRouteConverter'; version = $Version; commit = $commit
        runtimeIdentifier = 'win-x64'; selfContained = $true
        sourceCommitTimeUtc = $timestamp.UtcDateTime.ToString('o')
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $package 'CONVERTER-VERSION.json') -Encoding utf8NoBOM
    Write-Sha256Manifest $package
    $verified = Assert-RailRouteConverterPackage $package
    $savedDotnetRoot = $env:DOTNET_ROOT
    try {
        $env:DOTNET_ROOT = Join-Path $publishRoot 'nonexistent-runtime'
        $usage = & (Join-Path $package 'RailRouteConverter.Cli.exe') --help 2>&1
        $usageExitCode = $LASTEXITCODE
        if ($usageExitCode -ne 2 -or (@($usage) -join "`n") -notmatch '(?m)^Usage:') {
            throw "Self-contained converter launch check failed with exit code $usageExitCode."
        }
    }
    finally { $env:DOTNET_ROOT = $savedDotnetRoot }
    $zip = Join-Path $outputRoot "$packageName.zip"
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
    New-DeterministicZip -PackageDirectory $package -DestinationPath $zip -Timestamp $timestamp
    [pscustomobject]@{
        Version = [string]$verified.version; RuntimeIdentifier = 'win-x64'
        Package = $package; Zip = $zip; Sha256 = Get-Sha256 $zip
    }
}
finally {
    if (Test-Path -LiteralPath $publishRoot) {
        $resolved = (Resolve-Path -LiteralPath $publishRoot).Path
        $tempRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path.TrimEnd('\')
        if ($resolved.StartsWith($tempRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
