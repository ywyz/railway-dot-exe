# Offline voice-pack contract

An offline pack is a directory containing `manifest.json` and only the declared
audio clips. The manifest records a stable clip key, relative filename, SHA-256,
author, source and licence. `voice-pack.schema.json` is the portable JSON Schema;
`Test-VoicePack.ps1` performs filesystem and integrity checks that JSON Schema
cannot express.

```powershell
pwsh tools/VoicePack/Test-VoicePack.ps1 -Manifest VoicePacks/zh-CN/manifest.json
```

The validator rejects absolute paths, `.`/`..` segments, path escape through a
resolved link, duplicate keys/files, missing or hash-mismatched files, unsafe
extensions and undeclared audio. A pack must use audio it is legally permitted
to redistribute; the main repository intentionally contains no voice assets.

Minimal shape:

```json
{
  "schemaVersion": 1,
  "id": "example.zh-cn",
  "locale": "zh-CN",
  "version": "1.0.0",
  "author": { "name": "Example", "url": "https://example.invalid/author" },
  "source": { "name": "Original recordings", "url": "https://example.invalid/source" },
  "license": { "spdxId": "CC-BY-4.0", "name": "Creative Commons Attribution 4.0", "url": "https://creativecommons.org/licenses/by/4.0/" },
  "clips": [
    { "key": "voice.clip.train.entered_area", "file": "entered-area.wav", "sha256": "64-lower-case-hex-characters" }
  ]
}
```
