# Building ChineseRailOS

## RailOS application

The application remains a Windows VCL project. The first-version baseline is
RAD Studio/C++Builder **12.1 Athens Community Edition** (`BDS 23.0`). Install both the Win32 and Win64 C++
desktop toolchains; an IDE-only installation is insufficient.

From a RAD Studio command prompt:

```bat
MSBuild railway.cbproj /t:Build /p:Config=Debug /p:Platform=Win64
```

The primary compatibility target is Windows 10/11 x64. Both Win32 and Win64
executables are release targets; each architecture must be built and smoke-tested separately.
During development, launch the executable from a RAD Studio command prompt (or
another process with the matching `Studio\23.0\bin` runtime on `PATH`). A bare
launch of the package-linked executable before deployment will correctly report
missing `rtl290.bpl`; the release package must use the redistributable files
listed below instead of relying on the IDE installation.

## Runtime redistribution inventory

The package-linked Win32 build imports the following C++Builder 12.1 files,
confirmed with `tdump -em railway.exe`:

- `rtl290.bpl`, `vcl290.bpl`, `vclimg290.bpl`;
- `IndySystem290.bpl`, `IndyCore290.bpl`;
- `borlndmm.dll`, `cc32c290mt.dll`.

The Win64 build uses the corresponding `290` Win64 BPLs plus
`borlndmm.dll` and the imported `cc64290.dll`/`cc64290mt.dll` variant shown by
`tdump` for that build. Release automation must copy only the files actually
imported by the executable from the matching
`Studio\23.0\Redist\win32` or `Redist\win64` directory. It must not copy files
from the IDE `bin` directory. Windows system DLLs and SAPI voices are not
bundled. The publisher must verify redistribution rights against the installed
C++Builder license and current Embarcadero deployment documentation before a
public binary release.

Copy the `Locales` directory beside the built executable before exercising the
language menu. Windows SAPI headers/libraries and a Windows voice are required
for audible output; absence of a Chinese voice is a supported fallback case.

## Automated checks

```powershell
pwsh -NoProfile -File tests/localization/Validate-Locales.ps1
pwsh -NoProfile -File tests/VoiceServiceContract.Tests.ps1
dotnet build tools/RailRouteConverter/RailRouteConverter.sln
dotnet run --project tools/RailRouteConverter/tests/RailRouteConverter.Tests
```

The repository tests use synthetic CC0 fixtures only. Local Workshop files and
their derived outputs must stay outside the working tree.

## Release boundary

The parent project and new source are GPL-3.0. A binary release must retain the
upstream attribution and offer corresponding source. Windows SAPI is invoked as
an operating-system service; no voice recording is bundled. Workshop content is
not part of the source or binary release.
