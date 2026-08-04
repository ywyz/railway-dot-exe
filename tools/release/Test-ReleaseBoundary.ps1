[CmdletBinding()]
param(
    [string] $Path = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,
    [switch] $TrackedRepository,
    [string] $RuntimeManifestPath
)
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'ReleaseTools.psm1') -Force

$files = $null
if ($TrackedRepository) {
    $files = @(git -C $Path ls-files)
    if ($LASTEXITCODE -ne 0) { throw 'git ls-files failed.' }
}
$violations = @(Get-ReleaseBoundaryViolations -Path $Path -RelativeFiles $files `
    -RuntimeManifestPath $RuntimeManifestPath)
if ($violations.Count -gt 0) {
    $violations | ForEach-Object { Write-Error $_ }
    exit 1
}
$scope = if ($TrackedRepository) { "$($files.Count) tracked files" } else { 'filesystem package contents' }
Write-Output "Release boundary passed for $scope."
