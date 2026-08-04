[CmdletBinding()]
param(
    [string]$WorkshopRoot = 'C:\Program Files (x86)\Steam\steamapps\workshop\content\1124180',
    [Parameter(Mandatory)]
    [string]$OutputZip,
    [string]$ConverterCliProject,
    [string]$ConversionCacheDirectory,
    [switch]$AcknowledgeAuthorization
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not $AcknowledgeAuthorization) {
    throw 'Packaging redistributable map data requires -AcknowledgeAuthorization and retained external authorization evidence.'
}

$utf8 = [Text.UTF8Encoding]::new($false)
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..')).TrimEnd([IO.Path]::DirectorySeparatorChar)
$outputPath = [IO.Path]::GetFullPath($OutputZip)
$repositoryPrefix = $repositoryRoot + [IO.Path]::DirectorySeparatorChar
if ($outputPath.Equals($repositoryRoot, [StringComparison]::OrdinalIgnoreCase) -or
    $outputPath.StartsWith($repositoryPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'The authorized map package must be generated outside the ChineseRailOS repository.'
}
if ([IO.Path]::GetExtension($outputPath) -ne '.zip') {
    throw 'OutputZip must use the .zip extension.'
}
$sidecarPath = $outputPath + '.sha256'
if ([IO.File]::Exists($outputPath) -or [IO.File]::Exists($sidecarPath)) {
    throw 'Output ZIP or SHA-256 sidecar already exists; refusing to overwrite it.'
}
if (-not [IO.Directory]::Exists($WorkshopRoot)) {
    throw "Rail Route Workshop root was not found: $WorkshopRoot"
}
if ([string]::IsNullOrWhiteSpace($ConverterCliProject)) {
    $ConverterCliProject = Join-Path (Split-Path $PSScriptRoot -Parent) 'RailRouteConverter\src\RailRouteConverter.Cli\RailRouteConverter.Cli.csproj'
}
$ConverterCliProject = [IO.Path]::GetFullPath($ConverterCliProject)
if (-not [IO.File]::Exists($ConverterCliProject)) {
    throw "Converter CLI project was not found: $ConverterCliProject"
}
if ($null -eq (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'dotnet was not found on PATH.'
}

function Get-Sha256Hex([byte[]]$Bytes) {
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Bytes)).ToLowerInvariant()
}

function Write-NewUtf8File([string]$Path, [string]$Text) {
    $stream = [IO.FileStream]::new($Path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $bytes = $utf8.GetBytes($Text)
        $stream.Write($bytes, 0, $bytes.Length)
    }
    finally {
        $stream.Dispose()
    }
}

