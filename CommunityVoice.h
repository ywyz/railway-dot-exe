#ifndef CommunityVoiceH
#define CommunityVoiceH

#include "VoiceEvent.h"
#include "VoiceService.h"
#include <vector>

namespace RailOSVoice
{
void Initialize(bool Enabled, int MasterVolume, bool EnterEventsEnabled,
                bool SafetyEventsEnabled, const UnicodeString &VoiceTokenId,
                int SpeechRate);
void Shutdown();
bool Publish(const TVoiceEvent &Event);
void SetEnabled(bool Enabled);
void SetMasterVolume(int Volume);
void SetEventEnabled(TVoiceEventType Type, bool Enabled);
void SetEventVolume(TVoiceEventType Type, int Volume);
void SetVoice(const UnicodeString &VoiceTokenId);
void SetSpeechRate(int SpeechRate);
void SetAudioPackDirectory(const UnicodeString &AudioPackDirectory);
bool Preview(const UnicodeString &Text);
UnicodeString Status();
bool EnumerateVoices(std::vector<TVoiceDescriptor> &Voices,
                     UnicodeString &Warning);
}

#endif
