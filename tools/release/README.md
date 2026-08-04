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

Run the offline, C++Builder-independent tests with:

```powershell
pwsh -NoProfile -File tools/release/tests/ReleaseTools.Tests.ps1
```
