# Local Chinese voice packs

RailOS Chinese Community Edition can use optional, independently produced WAV
utterances without bundling third-party speech assets. Put PCM WAV files in:

```text
VoicePacks\zh-CN\
```

The file name is a deterministic FNV-1a hash of the exact Chinese message. Use
the included helper from the repository root:

```powershell
pwsh -File tools/VoicePack/Get-VoiceClipName.ps1 -Text '中文语音播报试听。'
```

If the matching WAV is absent, cannot be opened, or fails during playback, the
same message is spoken with the selected offline Windows SAPI voice. Playback
runs on the bounded voice worker and observes cancellation requests.

Only use recordings you created or are licensed to redistribute. Do not copy
audio from commercial builds, sellers, Rail Route, or `railroutehelper` into
this repository. The repository intentionally contains no voice recordings.
