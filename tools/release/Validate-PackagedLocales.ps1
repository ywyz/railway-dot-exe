[CmdletBinding()]
param([Parameter(Mandatory)][string] $Locales)
$ErrorActionPreference = 'Stop'
$keyPattern = '^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)+$'
$tokenPattern = '\{(?<name>[A-Za-z][A-Za-z0-9_.-]*):(?<type>text|int|number|time|location)\}'

function Read-Locale([string] $Path) {
    $bytes = [IO.File]::ReadAllBytes($Path)
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xef -and $bytes[1] -eq 0xbb -and $bytes[2] -eq 0xbf) {
        throw "$Path`: UTF-8 BOM is not permitted"
    }
    $text = [Text.UTF8Encoding]::new($false, $true).GetString($bytes)
    $document = [Text.Json.JsonDocument]::Parse($text)
    try {
        if ($document.RootElement.ValueKind -ne [Text.Json.JsonValueKind]::Object) { throw "$Path`: root must be an object" }
        $result = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
        foreach ($property in $document.RootElement.EnumerateObject()) {
            if ($property.Name -notmatch $keyPattern) { throw "$Path`: invalid key '$($property.Name)'" }
            if ($property.Value.ValueKind -ne [Text.Json.JsonValueKind]::String) { throw "$Path`: '$($property.Name)' is not a string" }
            if (-not $result.TryAdd($property.Name, $property.Value.GetString())) { throw "$Path`: duplicate key '$($property.Name)'" }
        }
        $result
    }
    finally { $document.Dispose() }
}

function Get-Contract([string] $Value, [string] $Source) {
    $tokens = @([regex]::Matches($Value, $tokenPattern) | ForEach-Object {
        "$($_.Groups['name'].Value):$($_.Groups['type'].Value)"
    } | Sort-Object)
    $remainder = [regex]::Replace($Value, $tokenPattern, '').Replace('{{','').Replace('}}','')
    if ($remainder.Contains('{') -or $remainder.Contains('}')) { throw "$Source`: malformed placeholder" }
    $tokens -join '|'
}

$english = Read-Locale (Join-Path $Locales 'en-GB.json')
$chinese = Read-Locale (Join-Path $Locales 'zh-CN.json')
foreach ($key in $english.Keys) {
    if (-not $chinese.ContainsKey($key)) { throw "zh-CN missing key: $key" }
    if ((Get-Contract $english[$key] "en-GB:$key") -cne (Get-Contract $chinese[$key] "zh-CN:$key")) {
        throw "placeholder mismatch: $key"
    }
}
foreach ($key in $chinese.Keys) {
    if (-not $english.ContainsKey($key)) { throw "zh-CN unknown key: $key" }
}
Write-Output "Packaged locales passed: $($english.Count) keys."
