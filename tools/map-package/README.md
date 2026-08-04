# Authorized Rail Route map test package

These scripts build and verify a deterministic, minimal map-input package for
ChineseRailOS regression testing on Windows Server machines without Steam.
They never modify Workshop files and refuse to place map data inside the Git
repository.

The reviewed source selection is fixed to the compatibility matrix:

| Order | Map | Workshop ID | Packaged input | SHA-256 |
| --- | --- | --- | --- | --- |
| 1 | 上海虹桥（地图标题“虹桥站”） | `2614375965` | `level.txt` | `0993411bb693b155aecd8835f2b48a538037e715abeb84cf785f6c2bfd873273` |
| 2 | 南京南站 | `2544936506` | `level.txt` | `d06b91db8cdc444c07d1466f61c8a8976020a6469842ea2c6340252f51fa64f8` |
| 3 | 南通站 | `3333279742` | `savedMap.bytes` | `fdf78a832cfec7912fdf73134c0b8be2a692bb1358f060100e11d8213a9c901b` |
| 4 | 秦皇岛枢纽 | `3722742981` | `savedMap.bytes` | `1540d814f6a2e88d1423569b074d7d83eab13f7a21d28bfae7b655db3eebb75a` |
| 5 | 南京枢纽 | `2603402768` | `savedMap.bytes` | `1d4a47e5106636e0ea524270af5e726bf2241e74d707852d4d82192211d1e245` |

Build the converter, then build outside the repository:

```powershell
dotnet build tools/RailRouteConverter/RailRouteConverter.sln -c Release
pwsh -File tools/map-package/New-AuthorizedMapTestPackage.ps1 `
  -OutputZip C:\ChineseRailOS-Releases\ChineseRailOS-authorized-map-tests-v1.2.zip `
  -AcknowledgeAuthorization
```

The acknowledgement switch is intentionally mandatory. It records an explicit
operator decision; it does not replace written authorization from each rights
holder.

Verify extraction safety, manifest and payload hashes, and converter reads:

```powershell
dotnet build tools/RailRouteConverter/RailRouteConverter.sln -c Release
pwsh -File tools/map-package/Test-AuthorizedMapTestPackage.ps1 `
  -ZipPath C:\ChineseRailOS-Releases\ChineseRailOS-authorized-map-tests-v1.2.zip
```

The ZIP contains the five source inputs, five structurally validated RailOS
`.dev` drafts, valid `.ttb` drafts for the two legacy maps, explicit test-only
train profiles, a compact conversion summary, `manifest.json`,
`SHA256SUMS.txt`, and a Chinese installation guide. Every `.dev` is still a
development draft requiring RailOS Track Build and manual inspection; it is not
an operational `.rly`. The SavedGame inputs have no evidenced service data, so
the package does not invent three empty or guessed timetables.
Package schema 1.2 records the per-map export scale; Qinhuangdao uses scale 2
so complex junction expansion has an unused adjacent RailOS grid cell.

ZIP entries have a fixed timestamp, stable order, fixed compression settings
and normalized UTF-8/LF metadata. No preview image, Steam user ID, station
export, absolute source path, full converter report, HTML, or SVG is included.

Large real maps can take a long time to convert. An outside-repository cache can
resume reviewed output without overwriting a partial cache:

```powershell
pwsh -File tools/map-package/New-AuthorizedMapTestPackage.ps1 `
  -OutputZip C:\ChineseRailOS-Releases\ChineseRailOS-authorized-map-tests-v1.2.zip `
  -ConversionCacheDirectory C:\ChineseRailOS-MapConversionCache `
  -AcknowledgeAuthorization
```

Cached reports must match the fixed source SHA-256 and contain no converter
errors; cached DEV/TTB files are independently revalidated before packaging.

The verifier rejects traversal, duplicate/extra entries, oversized archives,
hash mismatches, unexpected manifests, and any map that does not match the
fixed Workshop ID/size/SHA-256 allowlist above. It also cross-checks the compact
conversion summary against the manifest. It extracts to a uniquely named
system-temporary directory, invokes the already-built converter for all five
source inputs, and independently runs `RailOsDevValidator` for all five DEV
files plus `RailOsTimetableValidator` for both TTB files. It then removes only
that verified temporary directory.
