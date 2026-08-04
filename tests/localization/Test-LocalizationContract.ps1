[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
$root = (Resolve-Path (Join-Path $PSScriptRoot "../..")).Path
$localePath = Join-Path $root "Locales/en-GB.json"
$locale = Get-Content -LiteralPath $localePath -Raw -Encoding UTF8 | ConvertFrom-Json -AsHashtable

$requiredKeys = @(
    "meta.locale", "meta.name", "menu.file", "menu.mode", "menu.edit",
    "menu.information", "menu.images", "menu.help", "menu.language"
)
foreach ($key in $requiredKeys) {
    if (-not $locale.ContainsKey($key) -or $locale[$key] -isnot [string] -or
        [string]::IsNullOrWhiteSpace($locale[$key])) {
        throw "Missing or invalid en-GB key: $key"
    }
}
if ($locale["meta.locale"] -ne "en-GB") {
    throw "en-GB filename and meta.locale must agree"
}

$header = Get-Content -LiteralPath (Join-Path $root "Localization.h") -Raw
$source = Get-Content -LiteralPath (Join-Path $root "Localization.cpp") -Raw
$interface = Get-Content -LiteralPath (Join-Path $root "InterfaceUnit.cpp") -Raw
$project = Get-Content -LiteralPath (Join-Path $root "railway.cbproj") -Raw

$contracts = [ordered]@{
    utf8 = $source -match 'TEncoding::UTF8'
    englishFallback = $source -match 'FActive = FEnglish'
    safeLocaleName = $source -match 'IsSafeLocaleName'
    placeholderCompatibility = $source -match 'IsTranslationCompatible'
    discoveryApi = $header -match 'AvailableLocales'
    languageMenu = $interface -match 'BuildLanguageMenu'
    persistenceRead = $interface -match 'Locale ='
    persistenceWrite = $interface -match 'ConfigFile << AnsiString\("Locale ="\)'
    projectSource = $project -match 'CppCompile Include="Localization\.cpp"'
}
foreach ($entry in $contracts.GetEnumerator()) {
    if (-not $entry.Value) {
        throw "Missing localization contract: $($entry.Key)"
    }
}

Write-Host "PASS: language-neutral localization contract ($($locale.Count) English keys)"
