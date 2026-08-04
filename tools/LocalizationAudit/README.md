# Localization audit

`Invoke-LocalizationAudit.ps1` produces a machine-readable JSON inventory of
user-visible English literals that still bypass locale resources. It scans VCL
DFM captions/hints and common C++ UI sinks (`Caption`, `ShowMessage`,
`MessageBox`, dialog titles and filters). Each finding contains a stable ID,
source file/line/sink, proposed resource key and review state.

It also emits a resource inventory with English text, Chinese-key parity,
source-reference presence and a verification-state skeleton. The scanner is an
aid to review rather than proof that every string is reachable at runtime.

```powershell
pwsh tools/LocalizationAudit/Invoke-LocalizationAudit.ps1 `
  -Output artifacts/localization-audit.json
```

Use `-FailOnFindings` in a cleanup gate. Existing intentional literals require
a narrow rule in `allowlist.json` with file/sink/text patterns and a reason.
Broad wildcards are not accepted in review.
