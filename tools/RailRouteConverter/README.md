# Rail Route to RailOS converter (experimental)

This .NET 8 tool is an independent, read-only parser and draft exporter. It is
licensed GPL-3.0-only with the parent RailOS repository. It contains no Rail
Route game code or third-party Workshop content.

## Recommended project workflow

Use a `conversion-project.json` for repeatable work. `project init` records the
input reference and SHA-256 before any conversion; `project validate` rechecks
the project, path policy, input hash and optional performance-profile file;
`project convert` applies the saved rules and writes all review artifacts.

```powershell
dotnet run --project src/RailRouteConverter.Cli -- project init C:\maps\savedMap.bytes --project C:\work\nantong\conversion-project.json --scale 1 --rotation 0 --padding 10
dotnet run --project src/RailRouteConverter.Cli -- project validate C:\work\nantong\conversion-project.json
dotnet run --project src/RailRouteConverter.Cli -- project convert C:\work\nantong\conversion-project.json
dotnet run --project src/RailRouteConverter.Cli -- project convert C:\work\nantong\conversion-project.json --baseline-report previous-report.json --report-json next-report.json --report-html next-report.html --output next.dev --preview-json next-preview.json --preview-svg next-preview.svg
```

The default conversion outputs are `converted.dev`, `conversion-report.json`,
`conversion-report.html`, `topology-preview.json` and `topology-preview.svg` in
the project directory. If a relative performance profile is configured,
`converted.ttb` is also generated. Every output must be relative to the project
directory, distinct, and absent; the command performs a complete preflight and
never overwrites an artifact.

Example project (comments are explanatory only and must not appear in the JSON):

```json
{
  "schemaVersion": 1,
  "input": {
    "path": "savedMap.bytes",
    "sha256": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"
  },
  "grid": {
    "scale": 1,
    "offsetX": 0,
    "offsetY": 0,
    "rotationDegrees": 0,
    "padding": 10
  },
  "nameOverrides": {
    "rr:120:48": "南通西"
  },
  "platformOverrides": {
    "rr:120:48": "1"
  },
  "ignore": {
    "nodeIds": [],
    "sourceObjectIds": [],
    "diagnosticCodes": []
  },
  "performanceProfilesPath": "train-profiles.json",
  "authorization": {
    "authorizedForRedistribution": false,
    "licenseExpression": null,
    "evidence": null
  }
}
```

Node and source-object IDs are obtained from the first report/preview. Name and
platform overrides are keyed by canonical topology node ID. Matching simple
timetable stops are updated with an unambiguous override. Ignore rules can omit
nodes, source objects or known diagnostic codes; every ignore rule is an audit
decision, not proof that the omitted topology was safe. Error diagnostics cannot
be suppressed by an ignore rule.

An input can be stored as an absolute path, or as a relative path when it is
inside the project directory. Relative references containing `..` that escape
the directory are rejected. Performance profiles and all output paths must stay
inside the project directory; nested symbolic links and directory junctions are
also rejected. Project JSON is treated as untrusted input: it is
strict UTF-8, limited to 1 MiB and depth 32, rejects unknown properties, bounds
rule counts and strings, verifies authorization fields, and refuses conversion
when the source SHA-256 has changed.

## Direct commands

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

The direct commands remain available for one-off analysis. A project is
recommended for any map that will be converted more than once.

## Reports and topology preview

Project conversion emits both machine-readable and review-friendly artifacts:

- `conversion-report.json` contains source provenance, aggregate statistics,
  diagnostics, approximate/unknown/skipped items, endpoint and conflict
  candidates, bounded source-object mappings (10,000 sources and 100 IDs per
  source), manual review steps, output names and release classification. It does
  not contain the source map payload.
- `conversion-report.html` is a self-contained static report. Dynamic map names,
  IDs, diagnostics and labels are HTML encoded. It contains no script and does
  not fetch external content.
- `topology-preview.json` is an independent bounded topology snapshot.
- `topology-preview.svg` draws track edges, nodes and up to 2,000 named
  locations. Unknown nodes, endpoint candidates and coordinate conflicts use
  distinct colours. XML text/attributes are emitted through `XmlWriter`, so
  source strings cannot create markup.

Preview defaults are capped at 25,000 nodes, 50,000 edges, 2,000 labels and a
1600×1000 SVG; hard ceilings are 100,000 nodes, 200,000 edges, 10,000 labels and
4096×4096 pixels. Long labels and identifiers are bounded, and truncation flags
are written to preview JSON. This prevents a hostile or unusually large map
from producing an unbounded browser artifact.

