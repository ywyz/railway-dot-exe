#include <vcl.h>
#pragma hdrstop

#include "CommunityVoice.h"
#include "VoiceService.h"

#pragma package(smart_init)

namespace
{
TVoiceService *VoiceService = NULL;
TVoiceServiceConfig CurrentConfig;

void StartService()
{
    // A voice allocation failure must never abort application start or leave
    // a dangling pointer behind after a settings-driven restart.
    TVoiceService *Previous = VoiceService;
    VoiceService = NULL;
    delete Previous;
    try
    {
        VoiceService = new TVoiceService(CurrentConfig);
    }
    catch(...)
    {
        VoiceService = NULL;
    }
}
}

namespace RailOSVoice
{
void Initialize(bool Enabled, int MasterVolume, bool EnterEventsEnabled,
                bool SafetyEventsEnabled, const UnicodeString &VoiceTokenId,
                int SpeechRate)
{
    TVoiceServiceConfig Config;
    Config.Enabled = Enabled;
    Config.MasterVolume = MasterVolume;
    Config.VoiceTokenId = VoiceTokenId;
    Config.SpeechRate = SpeechRate;
    Config.Events[veTrainApproachingArea].Enabled = EnterEventsEnabled;
    Config.Events[veTrainEnteredArea].Enabled = EnterEventsEnabled;
    Config.Events[veTrainReadyToDepart].Enabled = EnterEventsEnabled;
    Config.Events[veTrainLate].Enabled = EnterEventsEnabled;
    Config.Events[veTrainApproachingPass].Enabled = EnterEventsEnabled;
    Config.Events[veTrainStoppedAtStation].Enabled = EnterEventsEnabled;
    Config.Events[veTrainDeparted].Enabled = EnterEventsEnabled;
    Config.Events[veTrainPassing].Enabled = EnterEventsEnabled;
    Config.Events[veTrainDirectionChange].Enabled = EnterEventsEnabled;
    Config.Events[veSignalPassedAtDanger].Enabled = SafetyEventsEnabled;
    Config.Events[veEmergencyBrake].Enabled = SafetyEventsEnabled;
    Config.Events[veDerailment].Enabled = SafetyEventsEnabled;
    Config.Events[veCollision].Enabled = SafetyEventsEnabled;
    Config.Events[veSafetyReminder].Enabled = SafetyEventsEnabled;
    CurrentConfig = Config;
    StartService();
}

void Shutdown()
{
    delete VoiceService;
    VoiceService = NULL;
}

bool Publish(const TVoiceEvent &Event)
{
    return VoiceService != NULL && VoiceService->Enqueue(Event);
}

void SetEnabled(bool Enabled)
{
    if(VoiceService != NULL)
    {
        VoiceService->SetEnabled(Enabled);
    }
    CurrentConfig.Enabled = Enabled;
}

void SetMasterVolume(int Volume)
{
    if(VoiceService != NULL)
    {
        VoiceService->SetMasterVolume(Volume);
    }
    CurrentConfig.MasterVolume = Volume;
}

void SetEventEnabled(TVoiceEventType Type, bool Enabled)
{
    if(VoiceService != NULL)
    {
        VoiceService->SetEventEnabled(Type, Enabled);
    }
    if(static_cast<int>(Type) >= 0 && static_cast<int>(Type) < veEventTypeCount)
    {
        CurrentConfig.Events[static_cast<int>(Type)].Enabled = Enabled;
    }
}

void SetEventVolume(TVoiceEventType Type, int Volume)
{
    if(VoiceService != NULL)
    {
        VoiceService->SetEventVolume(Type, Volume);
    }
    if(static_cast<int>(Type) >= 0 && static_cast<int>(Type) < veEventTypeCount)
    {
        CurrentConfig.Events[static_cast<int>(Type)].Volume = Volume;
    }
}

void SetVoice(const UnicodeString &VoiceTokenId)
{
    CurrentConfig.VoiceTokenId = VoiceTokenId;
    if(VoiceService != NULL)
    {
        StartService();
    }
}

void SetSpeechRate(int SpeechRate)
{
    CurrentConfig.SpeechRate = SpeechRate;
    if(VoiceService != NULL)
    {
        StartService();
    }
}

void SetAudioPackDirectory(const UnicodeString &AudioPackDirectory)
{
    CurrentConfig.AudioPackDirectory = AudioPackDirectory;
    if(VoiceService != NULL)
    {
        StartService();
    }
}

bool Preview(const UnicodeString &Text)
{
    return VoiceService != NULL && VoiceService->Preview(Text);
}

UnicodeString Status()
{
    return VoiceService != NULL ? VoiceService->LastStatus() : UnicodeString();
}

bool EnumerateVoices(std::vector<TVoiceDescriptor> &Voices,
                     UnicodeString &Warning)
{
    return EnumerateWindowsSapiVoices(Voices, Warning);
}
}
