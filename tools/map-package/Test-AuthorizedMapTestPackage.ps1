[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$ZipPath,
    [string]$ExpectedZipSha256,
    [string]$ConverterCliProject,
    [switch]$SkipConverterRead
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$zipFullPath = [IO.Path]::GetFullPath($ZipPath)
if (-not [IO.File]::Exists($zipFullPath)) {
    throw "Package ZIP was not found: $zipFullPath"
}
if ((Get-Item -LiteralPath $zipFullPath).Length -gt 128MB) {
    throw 'Package ZIP exceeds the 128 MiB verification limit.'
}
if ([string]::IsNullOrWhiteSpace($ConverterCliProject)) {
    $ConverterCliProject = Join-Path (Split-Path $PSScriptRoot -Parent) 'RailRouteConverter\src\RailRouteConverter.Cli\RailRouteConverter.Cli.csproj'
}

function Get-Sha256File([string]$Path) {
    $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    try {
        return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)).ToLowerInvariant()
    }
    finally {
        $stream.Dispose()
    }
}

$zipHash = Get-Sha256File $zipFullPath
if (-not [string]::IsNullOrWhiteSpace($ExpectedZipSha256) -and
    $zipHash -ne $ExpectedZipSha256.ToLowerInvariant()) {
    throw "ZIP SHA-256 mismatch: expected $ExpectedZipSha256; actual $zipHash"
}

