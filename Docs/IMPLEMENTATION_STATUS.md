# ChineseRailOS implementation status

Status date: 2026-08-04. This file records evidence and limitations; it is not a
release claim.

| Milestone | Implemented | Remaining acceptance evidence |
| --- | --- | --- |
| M1 localization | 276-key flat UTF-8 JSON parity, placeholder/fallback validation, persisted language menu, localized top/submenus, timetable editor, core track-build diagnostics and common runtime messages (including the `.rly` not-ready warning); machine-readable English-leakage audit and review allowlist | Full CHM and rare internal consistency diagnostics remain intentionally outside the first formal translation scope; audit candidates are reviewed incrementally rather than hidden by a global exemption |
| M2 voice | Structured approach/entry/ready/arrival/pass/departure/direction/late/SPAD/emergency/derailment/collision events; independent Chinese formatter; bounded priority queue, cooldown, master/per-event controls, WAV-first local packs, background SAPI and finite shutdown; visual settings dialog, persisted voice/rate/volume/category controls, non-sensitive diagnostics, licensed-pack schema and validator | Collect optional audible scenario recordings for release QA; online TTS remains a separate disabled-by-default plugin contract |
| M3 map proof | Bounded legacy/LZ4 readers, independently encoded legacy track alphabet, deterministic `.dev`, operational timing-point names, complete RailOS external-link catalog and reciprocal validator/report; alpha.2 regenerated all five authorized local maps without connection errors, including junction expansion and Qinhuangdao scale 2; synthetic `.dev` passed Track Build, was saved as native `.rly`, and real 南通/南京枢纽 GBK drafts opened in RailOS with Chinese titles | Complex source geometry still requires the warnings/report, local screenshot comparison and manual editor inspection |
| M4 timetable | Point-to-point draft, editable performance JSON and NUL-delimited `.ttb`; synthetic timetable passed the second RailOS integrity check, entered operation, advanced the clock and instantiated T001 | Complex source operations remain governed by the M5 evidence rule |
| M5 compatibility | Synthetic regression plus ordered local tests of authorized legacy, SavedGame 2.0.11, 2.2.5 and 2.3.24 maps; 2.3 `modelObjectData` mapper; legacy signal overlays; tight/loose diagonals, switches, crossings, tunnels, portals, buffers, platforms and depot candidates; unsupported masks fail closed and uncertain platform orientation or operations are reported rather than guessed | Screenshot-only recognition cannot prove crossing, route, signal or timetable semantics; Track Build acceptance remains mandatory |

No subscribed Workshop source, derived map, commercial translation, recorded
voice or local conversion report is tracked. `tools/RailRouteConverter/COMPATIBILITY.md`
contains hashes and aggregate local observations only. Real-map source and all
generated `.dev` files remain under the user's temporary directory. Final
C++Builder 12.1 builds passed for both Win32 and Win64 on 2026-08-04 with
0 warnings and 0 errors. The generic upstream localization candidate was built
from `upstream/Post_v2.23.4_Dev`, passed its eight-file scope check and was pushed
as `codex/upstream-localization-framework` at commit `d901352`. The P0–P5 evidence
matrix and remaining release conditions are tracked in `Docs/P0_P5_ROADMAP.md`
and `Docs/P0_P5_COMPLETION_REPORT.md`.
