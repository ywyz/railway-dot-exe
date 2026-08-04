[CmdletBinding()]
param(
    [string]$RepositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot "../..")).Path,
    [string]$BaseRef = "origin/Post_v2.23.4_Dev",
    [string]$HeadRef = "HEAD",
    [string]$PolicyPath = (Join-Path $PSScriptRoot "upstream-scope.json"),
    [string]$ReportPath
)

$ErrorActionPreference = "Stop"

function Invoke-GitText {
    param([Parameter(Mandatory)][string[]]$Arguments)

    $output = & git -C $RepositoryRoot @Arguments 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "git $($Arguments -join ' ') failed:`n$($output -join [Environment]::NewLine)"
    }
    return @($output | ForEach-Object { $_.ToString() })
}

function Test-AllowedPath {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][object[]]$Patterns
    )

    foreach ($pattern in $Patterns) {
        if ($Path -like [string]$pattern) {
            return $true
        }
    }
    return $false
}

$resolvedRepository = (Resolve-Path -LiteralPath $RepositoryRoot).Path
$resolvedPolicy = (Resolve-Path -LiteralPath $PolicyPath).Path
$RepositoryRoot = $resolvedRepository
$policy = Get-Content -LiteralPath $resolvedPolicy -Raw -Encoding UTF8 | ConvertFrom-Json

if ($policy.schemaVersion -ne 1) {
    throw "Unsupported upstream scope policy schema: $($policy.schemaVersion)"
}

Invoke-GitText -Arguments @("rev-parse", "--verify", "$BaseRef^{commit}") | Out-Null
Invoke-GitText -Arguments @("rev-parse", "--verify", "$HeadRef^{commit}") | Out-Null

$nameStatus = Invoke-GitText -Arguments @(
    "diff", "--name-status", "--find-renames", "$BaseRef...$HeadRef", "--"
)
$changedFiles = New-Object System.Collections.Generic.List[object]
$violations = New-Object System.Collections.Generic.List[object]

foreach ($line in $nameStatus) {
    if ([string]::IsNullOrWhiteSpace($line)) { continue }
    $parts = $line -split "`t"
    $status = $parts[0]
    $path = ($parts[-1] -replace "\\", "/")
    $changedFiles.Add([pscustomobject][ordered]@{ status = $status; path = $path })

    if (-not (Test-AllowedPath -Path $path -Patterns $policy.allowedPaths)) {
        $violations.Add([pscustomobject][ordered]@{
            kind = "path-not-allowed"
            path = $path
            detail = "Path is outside the language-neutral upstream candidate allowlist."
        })
    }

    foreach ($pattern in $policy.forbiddenPathPatterns) {
        if ($path -match [string]$pattern) {
            $violations.Add([pscustomobject][ordered]@{
                kind = "forbidden-path"
                path = $path
                detail = [string]$pattern
            })
        }
    }
}

$addedLines = Invoke-GitText -Arguments @(
    "diff", "--unified=0", "--no-color", "$BaseRef...$HeadRef", "--"
)
$currentPath = $null
foreach ($line in $addedLines) {
    if ($line -match '^\+\+\+ b/(.+)$') {
        $currentPath = $Matches[1]
        continue
    }
    if ($line -notmatch '^\+' -or $line -match '^\+\+\+') { continue }

    $content = $line.Substring(1)
    foreach ($pattern in $policy.forbiddenAddedContentPatterns) {
        if ($content -match [string]$pattern) {
            $violations.Add([pscustomobject][ordered]@{
                kind = "forbidden-added-content"
                path = $currentPath
                detail = [string]$pattern
            })
        }
    }
}

$uniqueViolations = @($violations | Sort-Object kind, path, detail -Unique)
$report = [ordered]@{
    schemaVersion = 1
    baseRef = $BaseRef
    headRef = $HeadRef
    changedFileCount = $changedFiles.Count
    changedFiles = $changedFiles.ToArray()
    passed = ($uniqueViolations.Count -eq 0 -and $changedFiles.Count -gt 0)
    violations = $uniqueViolations
}

if ($changedFiles.Count -eq 0) {
    $report.passed = $false
    $report.violations = @([pscustomobject][ordered]@{
        kind = "empty-candidate"
        path = $null
        detail = "The candidate contains no changes."
    })
}

$json = $report | ConvertTo-Json -Depth 8
if ($ReportPath) {
    $reportDirectory = Split-Path -Parent $ReportPath
    if ($reportDirectory -and -not (Test-Path -LiteralPath $reportDirectory)) {
        New-Item -ItemType Directory -Path $reportDirectory -Force | Out-Null
    }
    Set-Content -LiteralPath $ReportPath -Value $json -Encoding UTF8
}

if (-not $report.passed) {
    Write-Error "Upstream localization candidate failed scope validation.`n$json" -ErrorAction Continue
    exit 1
}

Write-Host "Upstream localization candidate passed: $($changedFiles.Count) changed files."
Write-Output $json
