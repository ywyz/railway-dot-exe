$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$validator = Join-Path $root 'tools\VoicePack\Test-VoicePack.ps1'
$temporary = Join-Path ([IO.Path]::GetTempPath()) ('rail-os-voice-pack-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temporary | Out-Null

function Write-Manifest([string] $Path, [object[]] $Clips) {
    [ordered]@{
        schemaVersion = 1
        id = 'tests.zh-cn'
        locale = 'zh-CN'
        version = '1.0.0'
        author = @{ name = 'Test author'; url = 'https://example.invalid/author' }
        source = @{ name = 'Test source'; url = 'https://example.invalid/source' }
        license = @{ spdxId = 'CC0-1.0'; name = 'CC0 1.0'; url = 'https://creativecommons.org/publicdomain/zero/1.0/' }
        clips = $Clips
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $Path -Encoding utf8NoBOM
}

function Assert-Fails([string] $ManifestPath, [string] $Name) {
    & pwsh -NoProfile -File $validator -Manifest $ManifestPath *> $null
    if ($LASTEXITCODE -eq 0) { throw "Expected validator failure: $Name" }
}

try {
    $clipPath = Join-Path $temporary 'clip.wav'
    [IO.File]::WriteAllBytes($clipPath, [byte[]](1, 2, 3, 4, 5))
    $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $clipPath).Hash.ToLowerInvariant()
    $manifest = Join-Path $temporary 'manifest.json'
    $validClip = @{ key = 'voice.clip.train.entered_area'; file = 'clip.wav'; sha256 = $hash }
    Write-Manifest $manifest @($validClip)
    & pwsh -NoProfile -File $validator -Manifest $manifest
    if ($LASTEXITCODE -ne 0) { throw 'Valid pack was rejected.' }

    Write-Manifest $manifest @($validClip, @{ key = $validClip.key; file = 'other.wav'; sha256 = $hash })
    Assert-Fails $manifest 'duplicate key'

    Write-Manifest $manifest @(@{ key = $validClip.key; file = '..\clip.wav'; sha256 = $hash })
    Assert-Fails $manifest 'path traversal'

    Write-Manifest $manifest @(@{ key = $validClip.key; file = 'clip.wav'; sha256 = ('0' * 64) })
    Assert-Fails $manifest 'hash mismatch'

    [IO.File]::WriteAllBytes((Join-Path $temporary 'undeclared.wav'), [byte[]](9))
    Write-Manifest $manifest @($validClip)
    Assert-Fails $manifest 'undeclared audio'

    Write-Output 'Voice-pack validator tests passed.'
}
finally {
    Remove-Item -LiteralPath $temporary -Recurse -Force -ErrorAction SilentlyContinue
}

# Assert-Fails intentionally runs validators that return non-zero. Do not leak
# the last expected child-process result into callers such as the release gate.
$global:LASTEXITCODE = 0
