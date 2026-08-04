[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Manifest
)

$ErrorActionPreference = 'Stop'
$manifestPath = (Resolve-Path -LiteralPath $Manifest).Path
$packRoot = [IO.Path]::GetFullPath((Split-Path -Parent $manifestPath))
$rootPrefix = $packRoot.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
$document = Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json
$errors = [Collections.Generic.List[string]]::new()

function Require-Text($Object, [string] $Property, [string] $Context) {
    if ($null -eq $Object -or
        $null -eq $Object.PSObject.Properties[$Property] -or
        [string]::IsNullOrWhiteSpace([string]$Object.$Property)) {
        $script:errors.Add("$Context.$Property is required")
        return ''
    }
    return [string]$Object.$Property
}

if ($document.schemaVersion -ne 1) { $errors.Add('schemaVersion must be 1') }
$id = Require-Text $document 'id' 'manifest'
$locale = Require-Text $document 'locale' 'manifest'
$version = Require-Text $document 'version' 'manifest'
if ($id -and $id -notmatch '^[a-z0-9]+(?:[.-][a-z0-9]+)*$') { $errors.Add('manifest.id is invalid') }
if ($locale -and $locale -notmatch '^[a-z]{2,3}-[A-Z]{2}$') { $errors.Add('manifest.locale is invalid') }
if ($version -and $version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+(?:[-+][0-9A-Za-z.-]+)?$') { $errors.Add('manifest.version is invalid') }

foreach ($item in @(@{ value = $document.author; name = 'author' },
                     @{ value = $document.source; name = 'source' })) {
    $null = Require-Text $item.value 'name' $item.name
    $url = Require-Text $item.value 'url' $item.name
    if ($url -and -not [Uri]::IsWellFormedUriString($url, [UriKind]::Absolute)) {
        $errors.Add("$($item.name).url must be an absolute URI")
    }
}
$null = Require-Text $document.license 'spdxId' 'license'
$null = Require-Text $document.license 'name' 'license'
$licenseUrl = Require-Text $document.license 'url' 'license'
if ($licenseUrl -and -not [Uri]::IsWellFormedUriString($licenseUrl, [UriKind]::Absolute)) {
    $errors.Add('license.url must be an absolute URI')
}

$clips = @($document.clips)
if ($null -eq $document.clips -or $clips.Count -eq 0) { $errors.Add('clips must contain at least one entry') }
$keys = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$files = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$declaredResolvedFiles = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$extensions = @('.wav', '.mp3', '.ogg', '.flac')

foreach ($clip in $clips) {
    $key = Require-Text $clip 'key' 'clip'
    $relative = Require-Text $clip 'file' "clip[$key]"
    $expectedHash = Require-Text $clip 'sha256' "clip[$key]"
    if ($key -and $key -notmatch '^voice\.clip\.[a-z0-9_]+(?:\.[a-z0-9_]+)*$') {
        $errors.Add("clip key '$key' is invalid")
    }
    if ($key -and -not $keys.Add($key)) { $errors.Add("duplicate clip key: $key") }
    if ($relative -and -not $files.Add($relative.Replace('\', '/'))) {
        $errors.Add("duplicate clip file: $relative")
    }
    if ($expectedHash -and $expectedHash -cnotmatch '^[a-f0-9]{64}$') {
        $errors.Add("clip[$key].sha256 must be 64 lower-case hexadecimal characters")
    }
    if (-not $relative) { continue }

    $segments = $relative -split '[/\\]'
    if ([IO.Path]::IsPathRooted($relative) -or $relative.Contains(':') -or
        $segments -contains '..' -or $segments -contains '.' -or
        $segments -contains '') {
        $errors.Add("clip[$key].file is unsafe: $relative")
        continue
    }
    if ([IO.Path]::GetExtension($relative).ToLowerInvariant() -notin $extensions) {
        $errors.Add("clip[$key].file has an unsupported extension: $relative")
        continue
    }

    $candidate = [IO.Path]::GetFullPath((Join-Path $packRoot $relative))
    if (-not $candidate.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        $errors.Add("clip[$key].file escapes the pack directory: $relative")
        continue
    }
    if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) {
        $errors.Add("clip[$key].file does not exist: $relative")
        continue
    }
    $resolved = (Resolve-Path -LiteralPath $candidate).Path
    if (-not $resolved.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        $errors.Add("clip[$key].file resolves outside the pack directory: $relative")
        continue
    }
    $null = $declaredResolvedFiles.Add($resolved)
    if ($expectedHash) {
        $actualHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $resolved).Hash.ToLowerInvariant()
        if ($actualHash -cne $expectedHash) {
            $errors.Add("clip[$key] SHA256 mismatch: expected $expectedHash, got $actualHash")
        }
    }
}

foreach ($audio in Get-ChildItem -LiteralPath $packRoot -Recurse -File |
    Where-Object { $_.Extension.ToLowerInvariant() -in $extensions }) {
    $resolvedAudio = (Resolve-Path -LiteralPath $audio.FullName).Path
    if (-not $declaredResolvedFiles.Contains($resolvedAudio)) {
        $errors.Add("undeclared audio file: $([IO.Path]::GetRelativePath($packRoot, $audio.FullName))")
    }
}

if ($errors.Count -gt 0) {
    $errors | ForEach-Object { Write-Error $_ }
    exit 1
}

Write-Output "Voice pack valid: $id $version ($locale), $($clips.Count) clips."
