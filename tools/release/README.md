# ChineseRailOS release tooling

`New-ChineseRailOSRelease.ps1` is the only supported binary-packaging entry
point. It runs the repository quality checks, optionally builds C++Builder 12.1
Win32 and Win64 targets, reads imports with `tdump`, and resolves every
Embarcadero runtime strictly from the matching BDS 23 `Redist` directory.

```powershell
pwsh -NoProfile -File tools/release/New-ChineseRailOSRelease.ps1 `
  -Version 0.1.0-alpha.1 -Configuration Release
```

Already-built executables may be supplied with `-Win32Executable` and
`-Win64Executable`. Their PE architecture is checked before packaging.
`-SkipChecks` is intended only for an immediately repeated local packaging run;
CI and public releases must not use it.

Each ZIP contains the application, exact dependency inventory, locale files and
validator source, GPL/source and third-party notices, acceptance documents,
build metadata, and SHA-256 manifest. ZIP entries are sorted and use the source commit timestamp so
identical inputs produce identical archives. Package creation fails for map/timetable artifacts, Workshop
paths, audio without a valid redistributable `.license.json` sidecar, and DLL/BPL files not declared
by the generated Redist inventory. No file is copied from the IDE `bin` folder.

An audio sidecar must set `redistributionAllowed` to `true` and provide nonempty
`spdxLicense`, `copyright`, and `source` properties. This is a packaging gate,
not a substitute for the publisher's legal review.

The build output remains `railway.exe` for upstream compatibility; the release
package exposes it as `ChineseRailOS.exe`.

The packaged resource-only validator can be rerun after extraction:

```powershell
pwsh -NoProfile -File tests/localization/Validate-Locales.ps1 -Locales ./Locales
```

## GitHub alpha prerelease

`.github/workflows/alpha-prerelease.yml` is a manually triggered three-stage
pipeline. GitHub-hosted Windows first runs portable quality gates. A protected
self-hosted runner builds and packages Win32/Win64 with C++Builder 12.1. A fresh
GitHub-hosted Windows runner downloads and re-verifies every ZIP, runtime
closure, package manifest, and SHA-256 before creating a GitHub prerelease.

The builder needs the labels `self-hosted`, `Windows`, `X64`, and
`chineserailos-builder`, C++Builder/BDS 23, Git, PowerShell 7, and .NET 8. Set
the optional repository variable `BDS_23_ROOT` only when BDS is not installed
at the release script's normal location. Configure the `alpha-release` GitHub
environment with required reviewers so asset publication remains an explicit
approval step.

Release assets use stable names:

- `ChineseRailOS-<version>-Win32.zip`;
- `ChineseRailOS-<version>-Win64.zip`;
- `ChineseRailOS-RailRouteConverter-<version>-win-x64.zip`（自包含，无需预装 .NET 8）；
- optional `ChineseRailOS-Maps-<pack-id>-<version>.zip`;
- optional `ChineseRailOS-<version>-TestMaps.zip`（授权转换器回归测试输入）；
- `RELEASE-MANIFEST.json` and `SHA256SUMS-release.txt`.

Consumers only need GitHub access. Neither the application package nor an
optional map package requires Steam to download or install.

The self-contained converter asset can also be produced locally without
building the VCL application:

```powershell
pwsh -NoProfile -File tools/release/New-RailRouteConverterRelease.ps1 `
  -Version 0.1.0-alpha.1 -OutputDirectory "$env:TEMP/ChineseRailOS-assets"
```

The script runs `dotnet publish -r win-x64 --self-contained true`, rejects PDB
and map content, checks the x64 apphost plus `coreclr.dll`, `hostfxr.dll`, and
`hostpolicy.dll`, launches the packaged CLI with an invalid `DOTNET_ROOT`, and
then creates the deterministic ZIP and internal hash manifest. The generated
binaries must remain outside the Git worktree.

## External map-pack input

Map files are never read from the checkout and never uploaded as source-tree
artifacts. An authorized publisher manually stages a directory outside the Git
working tree on the self-hosted runner, then supplies its absolute path in the
workflow's `map_source_directory` input. Steam/Workshop paths, links, `.bytes`,
`.dev`, unlisted files, and files without matching SHA-256 are rejected.

The external directory contains a `map-pack.json` matching
`map-pack.schema.json` plus only the `.rly`/`.ttb` files named by its `files`
array. Example:

```json
{
  "schemaVersion": 1,
  "packId": "authorized-demo",
  "version": "0.1.0-alpha.1",
  "title": "Authorized demonstration maps",
  "copyright": "Example map authors",
  "license": "CC-BY-4.0",
  "source": "Publisher-controlled source archive",
  "permissionEvidence": "Written redistribution permission dated 2026-08-04",
  "redistributionAllowed": true,
  "sourceDateUtc": "2026-08-04T00:00:00Z",
  "files": [
    {
      "path": "example.rly",
      "displayName": "Example Railway",
      "sha256": "replace-with-64-lowercase-hex-characters"
    }
  ]
}
```

Local authorization for testing does not imply redistribution permission. Do
not set `redistributionAllowed` without evidence that covers GitHub release.

## Authorized converter test maps

The fixed five-map package produced by
`tools/map-package/New-AuthorizedMapTestPackage.ps1` is a separate asset from an
installable RailOS map pack. Manually generate it outside the repository, then
provide its absolute path in the Alpha workflow's
`authorized_test_maps_zip` input. The workflow copies it into the release set
as `ChineseRailOS-<version>-TestMaps.zip`; the original arbitrary generator
filename is not used as a public asset name.

When present, `New-ReleaseAssetManifest.ps1` invokes
`tools/map-package/Test-AuthorizedMapTestPackage.ps1` without
`-SkipConverterRead`. This performs the complete fixed allowlist, archive,
payload, SHA-256, converter-read, DEV and timetable validation. The release
manifest records the asset with kind `converter-test-maps`. Use
`-RequireAuthorizedTestMaps` to make the asset mandatory:

```powershell
dotnet build tools/RailRouteConverter/RailRouteConverter.sln -c Release
pwsh -NoProfile -File tools/release/New-ReleaseAssetManifest.ps1 `
  -AssetDirectory "$env:TEMP/ChineseRailOS-assets" `
  -Version 0.1.0-alpha.1 `
  -Commit 0123456789abcdef0123456789abcdef01234567 `
  -AuthorizedTestMapsZipPath "$env:TEMP/ChineseRailOS-assets/ChineseRailOS-0.1.0-alpha.1-TestMaps.zip" `
  -RequireAuthorizedTestMaps -RequireConverter
```

This ZIP intentionally contains authorized Rail Route source inputs and
non-operational `.dev` conversion drafts. It is allowed only through the
purpose-built validator and must never be merged into an application ZIP,
installable map ZIP, or Git tree.

Run the offline, C++Builder-independent tests with:

```powershell
pwsh -NoProfile -File tools/release/tests/ReleaseTools.Tests.ps1
```