$mapDefinitions = @(
    [ordered]@{
        order = 1; slug = 'shanghai-hongqiao'; title = '上海虹桥（地图标题“虹桥站”）'
        workshopId = '2614375965'; gameVersion = '1.1.20'; mapUuid = '62b86cb4-c3d1-4025-81f2-27ba31c07497'
        sourceFile = 'level.txt'; packagePath = 'maps/01-shanghai-hongqiao/level.txt'; inputKind = 'legacy-level-text'
        expectedSize = 140776L; expectedSha256 = '0993411bb693b155aecd8835f2b48a538037e715abeb84cf785f6c2bfd873273'; includeTimetable = $true; exportScale = 1
    },
    [ordered]@{
        order = 2; slug = 'nanjing-south'; title = '南京南站'
        workshopId = '2544936506'; gameVersion = $null; mapUuid = 'f18b521c-25a9-4631-80f1-701b799afe90'
        sourceFile = 'level.txt'; packagePath = 'maps/02-nanjing-south/level.txt'; inputKind = 'legacy-level-text'
        expectedSize = 45044L; expectedSha256 = 'd06b91db8cdc444c07d1466f61c8a8976020a6469842ea2c6340252f51fa64f8'; includeTimetable = $true; exportScale = 1
    },
    [ordered]@{
        order = 3; slug = 'nantong'; title = '南通站'
        workshopId = '3333279742'; gameVersion = '2.2.5'; mapUuid = 'b9e0c25e-2a5d-4855-96a7-08e5a7f580d1'
        sourceFile = 'savedMap.bytes'; packagePath = 'maps/03-nantong/savedMap.bytes'; inputKind = 'saved-map-messagepack-lz4-block-array'
        expectedSize = 105922L; expectedSha256 = 'fdf78a832cfec7912fdf73134c0b8be2a692bb1358f060100e11d8213a9c901b'; includeTimetable = $false; exportScale = 1
    },
    [ordered]@{
        order = 4; slug = 'qinhuangdao-hub'; title = '秦皇岛枢纽'
        workshopId = '3722742981'; gameVersion = '2.3.24'; mapUuid = 'e5b5ffa7-1900-49ee-acc5-9659223d74e7'
        sourceFile = 'savedMap.bytes'; packagePath = 'maps/04-qinhuangdao-hub/savedMap.bytes'; inputKind = 'saved-map-messagepack-lz4-block-array'
        expectedSize = 488048L; expectedSha256 = '1540d814f6a2e88d1423569b074d7d83eab13f7a21d28bfae7b655db3eebb75a'; includeTimetable = $false; exportScale = 2
    },
    [ordered]@{
        order = 5; slug = 'nanjing-hub'; title = '南京枢纽'
        workshopId = '2603402768'; gameVersion = '2.0.11'; mapUuid = '3914e0be-0c79-4de2-8dcf-c5f2ef8cc2ea'
        sourceFile = 'savedMap.bytes'; packagePath = 'maps/05-nanjing-hub/savedMap.bytes'; inputKind = 'saved-map-messagepack-lz4-block-array'
        expectedSize = 681786L; expectedSha256 = '1d4a47e5106636e0ea524270af5e726bf2241e74d707852d4d82192211d1e245'; includeTimetable = $false; exportScale = 1
    }
)

$payloads = [ordered]@{}
$manifestMaps = @()
foreach ($map in $mapDefinitions) {
    $sourcePath = [IO.Path]::GetFullPath((Join-Path (Join-Path $WorkshopRoot $map.workshopId) $map.sourceFile))
    if (-not [IO.File]::Exists($sourcePath)) {
        throw "Required Workshop input is missing: $($map.workshopId)/$($map.sourceFile)"
    }
    $sourceBytes = [IO.File]::ReadAllBytes($sourcePath)
    $sourceHash = Get-Sha256Hex $sourceBytes
    if ($sourceBytes.LongLength -ne $map.expectedSize -or $sourceHash -ne $map.expectedSha256) {
        throw "Workshop input $($map.workshopId)/$($map.sourceFile) does not match the reviewed size/SHA-256. Refusing to package an unknown revision."
    }
    $payloads[$map.packagePath] = $sourceBytes
    $manifestMaps += [ordered]@{
        order = $map.order
        slug = $map.slug
        title = $map.title
        workshopId = $map.workshopId
        workshopUrl = "https://steamcommunity.com/sharedfiles/filedetails/?id=$($map.workshopId)"
        gameVersion = $map.gameVersion
        mapUuid = $map.mapUuid
        inputKind = $map.inputKind
        inputPath = $map.packagePath
        exportScale = $map.exportScale
        size = $map.expectedSize
        sha256 = $map.expectedSha256
        dependencies = @()
    }
}

