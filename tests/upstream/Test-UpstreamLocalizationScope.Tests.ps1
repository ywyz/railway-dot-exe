[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot "../..")).Path
$validator = Join-Path $repositoryRoot "tools/UpstreamLocalization/Test-UpstreamLocalizationScope.ps1"
$policy = Join-Path $repositoryRoot "tools/UpstreamLocalization/upstream-scope.json"
$pwsh = Join-Path $PSHOME "pwsh.exe"
if (-not (Test-Path -LiteralPath $pwsh)) {
    $pwsh = (Get-Command pwsh -ErrorAction Stop).Source
}

$testRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("ChineseRailOS-UpstreamScope-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $testRoot | Out-Null

function Invoke-TestGit {
    param([Parameter(Mandatory)][string[]]$Arguments)
    & git -C $testRoot @Arguments | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "git $($Arguments -join ' ') failed"
    }
}

function Invoke-Validator {
    param([Parameter(Mandatory)][string]$BaseRef)
    $output = & $pwsh -NoProfile -File $validator `
        -RepositoryRoot $testRoot -BaseRef $BaseRef -HeadRef HEAD -PolicyPath $policy 2>&1
    return [ordered]@{ exitCode = $LASTEXITCODE; output = ($output -join "`n") }
}

try {
    Invoke-TestGit @("init", "--initial-branch=main")
    Invoke-TestGit @("config", "user.email", "tests@example.invalid")
    Invoke-TestGit @("config", "user.name", "ChineseRailOS Tests")
    Set-Content -LiteralPath (Join-Path $testRoot "README.md") -Value "baseline" -Encoding UTF8
    Invoke-TestGit @("add", "README.md")
    Invoke-TestGit @("commit", "-m", "baseline")
    $baseline = (& git -C $testRoot rev-parse HEAD).Trim()

    Set-Content -LiteralPath (Join-Path $testRoot "Localization.h") -Value "// language-neutral localization loader" -Encoding UTF8
    Invoke-TestGit @("add", "Localization.h")
    Invoke-TestGit @("commit", "-m", "allowed localization change")
    $allowed = Invoke-Validator -BaseRef $baseline
    if ($allowed.exitCode -ne 0) {
        throw "Expected allowed candidate to pass:`n$($allowed.output)"
    }

    New-Item -ItemType Directory -Path (Join-Path $testRoot "Locales") | Out-Null
    Set-Content -LiteralPath (Join-Path $testRoot "Locales/zh-CN.json") -Value '{"menu.file":"文件"}' -Encoding UTF8
    Invoke-TestGit @("add", "Locales/zh-CN.json")
    Invoke-TestGit @("commit", "-m", "forbidden locale")
    $forbiddenPath = Invoke-Validator -BaseRef "HEAD~1"
    if ($forbiddenPath.exitCode -eq 0 -or $forbiddenPath.output -notmatch "forbidden-path") {
        throw "Expected zh-CN path to fail scope validation:`n$($forbiddenPath.output)"
    }

    Set-Content -LiteralPath (Join-Path $testRoot "Localization.h") -Value "// ChineseRailOS branded loader" -Encoding UTF8
    Invoke-TestGit @("add", "Localization.h")
    Invoke-TestGit @("commit", "-m", "forbidden brand")
    $forbiddenContent = Invoke-Validator -BaseRef "HEAD~1"
    if ($forbiddenContent.exitCode -eq 0 -or $forbiddenContent.output -notmatch "forbidden-added-content") {
        throw "Expected branded content to fail scope validation:`n$($forbiddenContent.output)"
    }

    Write-Host "PASS: upstream localization scope validator"
}
finally {
    $resolvedTemp = [System.IO.Path]::GetFullPath($testRoot)
    $resolvedSystemTemp = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath())
    if ($resolvedTemp.StartsWith($resolvedSystemTemp, [System.StringComparison]::OrdinalIgnoreCase) -and
        (Split-Path -Leaf $resolvedTemp) -like "ChineseRailOS-UpstreamScope-*") {
        Remove-Item -LiteralPath $resolvedTemp -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# Negative scope cases intentionally return non-zero; the test script itself
# succeeded once all assertions above completed.
$global:LASTEXITCODE = 0
