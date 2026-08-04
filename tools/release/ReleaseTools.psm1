Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-Sha256([string] $Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Get-PeArchitecture([string] $Path) {
    $stream = [IO.File]::OpenRead($Path)
    try {
        if ($stream.Length -lt 64) { throw "Not a PE file: $Path" }
        $reader = [IO.BinaryReader]::new($stream)
        if ($reader.ReadUInt16() -ne 0x5a4d) { throw "Not a PE file: $Path" }
        $stream.Position = 0x3c
        $peOffset = $reader.ReadUInt32()
        if ($peOffset + 6 -gt $stream.Length) { throw "Invalid PE header: $Path" }
        $stream.Position = $peOffset
        if ($reader.ReadUInt32() -ne 0x00004550) { throw "Invalid PE signature: $Path" }
        switch ($reader.ReadUInt16()) {
            0x014c { return 'Win32' }
            0x8664 { return 'Win64' }
            default { throw "Unsupported PE machine in $Path" }
        }
    }
    finally { $stream.Dispose() }
}

function ConvertFrom-TDumpImports([string[]] $Lines) {
    @($Lines | ForEach-Object {
        if ($_ -match '^\s*IMPORT:\s*([^=]+?)\s*=') {
            [IO.Path]::GetFileName($Matches[1].Trim([char[]]@(' ', [char]39, [char]34)))
        }
    } | Where-Object { $_ } | Sort-Object -Unique)
}

function Get-PeImportedModules([string] $Path) {
    $resolved = (Resolve-Path -LiteralPath $Path).Path
    $stream = [IO.File]::OpenRead($resolved)
    $reader = [IO.BinaryReader]::new($stream, [Text.Encoding]::ASCII, $true)
    try {
        if ($stream.Length -lt 256 -or $reader.ReadUInt16() -ne 0x5a4d) {
            throw "Not a PE file: $resolved"
        }
        $stream.Position = 0x3c
        $peOffset = [Int64]$reader.ReadUInt32()
        if ($peOffset -lt 0x40 -or $peOffset + 24 -gt $stream.Length) {
            throw "Invalid PE header offset: $resolved"
        }
        $stream.Position = $peOffset
        if ($reader.ReadUInt32() -ne 0x00004550) { throw "Invalid PE signature: $resolved" }
        $null = $reader.ReadUInt16() # machine
        $sectionCount = [int]$reader.ReadUInt16()
        $stream.Position += 12 # timestamp, symbols and symbol count
        $optionalSize = [int]$reader.ReadUInt16()
        $stream.Position += 2 # characteristics
        $optionalStart = $stream.Position
        if ($optionalStart + $optionalSize -gt $stream.Length) { throw "Truncated PE optional header: $resolved" }
        $magic = $reader.ReadUInt16()
        switch ($magic) {
            0x10b { $directoryOffset = 96; $imageBaseOffset = 28; $imageBaseWidth = 4 }
            0x20b { $directoryOffset = 112; $imageBaseOffset = 24; $imageBaseWidth = 8 }
            default { throw "Unsupported PE optional-header magic in $resolved" }
        }
        if ($optionalSize -lt $directoryOffset + (14 * 8)) {
            throw "PE optional header has no complete import directories: $resolved"
        }
        $stream.Position = $optionalStart + $imageBaseOffset
        $imageBase = if ($imageBaseWidth -eq 8) { $reader.ReadUInt64() } else { [UInt64]$reader.ReadUInt32() }
        $stream.Position = $optionalStart + $directoryOffset + 8
        $importRva = $reader.ReadUInt32(); $importSize = $reader.ReadUInt32()
        $stream.Position = $optionalStart + $directoryOffset + (13 * 8)
        $delayRva = $reader.ReadUInt32(); $delaySize = $reader.ReadUInt32()

        $sectionStart = $optionalStart + $optionalSize
        if ($sectionCount -lt 0 -or $sectionCount -gt 4096 -or
            $sectionStart + ([Int64]$sectionCount * 40) -gt $stream.Length) {
            throw "Invalid PE section table: $resolved"
        }
        $sections = [Collections.Generic.List[object]]::new()
        $stream.Position = $sectionStart
        for ($index = 0; $index -lt $sectionCount; $index++) {
            $null = $reader.ReadBytes(8)
            $virtualSize = [UInt64]$reader.ReadUInt32()
            $virtualAddress = [UInt64]$reader.ReadUInt32()
            $rawSize = [UInt64]$reader.ReadUInt32()
            $rawOffset = [UInt64]$reader.ReadUInt32()
            $stream.Position += 16
            $sections.Add([pscustomobject]@{
                VirtualAddress = $virtualAddress
                Span = [Math]::Max($virtualSize, $rawSize)
                RawSize = $rawSize
                RawOffset = $rawOffset
            })
        }

        $rvaToOffset = {
            param([UInt64] $Rva)
            foreach ($section in $sections) {
                if ($Rva -ge $section.VirtualAddress -and
                    $Rva -lt $section.VirtualAddress + $section.Span) {
                    $delta = $Rva - $section.VirtualAddress
                    if ($delta -ge $section.RawSize) { throw "PE RVA points outside raw section data: $Rva" }
                    $offset = $section.RawOffset + $delta
                    if ($offset -ge [UInt64]$stream.Length) { throw "PE RVA points outside the file: $Rva" }
                    return [Int64]$offset
                }
            }
            if ($Rva -lt [UInt64]$optionalStart) { return [Int64]$Rva }
            throw "PE RVA is not mapped by any section: $Rva"
        }
        $readAsciiZ = {
            param([UInt64] $Rva)
            $offset = & $rvaToOffset $Rva
            $stream.Position = $offset
            $bytes = [Collections.Generic.List[byte]]::new()
            while ($bytes.Count -lt 1024 -and $stream.Position -lt $stream.Length) {
                $value = $reader.ReadByte()
                if ($value -eq 0) { break }
                if ($value -lt 0x20 -or $value -gt 0x7e) { throw "PE import name is not printable ASCII at RVA $Rva" }
                $bytes.Add($value)
            }
            if ($bytes.Count -eq 0 -or $bytes.Count -ge 1024) { throw "Invalid PE import name at RVA $Rva" }
            [Text.Encoding]::ASCII.GetString($bytes.ToArray())
        }
        $modules = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $readDirectory = {
            param([UInt32] $DirectoryRva, [UInt32] $DirectorySize, [int] $DescriptorSize, [int] $NameOffset, [bool] $DelayLoad)
            if ($DirectoryRva -eq 0) { return }
            $directoryFileOffset = & $rvaToOffset ([UInt64]$DirectoryRva)
            $maximum = if ($DirectorySize -ge $DescriptorSize) {
                [Math]::Min(4096, [int]($DirectorySize / $DescriptorSize) + 1)
            } else { 4096 }
            for ($descriptor = 0; $descriptor -lt $maximum; $descriptor++) {
                $descriptorOffset = $directoryFileOffset + ([Int64]$descriptor * $DescriptorSize)
                if ($descriptorOffset + $DescriptorSize -gt $stream.Length) { throw "Truncated PE import descriptor" }
                $stream.Position = $descriptorOffset
                $first = $reader.ReadUInt32()
                $stream.Position = $descriptorOffset + $NameOffset
                [UInt64]$nameRva = $reader.ReadUInt32()
                if ($first -eq 0 -and $nameRva -eq 0) { break }
                if ($DelayLoad -and (($first -band 1) -eq 0)) {
                    if ($nameRva -lt $imageBase) { throw "Invalid delay-import virtual address" }
                    $nameRva -= $imageBase
                }
                if ($nameRva -eq 0) { continue }
                $name = & $readAsciiZ $nameRva
                if ([IO.Path]::GetFileName($name) -cne $name) { throw "Unsafe PE import module name: $name" }
                [void]$modules.Add($name)
            }
        }
        & $readDirectory $importRva $importSize 20 12 $false
        & $readDirectory $delayRva $delaySize 32 4 $true
        @($modules | Sort-Object)
    }
    finally {
        $reader.Dispose()
        $stream.Dispose()
    }
}

function Invoke-TDumpImports([string] $TdumpPath, [string] $BinaryPath) {
    if (-not (Test-Path -LiteralPath $TdumpPath -PathType Leaf)) {
        throw "tdump not found: $TdumpPath"
    }
    $output = & $TdumpPath -em $BinaryPath 2>&1
    $tdumpExitCode = $LASTEXITCODE
    $tdumpModules = @(ConvertFrom-TDumpImports @($output))
    $peModules = @(Get-PeImportedModules $BinaryPath)
    if ($tdumpExitCode -ne 0) {
        Write-Warning "tdump exited with $tdumpExitCode for '$BinaryPath'; using the validated PE import table."
    }
    $combined = @($tdumpModules + $peModules | Sort-Object -Unique)
    if ($combined.Count -eq 0) { throw "No imports could be read from $BinaryPath" }
    $combined
}

function New-RedistFileIndex([string] $RedistDirectory) {
    $index = [Collections.Generic.Dictionary[string,Collections.Generic.List[IO.FileInfo]]]::new(
        [StringComparer]::OrdinalIgnoreCase)
    foreach ($file in @(Get-ChildItem -LiteralPath $RedistDirectory -Recurse -File)) {
        $matches = $null
        if (-not $index.TryGetValue($file.Name, [ref]$matches)) {
            $matches = [Collections.Generic.List[IO.FileInfo]]::new()
            $index.Add($file.Name, $matches)
        }
        $matches.Add($file)
    }
    $index
}

function Find-UniqueRedistFile {
    param(
        [Parameter(Mandatory)][string] $RedistDirectory,
        [Parameter(Mandatory)][string] $Name,
        [Collections.Generic.Dictionary[string,Collections.Generic.List[IO.FileInfo]]] $Index
    )
    $indexedMatches = $null
    if ($null -eq $Index) {
        $matches = @(Get-ChildItem -LiteralPath $RedistDirectory -Recurse -File |
            Where-Object { $_.Name -ieq $Name })
    }
    elseif ($Index.TryGetValue($Name, [ref]$indexedMatches)) {
        $matches = @($indexedMatches)
    }
    else { $matches = @() }
    if ($matches.Count -eq 0) { return $null }
    if ($matches.Count -gt 1) {
        $hashes = @($matches | ForEach-Object { Get-Sha256 $_.FullName } | Sort-Object -Unique)
        if ($hashes.Count -gt 1) {
            throw "Ambiguous Redist dependency '$Name': $($matches.FullName -join ', ')"
        }
    }
    $matches | Sort-Object { $_.FullName.Length } | Select-Object -First 1
}

function Test-IsEmbarcaderoRuntimeName([string] $Name) {
    $Name -match '(?i)\.bpl$|290(?:mt)?\.dll$|^borlndmm\.dll$|^cc(?:32c|64)290(?:mt)?\.dll$'
}

function Resolve-RedistDependencies {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $Executable,
        [Parameter(Mandatory)][string] $RedistDirectory,
        [Parameter(Mandatory)][string] $TdumpPath
    )
    $redistRoot = (Resolve-Path -LiteralPath $RedistDirectory).Path.TrimEnd('\')
    $redistIndex = New-RedistFileIndex $redistRoot
    $queue = [Collections.Generic.Queue[string]]::new()
    $queue.Enqueue((Resolve-Path -LiteralPath $Executable).Path)
    $visited = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $resolved = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::OrdinalIgnoreCase)
    $system = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)

    while ($queue.Count -gt 0) {
        $binary = $queue.Dequeue()
        if (-not $visited.Add($binary)) { continue }
        foreach ($name in (Invoke-TDumpImports $TdumpPath $binary)) {
            if ($resolved.ContainsKey($name)) { continue }
            $file = Find-UniqueRedistFile -RedistDirectory $redistRoot -Name $name -Index $redistIndex
            if ($null -ne $file) {
                $resolved.Add($name, $file)
                $queue.Enqueue($file.FullName)
            }
            elseif (Test-IsEmbarcaderoRuntimeName $name) {
                throw "Imported Embarcadero runtime '$name' is absent from $redistRoot"
            }
            else { [void]$system.Add($name) }
        }
    }
    [pscustomobject]@{
        RuntimeFiles = @($resolved.Values | Sort-Object Name)
        ExternalSystemModules = @($system | Sort-Object)
    }
}