$profileSourcePath = Join-Path $PSScriptRoot 'train-profiles.json'
$profileText = ((Get-Content -LiteralPath $profileSourcePath -Raw -Encoding utf8) -replace "`r`n", "`n").TrimEnd() + "`n"
$profileBytes = $utf8.GetBytes($profileText)
$profilePackagePath = 'conversion/train-profiles.json'
$payloads[$profilePackagePath] = $profileBytes
$conversionRows = @()
$ownsConversionTemporaryRoot = [string]::IsNullOrWhiteSpace($ConversionCacheDirectory)
$conversionTemporaryRoot = if ($ownsConversionTemporaryRoot) {
    Join-Path ([IO.Path]::GetTempPath()) ('ChineseRailOS-map-package-build-' + [Guid]::NewGuid().ToString('N'))
}
else {
    [IO.Path]::GetFullPath($ConversionCacheDirectory)
}
$conversionCachePrefix = $conversionTemporaryRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
if ($conversionTemporaryRoot.Equals($repositoryRoot, [StringComparison]::OrdinalIgnoreCase) -or
    $conversionCachePrefix.StartsWith($repositoryPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Conversion cache must remain outside the ChineseRailOS repository.'
}
[IO.Directory]::CreateDirectory($conversionTemporaryRoot) | Out-Null
try {
    $temporaryProfiles = Join-Path $conversionTemporaryRoot 'train-profiles.json'
    if ([IO.File]::Exists($temporaryProfiles)) {
        if ((Get-Sha256Hex ([IO.File]::ReadAllBytes($temporaryProfiles))) -ne (Get-Sha256Hex $profileBytes)) {
            throw 'Conversion cache contains a different train-profiles.json.'
        }
    }
    else {
        [IO.File]::WriteAllBytes($temporaryProfiles, $profileBytes)
    }
    $sourceDirectory = Split-Path (Split-Path $ConverterCliProject -Parent) -Parent
    $coreAssemblyPath = Join-Path $sourceDirectory 'RailRouteConverter.Core\bin\Release\net8.0\RailRouteConverter.Core.dll'
    if (-not [IO.File]::Exists($coreAssemblyPath)) { throw "Release converter core assembly was not found: $coreAssemblyPath" }
    $coreAssembly = [Reflection.Assembly]::LoadFrom($coreAssemblyPath)
    $devValidatorType = $coreAssembly.GetType('RailRouteConverter.RailOsDevValidator', $true)
    $timetableValidatorType = $coreAssembly.GetType('RailRouteConverter.RailOsTimetableValidator', $true)
    $devValidator = [Activator]::CreateInstance($devValidatorType)
    $timetableValidator = [Activator]::CreateInstance($timetableValidatorType)
    for ($index = 0; $index -lt $mapDefinitions.Count; $index++) {
        $map = $mapDefinitions[$index]
        $sourcePath = [IO.Path]::GetFullPath((Join-Path (Join-Path $WorkshopRoot $map.workshopId) $map.sourceFile))
        $devPath = Join-Path $conversionTemporaryRoot ("$($map.order)-$($map.slug).dev")
        $reportPath = Join-Path $conversionTemporaryRoot ("$($map.order)-$($map.slug)-report.json")
        $timetablePath = $null
        if ($map.includeTimetable) {
            $timetablePath = Join-Path $conversionTemporaryRoot ("$($map.order)-$($map.slug).ttb")
        }
        $requiredConversionFiles = @($devPath, $reportPath)
        if ($null -ne $timetablePath) { $requiredConversionFiles += $timetablePath }
        $existingConversionFiles = @($requiredConversionFiles | Where-Object { [IO.File]::Exists($_) })
        if ($existingConversionFiles.Count -eq 0) {
            $arguments = @(
                'run', '--project', $ConverterCliProject, '-c', 'Release', '--no-build', '--',
                'convert', $sourcePath, '--output', $devPath, '--report', $reportPath, '--scale', $map.exportScale
            )
            if ($map.includeTimetable) {
                $arguments += @('--timetable', $timetablePath, '--profiles', $temporaryProfiles)
            }
            $converterOutput = & dotnet @arguments 2>&1
            if ($LASTEXITCODE -ne 0) {
                throw "Converter failed while producing $($map.title):`n$($converterOutput -join "`n")"
            }
            Write-Verbose ($converterOutput -join "`n")
        }
        elseif ($existingConversionFiles.Count -ne $requiredConversionFiles.Count) {
            throw "Conversion cache is incomplete for $($map.title); refusing to overwrite or trust a partial cache."
        }
        $report = Get-Content -LiteralPath $reportPath -Raw -Encoding utf8 | ConvertFrom-Json -Depth 30
        if ([string]$report.source.sha256 -ne $map.expectedSha256 -or [int]$report.summary.errorCount -ne 0) {
            throw "Converter report rejected the reviewed input or contains an error: $($map.title)"
        }

        $devBytes = [IO.File]::ReadAllBytes($devPath)
        $devValidation = $devValidator.Validate([string]$devPath)
        if (-not $devValidation.IsValid) {
            throw "RailOsDevValidator rejected generated/cached DEV for $($map.title): $($devValidation.Errors -join '; ')"
        }
        $devPackagePath = "converted/$($map.order.ToString('00'))-$($map.slug).dev"
        $payloads[$devPackagePath] = $devBytes
        $devManifest = [ordered]@{
            path = $devPackagePath
            size = $devBytes.LongLength
            sha256 = Get-Sha256Hex $devBytes
            elementsWritten = [int]$report.outputs.dev.elementsWritten
            validation = 'passed-by-RailOsDevExporter-and-RailOsDevValidator'
            operationalStatus = 'draft-requires-Track-Build-not-rly'
        }

        $timetableManifest = $null
        if ($map.includeTimetable) {
            if (-not [IO.File]::Exists($timetablePath)) { throw "Expected timetable was not generated: $($map.title)" }
            $timetableBytes = [IO.File]::ReadAllBytes($timetablePath)
            $timetableValidation = $timetableValidator.Validate([string]$timetablePath)
            if (-not $timetableValidation.IsValid) {
                throw "RailOsTimetableValidator rejected generated/cached timetable for $($map.title): $($timetableValidation.Errors -join '; ')"
            }
            $timetablePackagePath = "converted/$($map.order.ToString('00'))-$($map.slug).ttb"
            $payloads[$timetablePackagePath] = $timetableBytes
            $timetableManifest = [ordered]@{
                path = $timetablePackagePath
                size = $timetableBytes.LongLength
                sha256 = Get-Sha256Hex $timetableBytes
                servicesWritten = [int]$report.outputs.timetable.servicesWritten
                profilesPath = $profilePackagePath
                validation = 'passed-by-RailOsTimetableExporter-and-RailOsTimetableValidator'
                notice = 'Test-only draft using explicit independently selected performance assumptions.'
            }
        }
        $manifestMaps[$index]['convertedDev'] = $devManifest
        $manifestMaps[$index]['convertedTimetable'] = $timetableManifest
        $conversionRows += [ordered]@{
            order = $map.order
            title = $map.title
            inputKind = [string]$report.source.inputKind
            exportScale = $map.exportScale
            nodes = [int]$report.summary.nodeCount
            edges = [int]$report.summary.edgeCount
            services = [int]$report.summary.serviceCount
            warnings = [int]$report.summary.warningCount
            errors = [int]$report.summary.errorCount
            dev = $devManifest
            timetable = $timetableManifest
        }
    }
}
finally {
    $resolvedTemporary = [IO.Path]::GetFullPath($conversionTemporaryRoot)
    $systemTemporaryPrefix = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    if ($ownsConversionTemporaryRoot -and $resolvedTemporary.StartsWith($systemTemporaryPrefix, [StringComparison]::OrdinalIgnoreCase) -and
        [IO.Path]::GetFileName($resolvedTemporary).StartsWith('ChineseRailOS-map-package-build-', [StringComparison]::Ordinal)) {
        [IO.Directory]::Delete($resolvedTemporary, $true)
    }
}

$conversionSummary = [ordered]@{
    schemaVersion = 1
    converter = 'ChineseRailOS RailRouteConverter Release build'
    profilesPath = $profilePackagePath
    notice = 'All .dev files are structurally validated drafts. They are not operational .rly files and still require RailOS Track Build and manual inspection.'
    timetableNotice = 'Only legacy inputs with parsed services have .ttb drafts. Performance values are explicit package-local test assumptions.'
    maps = $conversionRows
}
$conversionSummaryText = (($conversionSummary | ConvertTo-Json -Depth 12) -replace "`r`n", "`n") + "`n"
$conversionSummaryBytes = $utf8.GetBytes($conversionSummaryText)

$manifest = [ordered]@{
    schemaVersion = 1
    packageId = 'ChineseRailOS-authorized-map-tests'
    packageVersion = '1.2.0'
    deterministicEpochUtc = '2000-01-01T00:00:00Z'
    purpose = 'ChineseRailOS converter regression on Windows Server without Steam'
    authorization = [ordered]@{
        status = 'authorized-for-redistribution'
        basis = 'Project owner asserted valid authorization for these five maps on 2026-08-04.'
        evidence = 'External evidence retained by the project owner; not embedded in this package.'
        notice = 'This manifest records an assertion and is not itself legal proof of redistribution rights.'
    }
    privacy = [ordered]@{
        absoluteSourcePathsIncluded = $false
        steamUserIdsIncluded = $false
        previewsIncluded = $false
        stationTranslationExportsIncluded = $false
        fullConverterReportsIncluded = $false
        htmlOrSvgReportsIncluded = $false
    }
    conversionProfilesPath = $profilePackagePath
    conversionSummaryPath = 'conversion-summary.json'
    maps = $manifestMaps
}

$manifestText = (($manifest | ConvertTo-Json -Depth 10) -replace "`r`n", "`n") + "`n"
$installText = @'
ChineseRailOS 五地图测试包（Windows Server / 无 Steam）
====================================================

用途
----
本包只用于已获授权的 ChineseRailOS / Rail Route Converter 回归测试。包内不含 Steam 客户端、
预览图、Steam 用户标识或巨大 HTML/SVG 报告。包内保留五个源输入，并提供五个经过结构校验的
converted/*.dev 草稿；五张地图必须按下列顺序测试：

1. 上海虹桥（地图标题“虹桥站”）
2. 南京南站
3. 南通站
4. 秦皇岛枢纽
5. 南京枢纽

准备
----
1. Windows Server 安装 .NET 8 SDK。
2. 下载并解压 ChineseRailOS 源代码或转换器发行包。
3. 将本 ZIP 解压到独立、可写目录；不需要安装 Steam 或 Rail Route。
4. 用 SHA256SUMS.txt 或 ZIP 同目录的 .sha256 文件核对完整性。

直接检查 ChineseRailOS 草稿
--------------------------
1. `converted` 目录中的五个 `.dev` 已通过生成器内置的 RailOsDevValidator 结构校验。
2. `.dev` 只是开发线路草稿，不是可运营的 `.rly`。必须用 RailOS 打开，执行 Track Build，
   检查近似道岔、信号、站台、入口和断点，再另存为 `.rly`。
   alpha.2 已按 RailOS 轨道目录修复斜线互联，并把不能由单格表达的高阶节点拆成可校验的相邻单元。
   秦皇岛枢纽使用清单中记录的 `exportScale=2`，为复杂节点拆分预留网格空间。
3. 前两张 legacy 地图附带 `.ttb` 草稿。它们通过 RailOsTimetableValidator，但使用
   `conversion/train-profiles.json` 中明确、独立选择的测试性能假设，不能当作真实车辆数据。
4. `conversion-summary.json` 是精简摘要，记录拓扑数量、警告数、DEV/TTB 哈希和验证状态。

转换器读取验证示例
------------------
在 ChineseRailOS 仓库的 tools\RailRouteConverter 目录执行：

  dotnet build RailRouteConverter.sln -c Release
  New-Item -ItemType Directory -Path C:\ChineseRailOS-MapReports
  dotnet run --project src\RailRouteConverter.Cli -c Release --no-build -- analyze C:\ChineseRailOS-MapTests\maps\01-shanghai-hongqiao\level.txt --report C:\ChineseRailOS-MapReports\01.json
  dotnet run --project src\RailRouteConverter.Cli -c Release --no-build -- analyze C:\ChineseRailOS-MapTests\maps\02-nanjing-south\level.txt --report C:\ChineseRailOS-MapReports\02.json
  dotnet run --project src\RailRouteConverter.Cli -c Release --no-build -- analyze C:\ChineseRailOS-MapTests\maps\03-nantong\savedMap.bytes --report C:\ChineseRailOS-MapReports\03.json
  dotnet run --project src\RailRouteConverter.Cli -c Release --no-build -- analyze C:\ChineseRailOS-MapTests\maps\04-qinhuangdao-hub\savedMap.bytes --report C:\ChineseRailOS-MapReports\04.json
  dotnet run --project src\RailRouteConverter.Cli -c Release --no-build -- analyze C:\ChineseRailOS-MapTests\maps\05-nanjing-hub\savedMap.bytes --report C:\ChineseRailOS-MapReports\05.json

注意
----
- level.txt 与 savedMap.bytes 都是原始、只读的转换器输入；不要用文本编辑器保存它们。
- manifest.json 记录每张地图的 Workshop ID、格式、大小和 SHA-256。
- 三个 savedMap.bytes 是 MessagePack-CSharp Lz4BlockArray；不需要同目录的 level.txt、preview.png
  或 stations_orig.json 才能被转换器读取。
- 本包没有可直接运营的 .rly；所有 .dev 均仍需在 RailOS 中人工检查和 Track Build。
- 截图不随包发布；旧 level.txt 的紧凑轨道字母表是拓扑来源，合法截图只用于本机几何对照验收。
- 三张 SavedGame 地图没有可证实的服务语义，因此不生成空白或猜测的 .ttb。
- 发布者必须在 GitHub Release 之外保留可审计的作者授权证据。本包中的授权声明不替代证据。
'@
$installText = ($installText -replace "`r`n", "`n").TrimEnd() + "`n"
$installBytes = $utf8.GetBytes($installText)
$manifestBytes = $utf8.GetBytes($manifestText)

$checksumLines = @(
    "$(Get-Sha256Hex $installBytes) *INSTALL-ZH-CN.txt",
    "$(Get-Sha256Hex $manifestBytes) *manifest.json",
    "$(Get-Sha256Hex $conversionSummaryBytes) *conversion-summary.json"
)
foreach ($payload in $payloads.GetEnumerator()) {
    $checksumLines += "$(Get-Sha256Hex $payload.Value) *$($payload.Key)"
}
$checksumsText = ($checksumLines -join "`n") + "`n"

$entries = [ordered]@{
    'INSTALL-ZH-CN.txt' = $installBytes
    'manifest.json' = $manifestBytes
    'conversion-summary.json' = $conversionSummaryBytes
    'SHA256SUMS.txt' = $utf8.GetBytes($checksumsText)
}
foreach ($payload in $payloads.GetEnumerator()) {
    $entries[$payload.Key] = $payload.Value
}

[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($outputPath)) | Out-Null
$fileStream = [IO.FileStream]::new($outputPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
try {
    $archive = [IO.Compression.ZipArchive]::new($fileStream, [IO.Compression.ZipArchiveMode]::Create, $true, $utf8)
    try {
        $fixedTime = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
        foreach ($item in $entries.GetEnumerator()) {
            $entry = $archive.CreateEntry($item.Key, [IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime = $fixedTime
            $entry.ExternalAttributes = 0
            $entryStream = $entry.Open()
            try {
                [byte[]]$bytes = $item.Value
                $entryStream.Write($bytes, 0, $bytes.Length)
            }
            finally {
                $entryStream.Dispose()
            }
        }
    }
    finally {
        $archive.Dispose()
    }
}
finally {
    $fileStream.Dispose()
}

$zipBytes = [IO.File]::ReadAllBytes($outputPath)
$zipHash = Get-Sha256Hex $zipBytes
Write-NewUtf8File $sidecarPath "$zipHash *$([IO.Path]::GetFileName($outputPath))`n"

[pscustomobject]@{
    ZipPath = $outputPath
    SidecarPath = $sidecarPath
    Size = $zipBytes.LongLength
    Sha256 = $zipHash
    MapCount = $mapDefinitions.Count
}
