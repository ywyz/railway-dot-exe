[CmdletBinding()]
param(
    [string] $Locales
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Locales)) {
    $Locales = Join-Path $PSScriptRoot '..\..\Locales'
}
$keyPattern = '^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)+$'
$tokenPattern = '\{(?<name>[A-Za-z][A-Za-z0-9_.-]*):(?<type>text|int|number|time|location)\}'

function Read-Locale([string] $Path) {
    $bytes = [IO.File]::ReadAllBytes($Path)
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xef -and
        $bytes[1] -eq 0xbb -and $bytes[2] -eq 0xbf) {
        throw "$Path`: UTF-8 BOM is not permitted"
    }
    $utf8 = [Text.UTF8Encoding]::new($false, $true)
    $text = $utf8.GetString($bytes)
    $document = [Text.Json.JsonDocument]::Parse($text)
    try {
        if ($document.RootElement.ValueKind -ne [Text.Json.JsonValueKind]::Object) {
            throw "$Path`: root must be a JSON object"
        }
        $result = [Collections.Generic.Dictionary[string,string]]::new(
            [StringComparer]::Ordinal)
        foreach ($property in $document.RootElement.EnumerateObject()) {
            if (-not ($property.Name -match $keyPattern)) {
                throw "$Path`: unstable or invalid key '$($property.Name)'"
            }
            if ($property.Value.ValueKind -ne [Text.Json.JsonValueKind]::String) {
                throw "$Path`: $($property.Name) must contain a string"
            }
            if (-not $result.TryAdd($property.Name, $property.Value.GetString())) {
                throw "$Path`: duplicate key '$($property.Name)'"
            }
        }
        return $result
    }
    finally {
        $document.Dispose()
    }
}

function Get-PlaceholderContract([string] $Text, [string] $Source) {
    $items = [Collections.Generic.List[string]]::new()
    foreach ($match in [regex]::Matches($Text, $tokenPattern)) {
        $items.Add("$($match.Groups['name'].Value):$($match.Groups['type'].Value)")
    }
    $remainder = [regex]::Replace($Text, $tokenPattern, '').Replace('{{', '').Replace('}}', '')
    if ($remainder.Contains('{') -or $remainder.Contains('}')) {
        throw "$Source`: malformed placeholder"
    }
    $items.Sort([StringComparer]::Ordinal)
    return [string]::Join('|', $items)
}

$english = Read-Locale (Join-Path $Locales 'en-GB.json')
$chinese = Read-Locale (Join-Path $Locales 'zh-CN.json')
$errors = [Collections.Generic.List[string]]::new()

foreach ($key in $english.Keys) {
    if (-not $chinese.ContainsKey($key)) {
        $errors.Add("zh-CN missing key: $key")
        continue
    }
    try {
        $englishContract = Get-PlaceholderContract $english[$key] "en-GB:$key"
        $chineseContract = Get-PlaceholderContract $chinese[$key] "zh-CN:$key"
        if ($englishContract -cne $chineseContract) {
            $errors.Add("$key`: placeholder names/counts/types differ")
        }
    }
    catch {
        $errors.Add($_.Exception.Message)
    }
}
foreach ($key in $chinese.Keys) {
    if (-not $english.ContainsKey($key)) {
        $errors.Add("zh-CN unknown key: $key")
    }
}

# Core screens must obtain user-facing captions from locale resources.  This
# catches regressions where a DFM-era English caption is reintroduced directly
# into the timetable editor implementation.
$interfaceSource = Get-Content (Join-Path $PSScriptRoot '..\..\InterfaceUnit.cpp') -Raw
$coreEnglishLiterals = @(
    '"Select option or change entry"',
    '"No locations (listed when a railway with names is loaded)"',
    '"Conflict Analysis"',
    '"Expand Repeats"',
    '"Invert entry"',
    '"Syntax check"',
    '"Select an option from the File, Mode or Help menus"',
    '"Signals will be on the left hand side of the track"',
    '"Signals will be on the right hand side of the track"',
    '"Railway not ready for operation so unable to load as a .rly file.  Loading as a new railway under development"'
)
foreach ($literal in $coreEnglishLiterals) {
    if ($interfaceSource.Contains($literal)) {
        $errors.Add("hard-coded core timetable caption remains in InterfaceUnit.cpp: $literal")
    }
}