function Get-ReleaseBoundaryViolations {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $Path,
        [string[]] $RelativeFiles,
        [string] $RuntimeManifestPath
    )
    $root = (Resolve-Path -LiteralPath $Path).Path
    if ($null -eq $RelativeFiles) {
        $RelativeFiles = @(Get-ChildItem -LiteralPath $root -Recurse -File | ForEach-Object {
            [IO.Path]::GetRelativePath($root, $_.FullName).Replace('\','/')
        })
    }
    $allowedRuntime = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    if ($RuntimeManifestPath -and (Test-Path -LiteralPath $RuntimeManifestPath)) {
        $manifest = Get-Content -LiteralPath $RuntimeManifestPath -Raw | ConvertFrom-Json
        foreach ($item in @($manifest.runtimeFiles)) { [void]$allowedRuntime.Add([string]$item.name) }
    }
    $violations = [Collections.Generic.List[string]]::new()
    foreach ($relative in $RelativeFiles) {
        $normalized = $relative.Replace('\','/').TrimStart('/')
        $name = [IO.Path]::GetFileName($normalized)
        $extension = [IO.Path]::GetExtension($normalized)
        if ($extension -match '(?i)^\.(bytes|dev|rly|ttb)$') {
            $violations.Add("map/timetable artifact: $normalized")
        }
        if ($normalized -match '(?i)(^|/)(steamapps|workshop|content[/\\]1124180)(/|$)') {
            $violations.Add("Workshop content path: $normalized")
        }
        if ($extension -match '(?i)^\.(wav|mp3|ogg|flac|m4a|aac)$') {
            $sidecar = Join-Path $root ($normalized + '.license.json')
            if (-not (Test-Path -LiteralPath $sidecar -PathType Leaf)) {
                $violations.Add("unlicensed audio (missing .license.json sidecar): $normalized")
            }
            else {
                try {
                    $license = Get-Content -LiteralPath $sidecar -Raw | ConvertFrom-Json
                    if ($license.redistributionAllowed -ne $true -or
                        [string]::IsNullOrWhiteSpace([string]$license.spdxLicense) -or
                        [string]::IsNullOrWhiteSpace([string]$license.copyright) -or
                        [string]::IsNullOrWhiteSpace([string]$license.source)) {
                        $violations.Add("incomplete/non-redistributable audio license: $normalized")
                    }
                }
                catch { $violations.Add("invalid audio license sidecar: $normalized") }
            }
        }
        if ($extension -match '(?i)^\.(dll|bpl)$' -and
            (-not $allowedRuntime.Contains($name) -or $normalized.Contains('/'))) {
            $violations.Add("DLL/BPL absent from generated root Redist manifest: $normalized")
        }
    }
    @($violations)
}

function Test-Sha256Manifest([string] $PackageDirectory) {
    $manifestPath = Join-Path $PackageDirectory 'SHA256SUMS.txt'
    $listed = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($line in [IO.File]::ReadAllLines($manifestPath)) {
        if ($line -notmatch '^([0-9a-f]{64})  (.+)$') { throw "Invalid SHA256 manifest line: $line" }
        $relative = $Matches[2]
        if ([IO.Path]::IsPathRooted($relative) -or $relative -match '(^|/)\.\.(/|$)' -or
            -not $listed.Add($relative)) { throw "Unsafe or duplicate SHA256 path: $relative" }
        $path = Join-Path $PackageDirectory $relative
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "SHA256 manifest references missing file: $relative" }
        if ((Get-Sha256 $path) -cne $Matches[1]) { throw "SHA256 mismatch: $relative" }
    }
    $actual = @(Get-ChildItem -LiteralPath $PackageDirectory -Recurse -File |
        Where-Object { $_.FullName -ne $manifestPath } | ForEach-Object {
            [IO.Path]::GetRelativePath($PackageDirectory, $_.FullName).Replace('\','/')
        } | Sort-Object)
    if (($actual -join "`n") -cne (@($listed | Sort-Object) -join "`n")) {
        throw 'SHA256 manifest does not cover every package file exactly once.'
    }
}

function Test-PackagedLocales([string] $LocalesDirectory) {
    $utf8 = [Text.UTF8Encoding]::new($false, $true)
    $resources = @{}
    foreach ($name in @('en-GB.json','zh-CN.json')) {
        $path = Join-Path $LocalesDirectory $name
        $bytes = [IO.File]::ReadAllBytes($path)
        if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xef -and $bytes[1] -eq 0xbb -and $bytes[2] -eq 0xbf) {
            throw "$name contains a UTF-8 BOM."
        }
        $resources[$name] = $utf8.GetString($bytes) | ConvertFrom-Json -AsHashtable
    }
    $english = $resources['en-GB.json']; $chinese = $resources['zh-CN.json']
    $englishKeys = @($english.Keys | Sort-Object)
    $chineseKeys = @($chinese.Keys | Sort-Object)
    if (($englishKeys -join "`n") -cne ($chineseKeys -join "`n")) {
        throw 'Packaged locale key sets differ.'
    }
    $tokenPattern = '\{[A-Za-z][A-Za-z0-9_.-]*:(?:text|int|number|time|location)\}'
    foreach ($key in $englishKeys) {
        $enTokens = @([regex]::Matches([string]$english[$key], $tokenPattern) |
            ForEach-Object { $_.Value } | Sort-Object)
        $zhTokens = @([regex]::Matches([string]$chinese[$key], $tokenPattern) |
            ForEach-Object { $_.Value } | Sort-Object)
        if (($enTokens -join "`n") -cne ($zhTokens -join "`n")) {
            throw "Packaged locale placeholder mismatch: $key"
        }
    }
}

