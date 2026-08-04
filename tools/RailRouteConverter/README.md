# Rail Route to RailOS converter (experimental)

This .NET 8 tool is an independent, read-only parser and draft exporter. It is
licensed GPL-3.0-only with the parent RailOS repository. It contains no Rail
Route game code or third-party Workshop content.

## Current commands

```powershell
dotnet run --project src/RailRouteConverter.Cli -- analyze C:\path\to\level.txt --report report.json
dotnet run --project src/RailRouteConverter.Cli -- convert C:\path\to\level.txt --output draft.dev --report report.json
dotnet run --project src/RailRouteConverter.Cli -- convert C:\path\to\level.txt --output draft.dev --timetable draft.ttb --profiles train-profiles.json --report report.json
```

Only when documented permission exists, an authorized report can be requested
with all three flags: `--allow-redistribution --license <SPDX-or-text>
--authorization-evidence <reference>`. Omitting either evidence value is an
error; without the explicit opt-in, output remains `local-use-only`.

`analyze` computes provenance, applies hostile-input limits, recognizes legacy
`level.txt` and MessagePack-CSharp `savedMap.bytes`, and emits a JSON report.
`convert` additionally writes a deterministic, structurally validated RailOS
`.dev` draft without overwriting an existing file. With `--timetable` and
`--profiles`, it also writes a NUL-delimited `.ttb` draft. Every source train
type must have an explicit performance profile; the converter does not apply a
hidden universal train. Both drafts must be opened, inspected, validated and
saved in RailOS before they can be treated as usable.

The default rights classification is `local-use-only`. The report deliberately
does not imply that possession, a Workshop subscription, or attribution grants
redistribution rights.

## Security model

- input is opened read-only and never modified;
- the default maximum file size is 64 MiB;
- nesting depth, individual collection length, total values, and string length
  are bounded;
- MessagePack uses `UntrustedData` security settings;
- unknown extension values are retained as opaque bytes and never activate a
  .NET type, script, command, or assembly;
- unknown positional schema fields are reported as `Unknown`, not guessed;
- output uses a new file and refuses overwrite.

## Supported mapping

- Legacy `level.txt`: header metadata, conservative ASCII grid connectivity,
  station definitions, and simple timetable rows. Rail Route's historical
  private-use glyphs remain unknown until each glyph has an evidenced mapping.
- New `savedMap.bytes`: secure decoding of ordinary MessagePack and
  MessagePack-CSharp Lz4BlockArray. The registered SavedGame 2.0.x-2.2.x schema
  maps tracks, auto blocks, tunnels, switches, signals, platforms, portals and
  buffer-stop candidates. Half-grid source coordinates use a documented 2x
  target grid. Unsupported sensor/accessory objects are counted in diagnostics.
- RailOS `.dev`: horizontal, vertical, and diagonal generic track tags, plus
  approximate switch/signal/portal tags. Every named platform is serialized as
  a RailOS inactive platform element (speed tags 76-79) at the same coordinate
  as its active track. The structural validator cross-checks platform side,
  coordinate and operational location name. The exporter uses Windows code page
  936 (GBK), matching the current RailOS `AnsiString` loader on supported
  Simplified Chinese Windows installations, so Chinese station names survive
  the `.dev` round trip. This is an explicit compatibility bridge, not a claim
  that the upstream file format is Unicode.

- RailOS `.ttb`: simple point-to-point services from the legacy reader, using
  explicit editable train-performance profiles. Complex joins, splits,
  reversals, shunting and depot semantics remain manual-only unless evidenced.

## Tests

```powershell
dotnet build RailRouteConverter.sln
dotnet run --project tests/RailRouteConverter.Tests
```

The tests use only the CC0 synthetic source files under
`../../tests/fixtures/RailRouteConverter`. The binary Lz4BlockArray fixture is
created in a temporary directory at test time and deleted afterwards.

## Data and license boundary

Never add subscribed Workshop maps, save games, or derived `.dev`/`.ttb` files
to this repository without the author's explicit redistribution permission.
Local analysis reports may expose map names and identifiers; review them before
sharing. A SHA-256 hash proves which local input was tested, but is not a copy of
the map and does not grant any rights.
