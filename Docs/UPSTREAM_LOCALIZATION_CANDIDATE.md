# Language-neutral localization candidate

This candidate adds a deliberately small localization seam to RailOS without
shipping any non-English translation, region-specific behaviour, voice feature,
map content, or converter.

Locale resources are flat UTF-8 JSON objects in `Locales/`. Each file declares
its locale identifier and display name through `meta.locale` and `meta.name`.
The identifier must match the filename and may contain only ASCII letters,
digits, hyphens, and underscores. This prevents a locale selection from being
used as an arbitrary file path.

`en-GB.json` is the complete fallback contract. A missing locale, key, or
damaged placeholder falls back to English. Unknown keys remain visible as a
bracketed key so that incomplete integrations are diagnosable.

The first integration covers the top-level menus and common file/help entries.
Installed locales are discovered at startup, shown in a radio-button language
menu, and persisted through the existing `Config.txt` mechanism. Future changes
can move additional captions behind stable keys in reviewable slices.

Run the resource contract check with:

```powershell
pwsh -NoProfile -File tests/localization/Test-LocalizationContract.ps1
```