function Assert-ReleasePackage {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $PackageDirectory)
    $required = @(
        'ChineseRailOS.exe', 'LICENSE', 'SOURCE.txt', 'VERSION.json', 'SHA256SUMS.txt',
        'RUNTIME-DEPENDENCIES.json', 'Locales/en-GB.json', 'Locales/zh-CN.json',
        'Docs/BUILDING_CHINESE_COMMUNITY_EDITION.md',
        'Docs/ACCEPTANCE_TEST_PLAN_ZH_CN.md', 'Docs/BUG_REPORT_TEMPLATE_ZH_CN.md',
        'Docs/QUICK_START_ZH_CN.md', 'Docs/LOCALIZATION.md', 'Docs/VOICE_SERVICE.md',
        'Docs/THIRD_PARTY_NOTICES.md', 'Docs/WINDOWS_SERVER_TEST_ZH_CN.md'
    )
    foreach ($item in $required) {
        if (-not (Test-Path -LiteralPath (Join-Path $PackageDirectory $item) -PathType Leaf)) {
            throw "Release package is missing $item"
        }
    }
    $localeScript = Join-Path $PackageDirectory 'tests/localization/Validate-Locales.ps1'
    if (-not (Test-Path -LiteralPath $localeScript)) {
        throw 'Release package is missing its locale validator source.'
    }
    Test-PackagedLocales (Join-Path $PackageDirectory 'Locales')
    $runtimeManifest = Join-Path $PackageDirectory 'RUNTIME-DEPENDENCIES.json'
    $runtime = Get-Content -LiteralPath $runtimeManifest -Raw | ConvertFrom-Json
    $version = Get-Content -LiteralPath (Join-Path $PackageDirectory 'VERSION.json') -Raw | ConvertFrom-Json
    if ($runtime.bdsVersion -cne '23.0' -or $runtime.architecture -cne $version.architecture -or
        (Get-PeArchitecture (Join-Path $PackageDirectory 'ChineseRailOS.exe')) -cne $version.architecture) {
        throw 'Version, PE architecture, or BDS 23 runtime inventory does not agree.'
    }
    $runtimeNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($item in @($runtime.runtimeFiles)) {
        if (-not $runtimeNames.Add([string]$item.name) -or
            [IO.Path]::GetFileName([string]$item.name) -cne [string]$item.name -or
            [string]$item.name -notmatch '(?i)\.(dll|bpl)$' -or
            [string]$item.redistRelativePath -match '(^|[/\\])\.\.([/\\]|$)|(^|[/\\])bin([/\\]|$)') {
            throw "Runtime manifest contains a non-Redist path: $($item.redistRelativePath)"
        }
        $runtimeFile = Join-Path $PackageDirectory ([string]$item.name)
        if (-not (Test-Path -LiteralPath $runtimeFile -PathType Leaf) -or
            (Get-Sha256 $runtimeFile) -cne [string]$item.sha256) {
            throw "Runtime manifest hash mismatch: $($item.name)"
        }
    }
    $runtimeClosure = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $binaryQueue = [Collections.Generic.Queue[string]]::new()
    $binaryQueue.Enqueue((Join-Path $PackageDirectory 'ChineseRailOS.exe'))
    $visitedBinaries = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    while ($binaryQueue.Count -gt 0) {
        $binary = $binaryQueue.Dequeue()
        if (-not $visitedBinaries.Add($binary)) { continue }
        foreach ($import in @(Get-PeImportedModules $binary)) {
            if ($runtimeNames.Contains($import)) {
                [void]$runtimeClosure.Add($import)
                $binaryQueue.Enqueue((Join-Path $PackageDirectory $import))
            }
            elseif (Test-IsEmbarcaderoRuntimeName $import) {
                throw "Imported Embarcadero runtime is missing from the package manifest: $import"
            }
        }
    }
    if ($runtimeClosure.Count -ne $runtimeNames.Count) {
        $unused = @($runtimeNames | Where-Object { -not $runtimeClosure.Contains($_) } | Sort-Object)
        throw "Runtime manifest contains files outside the executable dependency closure: $($unused -join ', ')"
    }
    Test-Sha256Manifest $PackageDirectory
    $violations = @(Get-ReleaseBoundaryViolations -Path $PackageDirectory -RuntimeManifestPath $runtimeManifest)
    if ($violations.Count -gt 0) { throw "Release boundary violations:`n$($violations -join "`n")" }
}

function Test-SafeRelativeReleasePath([string] $Path) {
    -not [string]::IsNullOrWhiteSpace($Path) -and
        -not [IO.Path]::IsPathRooted($Path) -and
        -not $Path.Contains('\') -and
        -not ($Path -match '(^|/)\.\.(/|$)|(^|/)\.(/|$)|:|\x00') -and
        -not $Path.StartsWith('/')
}

function Assert-ChineseRailOSMapPack {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $PackageDirectory)
    foreach ($required in @('MAP-PACK-MANIFEST.json','README_ZH_CN.txt','SHA256SUMS.txt')) {
        if (-not (Test-Path -LiteralPath (Join-Path $PackageDirectory $required) -PathType Leaf)) {
            throw "Map package is missing $required"
        }
    }
    $manifest = Get-Content -LiteralPath (Join-Path $PackageDirectory 'MAP-PACK-MANIFEST.json') -Raw | ConvertFrom-Json
    if ($manifest.schemaVersion -ne 1 -or $manifest.redistributionAllowed -ne $true -or
        [string]$manifest.packId -notmatch '^[a-z0-9]+(?:-[a-z0-9]+)*$' -or
        [string]$manifest.version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+(?:[-+][0-9A-Za-z.-]+)?$' -or
        [string]::IsNullOrWhiteSpace([string]$manifest.title) -or
        [string]::IsNullOrWhiteSpace([string]$manifest.copyright) -or
        [string]::IsNullOrWhiteSpace([string]$manifest.license) -or
        [string]::IsNullOrWhiteSpace([string]$manifest.source) -or
        [string]::IsNullOrWhiteSpace([string]$manifest.permissionEvidence)) {
        throw 'Map package has incomplete identity or redistribution evidence.'
    }
    $files = @($manifest.files)
    if ($files.Count -eq 0) { throw 'Map package manifest contains no files.' }
    $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $railwayCount = 0
    foreach ($item in $files) {
        $relative = [string]$item.path
        if (-not (Test-SafeRelativeReleasePath $relative) -or -not $paths.Add($relative) -or
            [string]::IsNullOrWhiteSpace([string]$item.displayName) -or
            [string]$item.sha256 -notmatch '^[0-9a-f]{64}$') {
            throw "Unsafe or incomplete map-pack entry: $relative"
        }
        $extension = [IO.Path]::GetExtension($relative)
        if ($extension -notmatch '(?i)^\.(rly|ttb)$') { throw "Unsupported map-pack file type: $relative" }
        if ($extension -ieq '.rly') { $railwayCount++ }
        $packaged = Join-Path $PackageDirectory ("Maps/" + $relative)
        if (-not (Test-Path -LiteralPath $packaged -PathType Leaf) -or
            (Get-Sha256 $packaged) -cne [string]$item.sha256) {
            throw "Map-pack file hash mismatch: $relative"
        }
    }
    if ($railwayCount -eq 0) { throw 'Map package must contain at least one operational .rly file.' }
    $expected = @('MAP-PACK-MANIFEST.json','README_ZH_CN.txt','SHA256SUMS.txt') +
        @($files | ForEach-Object { "Maps/$([string]$_.path)" })
    $actual = @(Get-ChildItem -LiteralPath $PackageDirectory -Recurse -File | ForEach-Object {
        [IO.Path]::GetRelativePath($PackageDirectory, $_.FullName).Replace('\','/')
    })
    if ((@($expected | Sort-Object) -join "`n") -cne (@($actual | Sort-Object) -join "`n")) {
        throw 'Map package contains undeclared files.'
    }
    foreach ($relative in $actual) {
        if ($relative -match '(?i)\.bytes$|\.dev$|(^|/)(steamapps|workshop)(/|$)|\.(dll|bpl|wav|mp3|ogg|flac)$') {
            throw "Forbidden content in map package: $relative"
        }
    }
    Test-Sha256Manifest $PackageDirectory
    $manifest
}

function Assert-RailRouteConverterPackage {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string] $PackageDirectory)
    $required = @(
        'RailRouteConverter.Cli.exe','RailRouteConverter.Cli.dll',
        'RailRouteConverter.Cli.deps.json','RailRouteConverter.Cli.runtimeconfig.json',
        'coreclr.dll','hostfxr.dll','hostpolicy.dll','LICENSE','README.md',
        'CONVERTER-VERSION.json','SHA256SUMS.txt'
    )
    foreach ($item in $required) {
        if (-not (Test-Path -LiteralPath (Join-Path $PackageDirectory $item) -PathType Leaf)) {
            throw "Self-contained converter package is missing $item"
        }
    }
    $identity = Get-Content -LiteralPath (Join-Path $PackageDirectory 'CONVERTER-VERSION.json') -Raw | ConvertFrom-Json
    if ($identity.product -cne 'ChineseRailOS RailRouteConverter' -or
        [string]$identity.version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+(?:[-+][0-9A-Za-z.-]+)?$' -or
        [string]$identity.commit -notmatch '^[0-9a-f]{40}$' -or
        $identity.runtimeIdentifier -cne 'win-x64' -or $identity.selfContained -ne $true -or
        (Get-PeArchitecture (Join-Path $PackageDirectory 'RailRouteConverter.Cli.exe')) -cne 'Win64') {
        throw 'Self-contained converter package identity is invalid.'
    }
    foreach ($file in @(Get-ChildItem -LiteralPath $PackageDirectory -Recurse -File)) {
        $relative = [IO.Path]::GetRelativePath($PackageDirectory, $file.FullName).Replace('\','/')
        if ($relative -match '(?i)\.(bytes|dev|rly|ttb|wav|mp3|ogg|flac|pdb)$|(^|/)(steamapps|workshop)(/|$)') {
            throw "Forbidden file in converter package: $relative"
        }
    }
    Test-Sha256Manifest $PackageDirectory
    $identity
}

function Expand-SafeReleaseZip {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $ZipPath,
        [Parameter(Mandatory)][string] $DestinationDirectory,
        [Int64] $MaximumExpandedBytes = 4GB,
        [int] $MaximumEntries = 100000
    )
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    New-Item -ItemType Directory -Path $DestinationDirectory -Force | Out-Null
    $destinationRoot = [IO.Path]::GetFullPath($DestinationDirectory).TrimEnd('\')
    $archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $ZipPath).Path)
    try {
        if ($archive.Entries.Count -gt $MaximumEntries) { throw 'Release archive has too many entries.' }
        [Int64]$total = 0
        foreach ($entry in $archive.Entries) {
            $total += $entry.Length
            if ($total -gt $MaximumExpandedBytes) { throw 'Release archive exceeds the expanded-size limit.' }
            $relative = $entry.FullName.Replace('\','/')
            if (-not (Test-SafeRelativeReleasePath $relative.TrimEnd('/'))) {
                throw "Unsafe release archive entry: $relative"
            }
            $unixType = (($entry.ExternalAttributes -shr 16) -band 0xf000)
            if ($unixType -eq 0xa000) { throw "Symbolic links are forbidden in release archives: $relative" }
            $target = [IO.Path]::GetFullPath((Join-Path $destinationRoot $relative))
            if (-not $target.StartsWith($destinationRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
                throw "Release archive entry escapes extraction root: $relative"
            }
            if ($relative.EndsWith('/')) { New-Item -ItemType Directory -Path $target -Force | Out-Null; continue }
            $parent = Split-Path -Parent $target
            New-Item -ItemType Directory -Path $parent -Force | Out-Null
            $input = $entry.Open(); $output = [IO.File]::Open($target, [IO.FileMode]::CreateNew)
            try { $input.CopyTo($output) }
            finally { $output.Dispose(); $input.Dispose() }
        }
    }
    finally { $archive.Dispose() }
}

function Write-Sha256Manifest([string] $PackageDirectory) {
    $manifestPath = Join-Path $PackageDirectory 'SHA256SUMS.txt'
    $lines = @(Get-ChildItem -LiteralPath $PackageDirectory -Recurse -File |
        Where-Object { $_.FullName -ne $manifestPath } |
        Sort-Object FullName | ForEach-Object {
            $relative = [IO.Path]::GetRelativePath($PackageDirectory, $_.FullName).Replace('\','/')
            "$(Get-Sha256 $_.FullName)  $relative"
        })
    [IO.File]::WriteAllLines($manifestPath, $lines, [Text.UTF8Encoding]::new($false))
}

function New-DeterministicZip {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $PackageDirectory,
        [Parameter(Mandatory)][string] $DestinationPath,
        [Parameter(Mandatory)][DateTimeOffset] $Timestamp
    )
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $fixed = $Timestamp
    if ($fixed.Year -lt 1980) { $fixed = [DateTimeOffset]::new(1980,1,1,0,0,0,[TimeSpan]::Zero) }
    $stream = [IO.File]::Open($DestinationPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create, $false)
        try {
            $rootName = Split-Path -Leaf $PackageDirectory
            foreach ($file in @(Get-ChildItem -LiteralPath $PackageDirectory -Recurse -File | Sort-Object FullName)) {
                $relative = [IO.Path]::GetRelativePath($PackageDirectory, $file.FullName).Replace('\','/')
                $entry = $archive.CreateEntry("$rootName/$relative", [IO.Compression.CompressionLevel]::Optimal)
                $entry.LastWriteTime = $fixed
                $input = [IO.File]::OpenRead($file.FullName)
                $output = $entry.Open()
                try { $input.CopyTo($output) }
                finally { $output.Dispose(); $input.Dispose() }
            }
        }
        finally { $archive.Dispose() }
    }
    finally { $stream.Dispose() }
}

Export-ModuleMember -Function *
