$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$audit = Join-Path $root 'tools\LocalizationAudit\Invoke-LocalizationAudit.ps1'
$temporary = Join-Path ([IO.Path]::GetTempPath()) ('rail-os-l10n-audit-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temporary | Out-Null
try {
    New-Item -ItemType Directory -Path (Join-Path $temporary 'Locales') | Out-Null
    Set-Content -LiteralPath (Join-Path $temporary 'Screen.cpp') -Encoding utf8NoBOM -Value @'
void Show() {
    Panel->Caption = L"Untranslated customer message";
    Panel->Caption = Localization->Text(L"screen.ready");
    // Panel->Caption = L"Retired customer message";
    Panel->Caption = LocalizedText(L"screen.ready", L"Ready");
}
'@
    Set-Content -LiteralPath (Join-Path $temporary 'Locales\en-GB.json') -Encoding utf8NoBOM -Value '{"screen.ready":"Ready"}'
    Set-Content -LiteralPath (Join-Path $temporary 'Locales\zh-CN.json') -Encoding utf8NoBOM -Value '{"screen.ready":"就绪"}'
    Set-Content -LiteralPath (Join-Path $temporary 'allowlist.json') -Encoding utf8NoBOM -Value '{"schemaVersion":1,"rules":[]}'
    $reportPath = Join-Path $temporary 'report.json'
    & $audit -Root $temporary -Output $reportPath -Allowlist (Join-Path $temporary 'allowlist.json')
    $report = Get-Content -Raw -LiteralPath $reportPath | ConvertFrom-Json
    if ($report.schemaVersion -ne 1 -or $report.summary.findings -ne 1) {
        throw 'Audit did not identify exactly one untranslated UI literal.'
    }
    $finding = $report.findings[0]
    if ($finding.source.file -ne 'Screen.cpp' -or
        $finding.text -ne 'Untranslated customer message' -or
        $finding.verificationStatus -ne 'needs-review') {
        throw 'Audit finding contract is incomplete.'
    }
    if (-not $report.resources[0].sourceReferencePresent) {
        throw 'Resource source-reference inventory was not generated.'
    }
    Write-Output 'Localization audit tests passed.'
}
finally {
    Remove-Item -LiteralPath $temporary -Recurse -Force -ErrorAction SilentlyContinue
}