# Track validation is a core M1 flow, especially for imported .dev files. Keep
# its user-facing messages on the localization bridge rather than VCL's direct
# English-only ShowMessage path.
$trackSource = Get-Content (Join-Path $PSScriptRoot '..\..\TrackUnit.cpp') -Raw
$trackValidationLiterals = @(
    'ShowMessage("Gaps must be set before track can be validated")',
    'ShowMessage("Error in RepositionAndMapTrack during TryToConnectTrack',
    'ShowMessage("Please note: the following locations have no platforms',
    'ShowMessage("Please note: the following location has no platforms',
    'ShowMessage("Can''t have a track element adjacent to a continuation exit")',
    'ShowMessage("Can''t have an exit signal next to a level crossing',
    'ShowMessage("Can''t have points, crossover or signal next to buffers',
    'ShowMessage("Can''t have points, crossover, bridge or signal next to a continuation',
    'ShowMessage("Can''t have two same-direction signals adjacent',
    'ShowMessage("Bridge next to a signal',
    'ShowMessage("Can''t have two level crossings adjacent',
    'ShowMessage("Please note that more than one instance of " + NameBeingChecked'
)
foreach ($literal in $trackValidationLiterals) {
    if ($trackSource.Contains($literal)) {
        $errors.Add("hard-coded TrackUnit validation message remains: $literal")
    }
}

# Second-round runtime paths must call a localization bridge. English fallback
# text inside Localized* calls is intentional; these patterns only reject a
# direct user-visible sink whose second argument remains a literal.
$roundTwoChecks = @(
    @{ file = 'InterfaceUnit.cpp'; pattern = 'ShowMessage\("(?:Location name|One or more entries|Timetable is empty|The basic syntax)'; label = 'interface prompt' },
    @{ file = 'InterfaceUnit.cpp'; pattern = 'InfoPanel->Caption\s*=\s*"(?:PLATFORM NUMBERS|PORTAL DIRECTION|ROUTE CANCELLING|Timetable mode)'; label = 'information panel' },
    @{ file = 'TrackUnit.cpp'; pattern = '(?m)^(?!\s*//)[^\r\n]*StopTTClock(?:Unicode)?Message\([^,]+,\s*"(?:Can''t|Must select|Route and preferred|No forward|Unable to reach|Invalid green)'; label = 'route status' },
    @{ file = 'TrainUnit.cpp'; pattern = '(?m)^(?!\s*//)[^\r\n]*StopTTClock(?:Unicode)?Message\([^,]+,\s*HeadCode\s*\+\s*"(?: delayed| has suffered| failed to split|: A failed train)'; label = 'train operational status' }
)
foreach ($check in $roundTwoChecks) {
    $source = Get-Content (Join-Path $PSScriptRoot "..\..\$($check.file)") -Raw
    if ($source -match $check.pattern) {
        $errors.Add("hard-coded second-round $($check.label) remains in $($check.file)")
    }
}

# Localized status messages must remain UTF-16 through the VCL message sink.
# The legacy AnsiString entry point is retained for unconverted code, while a
# separately named method avoids overload ambiguity for narrow literals.
$trainHeader = Get-Content (Join-Path $PSScriptRoot '..\..\TrainUnit.h') -Raw
$trainSource = Get-Content (Join-Path $PSScriptRoot '..\..\TrainUnit.cpp') -Raw
if ($trainHeader -notmatch 'StopTTClockUnicodeMessage\(int Caller, const UnicodeString &Message\)' -or
    $trainSource -notmatch 'void TTrainController::StopTTClockUnicodeMessage[\s\S]*?ShowMessage\(Message\)') {
    $errors.Add('Unicode-safe timetable-clock message entry point is missing or bypasses Unicode VCL ShowMessage')
}
if ($trackSource -match 'AnsiString\s+LocalizedTrackStatus' -or
    $trainSource -match 'AnsiString\s+LocalizedTrainStatus') {
    $errors.Add('localized Track/Train status helper must not narrow Unicode text to AnsiString')
}
if ($trackSource -match 'StopTTClockMessage\([^;]*LocalizedTrackStatus' -or
    $trainSource -match 'StopTTClockMessage\([^;]*LocalizedTrainStatus') {
    $errors.Add('localized Track/Train status bypasses the Unicode timetable-clock message entry point')
}

# A focused model check for the runtime's per-entry English fallback contract.
$fallbackEnglish = 'Train {trainId:text} is {delay:int} minutes late.'
$damagedChinese = 'Train {trainId:text} has damaged token {delay:time}.'
if ((Get-PlaceholderContract $fallbackEnglish 'fallback:en') -ceq
    (Get-PlaceholderContract $damagedChinese 'fallback:zh')) {
    $errors.Add('damaged-entry fallback self-test failed')
}

if ($errors.Count -gt 0) {
    $errors | ForEach-Object { Write-Error $_ }
    exit 1
}

Write-Output "OK: $($english.Count) keys; UTF-8 JSON, key parity, placeholder contracts, fallback, and core-caption leakage verified."