Pass `--baseline-report <previous-report.json>` to compare a conversion with an
earlier schema-v2 JSON report. The new JSON and HTML show source-hash changes,
node/edge/service and warning/error count changes, plus per-diagnostic-code
deltas. Baseline comparison is diagnostic evidence; it does not by itself prove
that a route is operationally equivalent.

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
- output uses a new file and refuses overwrite;
- conversion projects reject directory traversal and changed input hashes;
- project output paths are preflighted together before the first artifact is
  created;
- HTML/SVG producers encode source-controlled text and impose output limits.

## Supported mapping

- Legacy `level.txt`: header metadata, station definitions, simple timetable
  rows, inline platform chains, and the historical compact track alphabet used
  for curves, points, crossings, one-link ends and signal overlays. The
  compatibility table records external links only and is independently
  implemented; unrecognized glyphs remain Unknown rather than guessed.
- New `savedMap.bytes`: secure decoding of ordinary MessagePack and
  MessagePack-CSharp Lz4BlockArray. The registered SavedGame 2.0.x-2.2.x schema
  maps tracks, auto blocks, tunnels, switches, signals, platforms, portals and
  buffer-stop candidates. Semaphore `GridDirection` is converted from the
  source `[row,column]` representation into directional RailOS signal tags.
  Station `platformNum -> trackRef` data binds platform identities and timetable
  stops to the physical source track instead of relying on accessory order.
  Contract-leg schedules provide service code, train type, platform, arrival
  and departure times even when `savedTimetable.scheduledTrains` is still empty.
  Half-grid source coordinates use a documented 2x target grid. Unsupported
  sensor/accessory objects are counted in diagnostics.
- RailOS `.dev`: horizontal, vertical, tight/loose diagonal, point and crossing
  tags mirrored in one catalog. The exporter expands non-native three-to-five
  direction junctions into adjacent representable cells and the validator
  rejects missing or non-reciprocal neighbours. Signal/portal semantics that
  cannot occupy the source geometry are retained as explicit review warnings,
  never as silent straight-track fallbacks. Every named platform is serialized as
  a RailOS inactive platform element (speed tags 76-79) at the same coordinate
  as its active track. The structural validator cross-checks platform side,
  coordinate and operational location name. The exporter uses Windows code page
  936 (GBK), matching the current RailOS `AnsiString` loader on supported
  Simplified Chinese Windows installations, so Chinese station names survive
  the `.dev` round trip. Every source platform also gets a visible Microsoft
  YaHei text element; a diagonal platform that RailOS cannot represent
  operationally therefore keeps its label and an explicit review warning.
  Directional signal-tag counts are recorded in the conversion report. This is
  an explicit compatibility bridge, not a claim that the upstream file format
  is Unicode.

- RailOS `.ttb`: point-to-point services from both the legacy timetable section
  and SavedGame contract-leg schedules, using explicit editable
  train-performance profiles. Legacy dwell minutes and SavedGame `from/to`
  ticks are retained as arrival/departure pairs. DEV scale and offsets are also
  applied to the timetable start coordinates. Complex joins, splits,
  reversals, shunting and depot semantics remain manual-only unless evidenced.

## Tests

```powershell
dotnet build RailRouteConverter.sln
dotnet run --project tests/RailRouteConverter.Tests
```

The test executable currently covers parsers/exporters plus project round-trip,
path traversal, hash mismatch, deterministic JSON/HTML/SVG, XSS payloads,
baseline differences, overwrite refusal and preview limits. It uses only the
CC0 synthetic source files under
`../../tests/fixtures/RailRouteConverter`. The binary Lz4BlockArray fixture is
created in a temporary directory at test time and deleted afterwards.

## Data and license boundary

Never add subscribed Workshop maps, save games, or derived `.dev`/`.ttb` files
to this repository without the author's explicit redistribution permission.
Local analysis reports may expose map names and identifiers; review them before
sharing. A SHA-256 hash proves which local input was tested, but is not a copy of
the map and does not grant any rights.

For the screenshot-assisted local QA boundary and why screenshots are not an
operational topology source by themselves, see
[`../../Docs/SCREENSHOT_MAP_WORKFLOW_ZH_CN.md`](../../Docs/SCREENSHOT_MAP_WORKFLOW_ZH_CN.md).
