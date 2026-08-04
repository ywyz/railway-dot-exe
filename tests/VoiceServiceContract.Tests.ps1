$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$eventHeader = Get-Content -Raw -LiteralPath (Join-Path $root 'VoiceEvent.h')
$eventSource = Get-Content -Raw -LiteralPath (Join-Path $root 'VoiceEvent.cpp')
$serviceHeader = Get-Content -Raw -LiteralPath (Join-Path $root 'VoiceService.h')
$serviceSource = Get-Content -Raw -LiteralPath (Join-Path $root 'VoiceService.cpp')
$communityHeader = Get-Content -Raw -LiteralPath (Join-Path $root 'CommunityVoice.h')
$communitySource = Get-Content -Raw -LiteralPath (Join-Path $root 'CommunityVoice.cpp')
$trainSource = Get-Content -Raw -LiteralPath (Join-Path $root 'TrainUnit.cpp')
$interfaceSource = Get-Content -Raw -LiteralPath (Join-Path $root 'InterfaceUnit.cpp')

if ([regex]::IsMatch($serviceSource, '[\p{IsCJKUnifiedIdeographs}]')) {
    throw 'VoiceService.cpp contains hard-coded Chinese status text; expose a locale resource key instead.'
}

$requiredEventTokens = @(
    'veTrainApproachingArea', 'veTrainEnteredArea',
    'veTrainApproachingPass', 'veTrainStoppedAtStation',
    'veTrainDeparted', 'veTrainPassing', 'veTrainDirectionChange',
    'veSignalPassedAtDanger', 'veEmergencyBrake',
    'veDerailment', 'veCollision'
)
foreach ($token in $requiredEventTokens) {
    if ($eventHeader -notmatch [regex]::Escape($token)) {
        throw "Missing structured event: $token"
    }
}

$requiredServiceTokens = @(
    'QueueCapacity', 'CooldownMilliseconds', 'SetEnabled',
    'SetEventEnabled', 'SetEventVolume', 'SetMasterVolume',
    'CreateThread', 'WaitForMultipleObjects', 'SPF_PURGEBEFORESPEAK',
    'Language=804', 'ShutdownWaitMilliseconds', 'SpeechRate',
    'VoiceTokenId', 'EnumerateWindowsSapiVoices', 'Preview',
    'AudioPackDirectory', 'mciSendStringW'
)
foreach ($token in $requiredServiceTokens) {
    if (($serviceHeader + $serviceSource) -notmatch [regex]::Escape($token)) {
        throw "Missing service contract token: $token"
    }
}

# Enqueue/Preview have a lock-free shutdown fast path for responsiveness, but
# must recheck under the queue lock to close the Stop() race window.
$shutdownRechecks = [regex]::Matches(
    $serviceSource,
    'EnterCriticalSection\(&State->Lock\);\s*(?://[^\r\n]*\r?\n\s*)*if\(InterlockedCompareExchange\(&State->Stopping, 0, 0\) != 0\)')
if ($shutdownRechecks.Count -lt 2) {
    throw 'Enqueue and Preview must recheck shutdown while holding the queue lock.'
}

if (($serviceSource + $eventSource) -match 'https?://|Edge\s*TTS|C:\\Windows\\Media') {
    throw 'Voice core must not use online TTS or hard-coded system media.'
}

$bundledAudio = git -C $root ls-files |
    Where-Object { [IO.Path]::GetExtension($_) -match '^\.(wav|mp3|ogg|flac)$' }
if ($bundledAudio) {
    throw 'The repository must not bundle third-party or commercial voice assets.'
}

if ($eventSource -notmatch 'veTrainEnteredArea' -or $eventSource -notmatch 'veSignalPassedAtDanger') {
    throw 'Required entering-area or SPAD presentation branch is missing.'
}

# Definitions alone are insufficient: M2 requires real post-action producers.
foreach ($producer in @('VoiceType\s*=\s*veTrainEnteredArea',
                         'TVoiceEvent\s+\w+\(veTrainApproachingArea\)',
                         'TVoiceEvent\s+\w+\(veTrainReadyToDepart\)',
                         'TVoiceEvent\s+\w+\(veTrainApproachingPass\)',
                         'TVoiceEvent\s+\w+\(veTrainLate\)',
                         'TVoiceEvent\s+\w+\(veEmergencyBrake\)',
                         'TVoiceEvent\(veSignalPassedAtDanger\)',
                         'RailOSVoice::Publish')) {
    if (($trainSource + $interfaceSource) -notmatch $producer) {
        throw "Missing integrated train-event producer: $producer"
    }
}

foreach ($field in @('Destination\s*=', 'NextLocation\s*=',
                      'NextLocationNonStop\s*=')) {
    if ($trainSource -notmatch $field) {
        throw "Missing structured operational field assignment: $field"
    }
}

# A WAV-only installation must work: clip playback has to be attempted before
# rejecting an unavailable SAPI voice.
$speakStart = $serviceSource.IndexOf('virtual bool Speak(const UnicodeString &text')
$clipAttempt = $serviceSource.IndexOf('PlayPackClip(text', $speakStart)
$sapiGuard = $serviceSource.IndexOf('if(Voice == 0)', $clipAttempt)
if ($speakStart -lt 0 -or $clipAttempt -lt $speakStart -or $sapiGuard -lt $clipAttempt) {
    throw 'WAV-first, SAPI-fallback ordering is not preserved.'
}

foreach ($api in @('SetEventVolume', 'SetAudioPackDirectory')) {
    if (($communityHeader + $communitySource) -notmatch [regex]::Escape($api)) {
        throw "Community voice facade is missing: $api"
    }
}
if ($communitySource -notmatch 'VoiceService = NULL;\s*delete Previous;' -or
    $communitySource -notmatch 'catch\(\.\.\.\)') {
    throw 'Voice service restart is not failure-isolated.'
}

$clipHelper = Join-Path $root 'tools\VoicePack\Get-VoiceClipName.ps1'
$clipName = & $clipHelper -Text '中文语音播报试听。'
if ($clipName -ne 'utterance-35dfcc9098dadcc8.wav') {
    throw "Voice-pack hash contract changed unexpectedly: $clipName"
}

Write-Output 'Voice service contract checks passed.'
