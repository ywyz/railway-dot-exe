# RailOS localization resources

This document describes the M1 localization contract introduced by
`Localization.h` and `Localization.cpp`. The implementation is deliberately
independent from individual VCL forms so UI strings can be migrated in small,
reviewable changes.

## Resource format

Locale resources are flat JSON objects stored in `Locales/<locale>.json`.
Files must be UTF-8 without a byte-order mark. Every value must be a JSON
string. Keys are stable identifiers and never use the displayed English text:

```json
{
  "menu.file.load_railway": "Load railway",
  "message.train.entering": "Train {trainId:text} is approaching the operating area at {location:location}."
}
```

`en-GB` is authoritative. Other locales may omit entries at runtime, in which
case English is displayed. The repository validator requires complete key
parity for shipped locales.

Placeholders have the form `{name:type}`. Supported types are `text`, `int`,
`number`, `time`, and `location`. A translation must preserve every placeholder
name, occurrence count, and type. Types are a validation contract; callers pass
already formatted `UnicodeString` values so RailOS remains in control of time
and number formatting.

## Runtime behaviour

Typical integration from a VCL unit is:

```cpp
#include "Localization.h"

RailOSLocalization::TLocalization Locale;
Locale.LoadFromDirectory(LocaleDirectory, L"zh-CN");
FileMenu->Caption = Locale.Text(L"menu.file");

std::vector<RailOSLocalization::TFormatArgument> Values;
Values.push_back({L"trainId", TrainId});
Values.push_back({L"location", LocationName});
StatusLabel->Caption = Locale.Format(L"message.train.entering", Values);
```

All public text values and arguments use `UnicodeString`. No conversion through
the active Windows code page is required.

Loading is fail-safe:

- a missing or malformed selected locale selects `en-GB`;
- a missing key uses the matching `en-GB` value;
- an unknown key or a placeholder mismatch is ignored and diagnosed;
- a missing or malformed `en-GB.json` installs a minimal built-in English set;
- a key absent even from English is displayed as `[key]`, making omissions
  visible without terminating the application.

`Diagnostics()` is intended to be copied into the normal RailOS diagnostic log
by the eventual application integration. The loader itself does not display UI
or write files.

## Validation

Run either command from the repository root:

```powershell
pwsh -NoProfile -File tests/localization/Validate-Locales.ps1
python tests/localization/validate_locales.py
```

The validator rejects invalid UTF-8, a BOM, malformed JSON, duplicate or
unstable keys, non-string values, missing/extra keys, malformed placeholders,
and placeholder name/count/type mismatches. It also exercises missing-entry and
damaged-entry fallback using an in-memory fixture.

`Localization.cpp` and `Localization.h` are registered in `railway.cbproj` and
the main form owns the runtime service. New UI migrations should use stable keys
and `UnicodeString`; do not add language conditionals to simulation code.
