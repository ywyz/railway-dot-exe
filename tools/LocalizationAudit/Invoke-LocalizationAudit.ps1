[CmdletBinding()]
param(
    [string] $Root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,
    [string] $Output,
    [string] $Allowlist = (Join-Path $PSScriptRoot 'allowlist.json'),
    [switch] $FailOnFindings
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$Root = [IO.Path]::GetFullPath($Root)
if ([string]::IsNullOrWhiteSpace($Output)) {
    $Output = Join-Path $Root 'localization-audit-report.json'
}

function Get-RelativePath([string] $Base, [string] $Path) {
    return [IO.Path]::GetRelativePath($Base, $Path).Replace('\', '/')
}

function Get-StableId([string] $Value) {
    $bytes = [Text.Encoding]::UTF8.GetBytes($Value)
    $hash = [Security.Cryptography.SHA256]::HashData($bytes)
    return ([Convert]::ToHexString($hash).Substring(0, 16)).ToLowerInvariant()
}

function Convert-LiteralText([string] $Text) {
    return $Text.Replace('\r', '').Replace('\n', ' ').Replace('\t', ' ').Replace('\"', '"').Trim()
}

$rules = @()
if (Test-Path -LiteralPath $Allowlist) {
    $allowlistDocument = Get-Content -Raw -LiteralPath $Allowlist | ConvertFrom-Json
    $rules = @($allowlistDocument.rules)
}

function Find-AllowlistRule([string] $File, [string] $Sink, [string] $Text) {
    foreach ($rule in $rules) {
        if ($rule.filePattern -and $File -notmatch $rule.filePattern) { continue }
        if ($rule.sinkPattern -and $Sink -notmatch $rule.sinkPattern) { continue }
        if ($rule.textPattern -and $Text -notmatch $rule.textPattern) { continue }
        return $rule
    }
    return $null
}

$excluded = '(^|/)(\.git|Win32|Win64|build-audit|Docs/html|tests|tools|CallerChecker)(/|$)'
$sourceFiles = @(Get-ChildItem -LiteralPath $Root -Recurse -File |
    Where-Object {
        $_.Extension -in '.cpp', '.h', '.dfm' -and
        (Get-RelativePath $Root $_.FullName) -notmatch $excluded
    })

$findings = [Collections.Generic.List[object]]::new()
$allowed = [Collections.Generic.List[object]]::new()
$cppSinkPattern = '(Caption|Hint|Title|Filter)\s*=|ShowMessage\s*\(|MessageBox(?:W)?\s*\(|Application->MessageBox|StopTTClockMessage\s*\('
$cppLiteralPattern = '(?<![A-Za-z0-9_])L?"(?<text>(?:\\.|[^"\\])*)"'
$dfmPattern = '^\s*(?<sink>Caption|Hint|Text|Title)\s*=\s*''(?<text>.*)''\s*$'

foreach ($file in $sourceFiles) {
    $relative = Get-RelativePath $Root $file.FullName
    $lines = [IO.File]::ReadAllLines($file.FullName)
    for ($index = 0; $index -lt $lines.Length; $index++) {
        $line = $lines[$index]
        if ($file.Extension -eq '.dfm') {
            $match = [regex]::Match($line, $dfmPattern)
            if (-not $match.Success) { continue }
            $sink = "DFM.$($match.Groups['sink'].Value)"
            $texts = @($match.Groups['text'].Value)
        }
        else {
            if ($line -notmatch $cppSinkPattern) { continue }
            $sinkMatch = [regex]::Match($line, $cppSinkPattern)
            $sink = $sinkMatch.Value.Trim()
            $texts = @([regex]::Matches($line, $cppLiteralPattern) | ForEach-Object {
                Convert-LiteralText $_.Groups['text'].Value
            })
        }

        foreach ($text in $texts) {
            # Ignore empty, identifier-only, format-only and resource-key strings.
            if ([string]::IsNullOrWhiteSpace($text) -or
                $text -notmatch '[A-Za-z]{2,}' -or
                $text -match '^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)+$' -or
                $text -match '^\*\.[a-z0-9]+') { continue }

            $entry = [ordered]@{
                id = Get-StableId "$relative|$($index + 1)|$sink|$text"
                text = $text
                source = [ordered]@{ file = $relative; line = $index + 1; sink = $sink }
                resourceKey = $null
                suggestedKey = 'audit.' + ([regex]::Replace($text.ToLowerInvariant(), '[^a-z0-9]+', '_').Trim('_'))
                verificationStatus = 'needs-review'
            }
            $rule = Find-AllowlistRule $relative $sink $text
            if ($null -ne $rule) {
                $entry.verificationStatus = 'allowlisted'
                $entry['allowlistReason'] = $rule.reason
                $allowed.Add([pscustomobject]$entry)
            }
            else {
                $findings.Add([pscustomobject]$entry)
            }
        }
    }
}

$englishPath = Join-Path $Root 'Locales\en-GB.json'
$chinesePath = Join-Path $Root 'Locales\zh-CN.json'
$resources = [Collections.Generic.List[object]]::new()
if ((Test-Path -LiteralPath $englishPath) -and (Test-Path -LiteralPath $chinesePath)) {
    $english = Get-Content -Raw -LiteralPath $englishPath | ConvertFrom-Json -AsHashtable
    $chinese = Get-Content -Raw -LiteralPath $chinesePath | ConvertFrom-Json -AsHashtable
    $sourceText = ($sourceFiles | Where-Object Extension -in '.cpp', '.h' |
        ForEach-Object { Get-Content -Raw -LiteralPath $_.FullName }) -join "`n"
    foreach ($key in ($english.Keys | Sort-Object)) {
        $escaped = [regex]::Escape($key)
        $resources.Add([pscustomobject][ordered]@{
            key = $key
            english = $english[$key]
            translationPresent = $chinese.ContainsKey($key)
            sourceReferencePresent = $sourceText -match $escaped
            verificationStatus = if ($sourceText -match $escaped) { 'source-referenced' } else { 'not-yet-source-verified' }
        })
    }
}

$report = [ordered]@{
    schemaVersion = 1
    generatedAtUtc = [DateTime]::UtcNow.ToString('o')
    scanner = 'ChineseRailOS LocalizationAudit 1.0'
    summary = [ordered]@{
        filesScanned = $sourceFiles.Count
        findings = $findings.Count
        allowlisted = $allowed.Count
        resources = $resources.Count
    }
    findings = @($findings)
    allowlisted = @($allowed)
    resources = @($resources)
}

$outputDirectory = Split-Path -Parent ([IO.Path]::GetFullPath($Output))
if (-not (Test-Path -LiteralPath $outputDirectory)) {
    New-Item -ItemType Directory -Path $outputDirectory | Out-Null
}
$report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $Output -Encoding utf8NoBOM
Write-Output "Localization audit: $($findings.Count) findings, $($allowed.Count) allowlisted; report: $Output"
if ($FailOnFindings -and $findings.Count -gt 0) { exit 2 }
