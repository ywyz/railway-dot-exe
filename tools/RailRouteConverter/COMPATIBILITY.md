# Local compatibility observations

Observation date: 2026-08-04. These inputs were read in place from the user's
Steam Workshop directory. Neither source bytes nor converted derivatives are
included in this repository.

| Order | Test input | Workshop ID | Format/version | Bytes | SHA-256 | Converted topology |
| ---: | --- | ---: | --- | ---: | --- | --- |
| 1 | 上海虹桥（地图标题“虹桥站”） | 2614375965 | legacy JSON header, game 1.1.20 | 140776 | `0993411bb693b155aecd8835f2b48a538037e715abeb84cf785f6c2bfd873273` | 1,389 nodes, 1,436 links, 107 draft services; 204 proprietary track cells and 115 signal overlays mapped |
| 2 | 南京南站 | 2544936506 | legacy text | 45044 | `d06b91db8cdc444c07d1466f61c8a8976020a6469842ea2c6340252f51fa64f8` | 1,910 nodes, 1,962 links, 10 draft services; 157 proprietary track cells and 92 signal overlays mapped |
| 3 | 南通站 | 3333279742 | SavedGame 2.2.5 | 105922 | `fdf78a832cfec7912fdf73134c0b8be2a692bb1358f060100e11d8213a9c901b` | 2,576 nodes and 2,662 links; non-native junctions split and validated |
| 4 | 秦皇岛枢纽 | 3722742981 | SavedGame 2.3.24 `modelObjectData` | 488048 | `1540d814f6a2e88d1423569b074d7d83eab13f7a21d28bfae7b655db3eebb75a` | 20,187 nodes and 20,446 links; export scale 2 reserves junction-split cells |
| 5 | 南京枢纽 | 2603402768 | SavedGame 2.0.11 | 681786 | `1d4a47e5106636e0ea524270af5e726bf2241e74d707852d4d82192211d1e245` | 13,604 nodes and 13,989 links; reciprocal DEV validation passed |

The source maps, local reports and derived `.dev` files remain outside the Git
working tree. Each generated `.dev` passed the independent structural validator.
The GBK exports for 南通站 and 南京枢纽 were also opened successfully by the
actual C++Builder RailOS executable as editable development railways, with their
Chinese titles intact. These observations prove bounded parsing, registered
field mapping, structural serialization and application-level loading; they do
not prove that every complex geometry is operationally equivalent. Possession
and local testing do not grant redistribution rights.

The alpha.1 converted-map drafts are superseded: their generic-tag fallback did
not encode diagonal and point links, so the RailOS display could show detached
segments. Alpha.2 selects tags by external connection mask, expands junctions
that cannot fit one RailOS cell, and rejects any non-reciprocal result before a
DEV is written. Screenshots remain local visual references and are not topology
or operational-semantic evidence by themselves.

## P4 project-workflow rerun

On 2026-08-04 the five inputs above were processed again, in the listed order,
using a fresh local-only directory for every map and the exact sequence
`project init`, `project validate`, `project convert`. Every project revalidated
its recorded input SHA-256 and produced a schema-v2 JSON/HTML report, a
schema-v1 bounded JSON/SVG topology preview and a structurally valid `.dev`
without overwriting an existing artifact. Aggregate node/link counts matched
the table. The project files, reports, previews and converted files remained in
the system temporary directory and were not added to Git.

The alpha.2 Shanghai Hongqiao and Nantong DEV drafts were then loaded in
ChineseRailOS and inspected at both full extent and a magnified diagonal or
crossing area. Their diagonal cells rendered as continuous RailOS links rather
than the detached short segments seen in alpha.1. This is a display-connectivity
acceptance check only; it does not replace Track Build or prove route semantics.
