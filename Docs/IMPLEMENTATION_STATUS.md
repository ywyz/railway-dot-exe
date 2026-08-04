# ChineseRailOS implementation status

Status date: 2026-08-04. This file records evidence and limitations; it is not a
release claim.

| Milestone | Implemented | Remaining acceptance evidence |
| --- | --- | --- |
| M1 localization | 237-key flat UTF-8 JSON parity, placeholder/fallback validation, persisted language menu, localized top/submenus, timetable editor, core track-build diagnostics and common runtime messages (including the `.rly` not-ready warning); real C++Builder builds and UI walkthrough | Full CHM and rare internal consistency diagnostics remain intentionally outside the first formal translation scope |
| M2 voice | Structured approach/entry/ready/arrival/pass/departure/direction/late/SPAD/emergency/derailment/collision events; independent Chinese formatter; bounded priority queue, cooldown, master/per-event controls, WAV-first local packs, background SAPI and finite shutdown; real menu/preview responsiveness checked | Collect optional audible scenario recordings for release QA; online TTS remains a separate disabled-by-default plugin contract |
| M3 map proof | Bounded legacy/LZ4 readers, deterministic `.dev`, operational timing-point names, structural validator/report; synthetic `.dev` passed Track Build, was saved as native `.rly`, and real 南通/南京枢纽 GBK drafts opened in RailOS with Chinese titles | Complex source geometry still requires the warnings/report and manual editor inspection |
| M4 timetable | Point-to-point draft, editable performance JSON and NUL-delimited `.ttb`; synthetic timetable passed the second RailOS integrity check, entered operation, advanced the clock and instantiated T001 | Complex source operations remain governed by the M5 evidence rule |
| M5 compatibility | Synthetic regression plus ordered local tests of authorized legacy, SavedGame 2.0.11, 2.2.5 and 2.3.24 maps; 2.3 `modelObjectData` mapper; switches, signals, tunnels, portals, buffers, platforms and depot candidates; uncertain platform orientation and joins/splits/reversals/shunting are reported rather than guessed | A redistributable complex example pack needs separate author redistribution permission; local authorization alone deliberately does not permit committing it |

No subscribed Workshop source, derived map, commercial translation, recorded
voice or local conversion report is tracked. `tools/RailRouteConverter/COMPATIBILITY.md`
contains hashes and aggregate local observations only. Real-map source and all
generated `.dev` files remain under the user's temporary directory. Final
C++Builder 12.1 Debug builds passed for both Win32 and Win64 on 2026-08-04.