$temporaryRoot = Join-Path ([IO.Path]::GetTempPath()) ('ChineseRailOS-map-package-verify-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($temporaryRoot) | Out-Null
$temporaryPrefix = [IO.Path]::GetFullPath($temporaryRoot).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar

function Resolve-SafePackagePath([string]$RelativePath, [string]$Description) {
    if ([string]::IsNullOrWhiteSpace($RelativePath) -or $RelativePath.Contains('\') -or
        $RelativePath.StartsWith('/') -or $RelativePath.EndsWith('/') -or $RelativePath.Contains(':')) {
        throw "Unsafe or missing $Description path: $RelativePath"
    }
    $segments = $RelativePath.Split('/')
    if ($segments.Contains('') -or $segments.Contains('.') -or $segments.Contains('..')) {
        throw "Unsafe $Description path: $RelativePath"
    }
    $resolvedPath = [IO.Path]::GetFullPath((Join-Path $temporaryRoot $RelativePath.Replace('/', [IO.Path]::DirectorySeparatorChar)))
    if (-not $resolvedPath.StartsWith($temporaryPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "$Description path escapes extraction directory: $RelativePath"
    }
    return $resolvedPath
}

try {
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $archive = [IO.Compression.ZipFile]::OpenRead($zipFullPath)
    try {
        if ($archive.Entries.Count -gt 100) { throw 'ZIP has more than 100 entries.' }
        [long]$totalLength = 0
        foreach ($entry in $archive.Entries) {
            $name = $entry.FullName
            $destination = Resolve-SafePackagePath $name 'ZIP entry'
            if (-not $seen.Add($name)) { throw "Duplicate ZIP entry: $name" }
            $totalLength += $entry.Length
            if ($entry.Length -gt 64MB -or $totalLength -gt 128MB) { throw 'ZIP uncompressed data exceeds safe limits.' }
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
            $inputStream = $entry.Open()
            $outputStream = [IO.FileStream]::new($destination, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
            try { $inputStream.CopyTo($outputStream) }
            finally { $outputStream.Dispose(); $inputStream.Dispose() }
        }
    }
    finally {
        $archive.Dispose()
    }

    $manifestPath = Join-Path $temporaryRoot 'manifest.json'
    $manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding utf8 | ConvertFrom-Json -Depth 20
    $expectedEpoch = [DateTime]::new(2000, 1, 1, 0, 0, 0, [DateTimeKind]::Utc)
    if ($manifest.schemaVersion -ne 1 -or $manifest.packageId -ne 'ChineseRailOS-authorized-map-tests' -or
        $manifest.packageVersion -ne '1.2.0' -or ([DateTime]$manifest.deterministicEpochUtc).ToUniversalTime() -ne $expectedEpoch) {
        throw 'Unexpected map package manifest schema or package ID.'
    }
    if ($manifest.maps.Count -ne 5) { throw 'Manifest must contain exactly five maps.' }
    if ($manifest.authorization.status -ne 'authorized-for-redistribution') {
        throw 'Manifest does not carry the required authorization status.'
    }

    $expectedMaps = @(
        [pscustomobject]@{ order = 1; slug = 'shanghai-hongqiao'; title = '上海虹桥（地图标题“虹桥站”）'; workshopId = '2614375965'; gameVersion = '1.1.20'; mapUuid = '62b86cb4-c3d1-4025-81f2-27ba31c07497'; inputKind = 'legacy-level-text'; inputPath = 'maps/01-shanghai-hongqiao/level.txt'; size = 140776L; sha256 = '0993411bb693b155aecd8835f2b48a538037e715abeb84cf785f6c2bfd873273'; exportScale = 1; devPath = 'converted/01-shanghai-hongqiao.dev'; timetablePath = 'converted/01-shanghai-hongqiao.ttb' }
        [pscustomobject]@{ order = 2; slug = 'nanjing-south'; title = '南京南站'; workshopId = '2544936506'; gameVersion = $null; mapUuid = 'f18b521c-25a9-4631-80f1-701b799afe90'; inputKind = 'legacy-level-text'; inputPath = 'maps/02-nanjing-south/level.txt'; size = 45044L; sha256 = 'd06b91db8cdc444c07d1466f61c8a8976020a6469842ea2c6340252f51fa64f8'; exportScale = 1; devPath = 'converted/02-nanjing-south.dev'; timetablePath = 'converted/02-nanjing-south.ttb' }
        [pscustomobject]@{ order = 3; slug = 'nantong'; title = '南通站'; workshopId = '3333279742'; gameVersion = '2.2.5'; mapUuid = 'b9e0c25e-2a5d-4855-96a7-08e5a7f580d1'; inputKind = 'saved-map-messagepack-lz4-block-array'; inputPath = 'maps/03-nantong/savedMap.bytes'; size = 105922L; sha256 = 'fdf78a832cfec7912fdf73134c0b8be2a692bb1358f060100e11d8213a9c901b'; exportScale = 1; devPath = 'converted/03-nantong.dev'; timetablePath = $null }
        [pscustomobject]@{ order = 4; slug = 'qinhuangdao-hub'; title = '秦皇岛枢纽'; workshopId = '3722742981'; gameVersion = '2.3.24'; mapUuid = 'e5b5ffa7-1900-49ee-acc5-9659223d74e7'; inputKind = 'saved-map-messagepack-lz4-block-array'; inputPath = 'maps/04-qinhuangdao-hub/savedMap.bytes'; size = 488048L; sha256 = '1540d814f6a2e88d1423569b074d7d83eab13f7a21d28bfae7b655db3eebb75a'; exportScale = 2; devPath = 'converted/04-qinhuangdao-hub.dev'; timetablePath = $null }
        [pscustomobject]@{ order = 5; slug = 'nanjing-hub'; title = '南京枢纽'; workshopId = '2603402768'; gameVersion = '2.0.11'; mapUuid = '3914e0be-0c79-4de2-8dcf-c5f2ef8cc2ea'; inputKind = 'saved-map-messagepack-lz4-block-array'; inputPath = 'maps/05-nanjing-hub/savedMap.bytes'; size = 681786L; sha256 = '1d4a47e5106636e0ea524270af5e726bf2241e74d707852d4d82192211d1e245'; exportScale = 1; devPath = 'converted/05-nanjing-hub.dev'; timetablePath = $null }
    )

    $expectedEntries = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    function Add-ExpectedEntry([string]$RelativePath, [string]$Description) {
        if (-not $expectedEntries.Add($RelativePath)) { throw "Duplicate package path declared for ${Description}: $RelativePath" }
    }
    foreach ($fixedEntry in @('INSTALL-ZH-CN.txt', 'manifest.json', 'SHA256SUMS.txt')) {
        Add-ExpectedEntry $fixedEntry 'fixed entry'
    }
    $profilesPath = [string]$manifest.conversionProfilesPath
    $extractedProfilesPath = Resolve-SafePackagePath $profilesPath 'conversion profiles'
    if (-not [IO.File]::Exists($extractedProfilesPath)) { throw "Conversion profiles are missing: $profilesPath" }
    Add-ExpectedEntry $profilesPath 'conversion profiles'
    $conversionSummaryPath = [string]$manifest.conversionSummaryPath
    $extractedConversionSummaryPath = Resolve-SafePackagePath $conversionSummaryPath 'conversion summary'
    if (-not [IO.File]::Exists($extractedConversionSummaryPath)) { throw "Conversion summary is missing: $conversionSummaryPath" }
    Add-ExpectedEntry $conversionSummaryPath 'conversion summary'
    for ($mapIndex = 0; $mapIndex -lt $expectedMaps.Count; $mapIndex++) {
        $map = $manifest.maps[$mapIndex]
        $expectedMap = $expectedMaps[$mapIndex]
        if ([int]$map.order -ne $expectedMap.order -or [string]$map.slug -cne $expectedMap.slug -or
            [string]$map.title -cne $expectedMap.title -or [string]$map.workshopId -cne $expectedMap.workshopId -or
            [string]$map.gameVersion -cne [string]$expectedMap.gameVersion -or [string]$map.mapUuid -cne $expectedMap.mapUuid -or
            [string]$map.inputKind -cne $expectedMap.inputKind -or [string]$map.inputPath -cne $expectedMap.inputPath -or
            [long]$map.size -ne $expectedMap.size -or [string]$map.sha256 -cne $expectedMap.sha256 -or
            [int]$map.exportScale -ne $expectedMap.exportScale -or
            @($map.dependencies).Count -ne 0) {
            throw "Map manifest does not match the authorized fixed source at order $($expectedMap.order)."
        }
        $relativePath = [string]$map.inputPath
        $inputPath = Resolve-SafePackagePath $relativePath 'manifest input'
        Add-ExpectedEntry $relativePath "map input $($map.title)"
        if (-not [IO.File]::Exists($inputPath)) { throw "Manifest input is missing: $relativePath" }
        $inputInfo = Get-Item -LiteralPath $inputPath
        $inputHash = Get-Sha256File $inputPath
        if ($inputInfo.Length -ne [long]$map.size -or $inputHash -ne [string]$map.sha256) {
            throw "Map payload size/SHA-256 mismatch: $relativePath"
        }
        $devPath = [string]$map.convertedDev.path
        if ($devPath -cne $expectedMap.devPath) { throw "Unexpected converted DEV path for $($map.title): $devPath" }
        $extractedDevPath = Resolve-SafePackagePath $devPath "converted DEV for $($map.title)"
        Add-ExpectedEntry $devPath "converted DEV $($map.title)"
        if (-not [IO.File]::Exists($extractedDevPath) -or
            (Get-Item -LiteralPath $extractedDevPath).Length -ne [long]$map.convertedDev.size -or
            (Get-Sha256File $extractedDevPath) -ne [string]$map.convertedDev.sha256) {
            throw "Converted DEV size/SHA-256 mismatch: $devPath"
        }
        if ($null -eq $expectedMap.timetablePath -and $null -ne $map.convertedTimetable) {
            throw "Unexpected converted timetable for $($map.title)."
        }
        if ($null -ne $expectedMap.timetablePath -and $null -eq $map.convertedTimetable) {
            throw "Expected converted timetable is missing for $($map.title)."
        }
        if ($null -ne $map.convertedTimetable) {
            $timetablePath = [string]$map.convertedTimetable.path
            if ($timetablePath -cne $expectedMap.timetablePath) { throw "Unexpected converted timetable path for $($map.title): $timetablePath" }
            $extractedTimetablePath = Resolve-SafePackagePath $timetablePath "converted timetable for $($map.title)"
            Add-ExpectedEntry $timetablePath "converted timetable $($map.title)"
            if (-not [IO.File]::Exists($extractedTimetablePath) -or
                (Get-Item -LiteralPath $extractedTimetablePath).Length -ne [long]$map.convertedTimetable.size -or
                (Get-Sha256File $extractedTimetablePath) -ne [string]$map.convertedTimetable.sha256) {
                throw "Converted timetable size/SHA-256 mismatch: $timetablePath"
            }
            $timetableProfilesPath = [string]$map.convertedTimetable.profilesPath
            [void](Resolve-SafePackagePath $timetableProfilesPath "timetable profiles for $($map.title)")
            if ($timetableProfilesPath -cne $profilesPath) {
                throw "Timetable profiles path does not match manifest conversionProfilesPath: $timetableProfilesPath"
            }
        }
    }
    foreach ($entryName in $seen) {
        if (-not $expectedEntries.Contains($entryName)) { throw "Unexpected package entry: $entryName" }
    }
    foreach ($entryName in $expectedEntries) {
        if (-not $seen.Contains($entryName)) { throw "Expected package entry is missing: $entryName" }
    }

    $conversionSummary = Get-Content -LiteralPath $extractedConversionSummaryPath -Raw -Encoding utf8 | ConvertFrom-Json -Depth 30
    if ($conversionSummary.schemaVersion -ne 1 -or $conversionSummary.maps.Count -ne 5 -or
        [string]$conversionSummary.profilesPath -cne $profilesPath -or
        -not ([string]$conversionSummary.notice).Contains('not operational .rly', [StringComparison]::Ordinal)) {
        throw 'Conversion summary is missing, incomplete, or does not mark DEV files as non-operational drafts.'
    }
    for ($mapIndex = 0; $mapIndex -lt $manifest.maps.Count; $mapIndex++) {
        $map = $manifest.maps[$mapIndex]
        $summaryMap = $conversionSummary.maps[$mapIndex]
        if ([int]$summaryMap.order -ne [int]$map.order -or [string]$summaryMap.title -cne [string]$map.title -or
            [int]$summaryMap.errors -ne 0 -or [int]$summaryMap.exportScale -ne [int]$map.exportScale -or
            [string]$summaryMap.dev.path -cne [string]$map.convertedDev.path -or
            [long]$summaryMap.dev.size -ne [long]$map.convertedDev.size -or
            [string]$summaryMap.dev.sha256 -cne [string]$map.convertedDev.sha256) {
            throw "Conversion summary does not match manifest for $($map.title)."
        }
        if ($null -eq $map.convertedTimetable -and $null -ne $summaryMap.timetable) {
            throw "Conversion summary has an unexpected timetable for $($map.title)."
        }
        if ($null -ne $map.convertedTimetable -and
            ($null -eq $summaryMap.timetable -or [string]$summaryMap.timetable.path -cne [string]$map.convertedTimetable.path -or
             [long]$summaryMap.timetable.size -ne [long]$map.convertedTimetable.size -or
             [string]$summaryMap.timetable.sha256 -cne [string]$map.convertedTimetable.sha256)) {
            throw "Conversion summary timetable does not match manifest for $($map.title)."
        }
    }

    $checksumPath = Join-Path $temporaryRoot 'SHA256SUMS.txt'
    $checksumPaths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($line in Get-Content -LiteralPath $checksumPath -Encoding utf8) {
        if ($line -notmatch '^([0-9a-f]{64}) \*(.+)$') { throw "Invalid SHA256SUMS line: $line" }
        $relativePath = $Matches[2]
        if (-not $expectedEntries.Contains($relativePath)) { throw "SHA256SUMS references an unexpected path: $relativePath" }
        if (-not $checksumPaths.Add($relativePath)) { throw "SHA256SUMS contains a duplicate path: $relativePath" }
        $filePath = Join-Path $temporaryRoot $relativePath.Replace('/', [IO.Path]::DirectorySeparatorChar)
        if ((Get-Sha256File $filePath) -ne $Matches[1]) { throw "SHA256SUMS mismatch: $relativePath" }
    }
    foreach ($entryName in $expectedEntries) {
        if ($entryName -ne 'SHA256SUMS.txt' -and -not $checksumPaths.Contains($entryName)) {
            throw "SHA256SUMS does not cover expected entry: $entryName"
        }
    }

    $converterResults = @()
    if (-not $SkipConverterRead) {
        if (-not [IO.File]::Exists([IO.Path]::GetFullPath($ConverterCliProject))) {
            throw "Converter CLI project was not found: $ConverterCliProject"
        }
        if ($null -eq (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet was not found on PATH.' }
        $sourceDirectory = Split-Path (Split-Path ([IO.Path]::GetFullPath($ConverterCliProject)) -Parent) -Parent
        $coreAssemblyPath = Join-Path $sourceDirectory 'RailRouteConverter.Core\bin\Release\net8.0\RailRouteConverter.Core.dll'
        if (-not [IO.File]::Exists($coreAssemblyPath)) { throw "Release converter core assembly was not found: $coreAssemblyPath" }
        $coreAssembly = [Reflection.Assembly]::LoadFrom($coreAssemblyPath)
        $devValidatorType = $coreAssembly.GetType('RailRouteConverter.RailOsDevValidator', $true)
        $timetableValidatorType = $coreAssembly.GetType('RailRouteConverter.RailOsTimetableValidator', $true)
        $devValidator = [Activator]::CreateInstance($devValidatorType)
        $timetableValidator = [Activator]::CreateInstance($timetableValidatorType)
        $reportDirectory = Join-Path $temporaryRoot 'converter-reports'
        [IO.Directory]::CreateDirectory($reportDirectory) | Out-Null
        foreach ($map in $manifest.maps | Sort-Object order) {
            $inputPath = Join-Path $temporaryRoot ([string]$map.inputPath).Replace('/', [IO.Path]::DirectorySeparatorChar)
            $reportPath = Join-Path $reportDirectory ("$($map.order)-$($map.slug).json")
            $converterOutput = & dotnet run --project $ConverterCliProject -c Release --no-build -- analyze $inputPath --report $reportPath 2>&1
            if ($LASTEXITCODE -ne 0) {
                throw "Converter rejected map input: $($map.inputPath)`n$($converterOutput -join "`n")"
            }
            Write-Verbose ($converterOutput -join "`n")
            $report = Get-Content -LiteralPath $reportPath -Raw -Encoding utf8 | ConvertFrom-Json -Depth 30
            if ([string]$report.source.sha256 -ne [string]$map.sha256) {
                throw "Converter report hash does not match manifest: $($map.inputPath)"
            }
            $devPath = Join-Path $temporaryRoot ([string]$map.convertedDev.path).Replace('/', [IO.Path]::DirectorySeparatorChar)
            $devValidation = $devValidator.Validate([string]$devPath)
            if (-not $devValidation.IsValid) {
                throw "RailOsDevValidator rejected $($map.convertedDev.path): $($devValidation.Errors -join '; ')"
            }
            $timetableValid = $null
            if ($null -ne $map.convertedTimetable) {
                $timetablePath = Join-Path $temporaryRoot ([string]$map.convertedTimetable.path).Replace('/', [IO.Path]::DirectorySeparatorChar)
                $timetableValidation = $timetableValidator.Validate([string]$timetablePath)
                if (-not $timetableValidation.IsValid) {
                    throw "RailOsTimetableValidator rejected $($map.convertedTimetable.path): $($timetableValidation.Errors -join '; ')"
                }
                $timetableValid = $true
            }
            $converterResults += [pscustomobject]@{
                Order = $map.order
                Title = $map.title
                InputKind = $report.source.inputKind
                Nodes = $report.summary.nodeCount
                Edges = $report.summary.edgeCount
                Services = $report.summary.serviceCount
                DevValid = $true
                TimetableValid = $timetableValid
            }
        }
    }

    [pscustomobject]@{
        ZipPath = $zipFullPath
        ZipSha256 = $zipHash
        EntryCount = $seen.Count
        MapCount = $manifest.maps.Count
        ConverterResults = $converterResults
        Verified = $true
    }
}
finally {
    $resolvedTemporary = [IO.Path]::GetFullPath($temporaryRoot)
    $systemTemporaryPrefix = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    if ($resolvedTemporary.StartsWith($systemTemporaryPrefix, [StringComparison]::OrdinalIgnoreCase) -and
        [IO.Path]::GetFileName($resolvedTemporary).StartsWith('ChineseRailOS-map-package-verify-', [StringComparison]::Ordinal)) {
        [IO.Directory]::Delete($resolvedTemporary, $true)
    }
}
