# ChineseRailOS third-party notices

This file identifies third-party software used by this repository or by the
Windows release package. It is an attribution and packaging inventory, not a
substitute for the complete license texts or the distributor's legal review.

## RailOS / railway.exe

ChineseRailOS is a modified version of RailOS (`railway.exe`), originally
published by the RailOS contributors. The combined source is distributed under
GPL-3.0-only; the complete license text is in the repository and release
package as `LICENSE`. The corresponding source revision is recorded in
`SOURCE.txt` and `VERSION.json`.

Upstream source: <https://github.com/AlbertBall/railway-dot-exe>

## Embarcadero C++Builder runtime

The Windows application is built with C++Builder 12.1 / BDS 23. A release ZIP
may contain only the runtime DLL/BPL files recursively required by the selected
Win32 or Win64 executable and found under the installed BDS 23 `Redist`
directory. Those files remain proprietary Embarcadero components and are
redistributed subject to the applicable RAD Studio/C++Builder license. The
exact file names, Redist-relative locations and SHA-256 hashes are generated in
`RUNTIME-DEPENDENCIES.json`; IDE `bin` files are not included.

Product information: <https://www.embarcadero.com/products/cbuilder>

## Windows speech and multimedia APIs

Offline speech uses Microsoft Windows SAPI and WinMM/MCI system interfaces.
Windows supplies these system components; ChineseRailOS does not bundle their
system DLLs, voices or media files. Availability of a particular installed
voice is controlled by the user's Windows installation.

## Rail Route converter source dependencies

The separate .NET 8 converter under `tools/RailRouteConverter` references the
following NuGet packages. They are not bundled in the C++Builder application
ZIP produced by `tools/release/New-ChineseRailOSRelease.ps1`.

- MessagePack for C# 3.1.8 — MIT; copyright Yoshifumi Kawai and contributors;
  <https://github.com/MessagePack-CSharp/MessagePack-CSharp>.
- System.Text.Encoding.CodePages 8.0.0 — MIT; copyright Microsoft Corporation;
  <https://github.com/dotnet/runtime>.

NuGet restore supplies each package's license metadata and notices. A future
standalone converter binary distribution must carry the corresponding complete
license and third-party notice files produced for that distribution.

## Content explicitly not supplied

No Steam Workshop/Rail Route map, converted map, commercial translation,
recorded voice, Windows voice package or online TTS provider SDK is included.
Optional local voice packs require their own validated manifest and
redistribution authorization.
