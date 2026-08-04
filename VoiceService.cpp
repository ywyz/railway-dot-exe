// VoiceService.cpp

#include "VoiceService.h"

#include <sapi.h>
#include <mmsystem.h>
#include <cwchar>
#include <deque>
#include <vector>

// Omit a platform-specific extension: C++Builder uses .lib for Win32 and .a
// import libraries for Win64.
#pragma comment(lib, "ole32")
#pragma comment(lib, "winmm")

namespace
{
int ClampVolume(int volume)
{
    if(volume < 0)
    {
        return 0;
    }
    if(volume > 100)
    {
        return 100;
    }
    return volume;
}

int ClampSpeechRate(int rate)
{
    if(rate < 1)
    {
        return 1;
    }
    if(rate > 7)
    {
        return 7;
    }
    return rate;
}

int ToSapiRate(int rate)
{
    // Keep the user-facing railroutehelper-compatible 1..7 scale while
    // mapping it onto SAPI's -10..10 range. Four is neutral.
    return (ClampSpeechRate(rate) - 4) * 2;
}

UnicodeString TokenString(ISpObjectToken *token, const wchar_t *valueName)
{
    wchar_t *value = 0;
    UnicodeString result;
    if(token != 0 && SUCCEEDED(token->GetStringValue(valueName, &value)) && value != 0)
    {
        result = UnicodeString(value);
        CoTaskMemFree(value);
    }
    return result;
}

bool ValidType(TVoiceEventType type)
{
    return static_cast<int>(type) >= 0 && static_cast<int>(type) < veEventTypeCount;
}

class TWindowsSapiVoiceOutput : public IVoiceOutput
{
private:
    enum TClipResult
    {
        crMissing,
        crCompleted,
        crCancelled,
        crFailed
    };

    ISpVoice *Voice;
    bool ComInitialized;
    UnicodeString RequestedTokenId;
    int RequestedRate;
    UnicodeString AudioPackDirectory;

    UnicodeString EffectiveAudioPackDirectory() const
    {
        if(!AudioPackDirectory.Trim().IsEmpty())
        {
            return AudioPackDirectory.Trim();
        }
        wchar_t modulePath[MAX_PATH + 1] = {0};
        GetModuleFileNameW(0, modulePath, MAX_PATH);
        UnicodeString path(modulePath);
        const int slash = path.LastDelimiter(L"\\/");
        if(slash > 0)
        {
            path = path.SubString(1, slash);
        }
        return path + UnicodeString(L"VoicePacks\\zh-CN");
    }

    UnicodeString ClipPath(const UnicodeString &text) const
    {
        unsigned __int64 hash = 14695981039346656037ULL;
        for(int index = 1; index <= text.Length(); ++index)
        {
            const unsigned int value = static_cast<unsigned int>(text[index]);
            hash ^= value & 0xff;
            hash *= 1099511628211ULL;
            hash ^= (value >> 8) & 0xff;
            hash *= 1099511628211ULL;
        }
        wchar_t fileName[64] = {0};
        std::swprintf(fileName, 64, L"utterance-%016llx.wav", hash);
        return EffectiveAudioPackDirectory() + UnicodeString(L"\\") +
            UnicodeString(fileName);
    }

    TClipResult PlayPackClip(const UnicodeString &text, int volume,
        HANDLE stopEvent, HANDLE interruptEvent)
    {
        const UnicodeString path = ClipPath(text);
        const DWORD attributes = GetFileAttributesW(path.c_str());
        if(attributes == INVALID_FILE_ATTRIBUTES ||
            (attributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
        {
            return crMissing;
        }

        mciSendStringW(L"close RailOSVoiceClip", 0, 0, 0);
        const UnicodeString openCommand = UnicodeString(L"open \"") + path +
            UnicodeString(L"\" type waveaudio alias RailOSVoiceClip");
        if(mciSendStringW(openCommand.c_str(), 0, 0, 0) != 0)
        {
            return crFailed;
        }
        const UnicodeString volumeCommand = UnicodeString(L"setaudio RailOSVoiceClip volume to ") +
            UnicodeString(ClampVolume(volume) * 10);
        mciSendStringW(volumeCommand.c_str(), 0, 0, 0);
        if(mciSendStringW(L"play RailOSVoiceClip", 0, 0, 0) != 0)
        {
            mciSendStringW(L"close RailOSVoiceClip", 0, 0, 0);
            return crFailed;
        }

        HANDLE cancellation[2] = {stopEvent, interruptEvent};
        for(;;)
        {
            if(WaitForMultipleObjects(2, cancellation, false, 50) != WAIT_TIMEOUT)
            {
                mciSendStringW(L"stop RailOSVoiceClip", 0, 0, 0);
                mciSendStringW(L"close RailOSVoiceClip", 0, 0, 0);
                return crCancelled;
            }
            wchar_t mode[32] = {0};
            if(mciSendStringW(L"status RailOSVoiceClip mode", mode, 32, 0) != 0)
            {
                mciSendStringW(L"close RailOSVoiceClip", 0, 0, 0);
                return crFailed;
            }
            if(lstrcmpiW(mode, L"stopped") == 0)
            {
                mciSendStringW(L"close RailOSVoiceClip", 0, 0, 0);
                return crCompleted;
            }
        }
    }

    bool SelectRequestedVoice()
    {
        if(RequestedTokenId.IsEmpty())
        {
            return false;
        }
        ISpObjectToken *token = 0;
        HRESULT result = CoCreateInstance(CLSID_SpObjectToken, 0,
            CLSCTX_INPROC_SERVER, IID_ISpObjectToken,
            reinterpret_cast<void **>(&token));
        if(SUCCEEDED(result) && token != 0)
        {
            result = token->SetId(0, RequestedTokenId.c_str(), false);
        }
        const bool selected = SUCCEEDED(result) && token != 0 &&
            SUCCEEDED(Voice->SetVoice(token));
        if(token != 0)
        {
            token->Release();
        }
        return selected;
    }

    bool SelectSimplifiedChineseVoice()
    {
        ISpObjectTokenCategory *category = 0;
        IEnumSpObjectTokens *tokens = 0;
        ISpObjectToken *token = 0;
        bool selected = false;

        HRESULT result = CoCreateInstance(CLSID_SpObjectTokenCategory, 0,
            CLSCTX_INPROC_SERVER, IID_ISpObjectTokenCategory,
            reinterpret_cast<void **>(&category));
        if(SUCCEEDED(result))
        {
            result = category->SetId(SPCAT_VOICES, false);
        }
        if(SUCCEEDED(result))
        {
            // 0804 is zh-CN. SAPI token attributes store the LCID as hex.
            result = category->EnumTokens(L"Language=804", 0, &tokens);
        }
        if(SUCCEEDED(result) && tokens != 0 && tokens->Next(1, &token, 0) == S_OK)
        {
            selected = SUCCEEDED(Voice->SetVoice(token));
        }

        if(token != 0)
        {
            token->Release();
        }
        if(tokens != 0)
        {
            tokens->Release();
        }
        if(category != 0)
        {
            category->Release();
        }
        return selected;
    }

    void Cancel()
    {
        if(Voice != 0)
        {
            Voice->Speak(0, static_cast<SPEAKFLAGS>(SPF_ASYNC | SPF_PURGEBEFORESPEAK), 0);
        }
    }

public:
    TWindowsSapiVoiceOutput() : Voice(0), ComInitialized(false), RequestedRate(4)
    {
    }

    virtual ~TWindowsSapiVoiceOutput()
    {
        Shutdown();
    }

    virtual bool Initialize(UnicodeString &warning)
    {
        HRESULT result = CoInitializeEx(0, COINIT_APARTMENTTHREADED);
        if(SUCCEEDED(result))
        {
            ComInitialized = true;
        }
        else if(result != RPC_E_CHANGED_MODE)
        {
            // MCI WAV playback does not require COM. Keep the adapter alive so
            // a complete local voice pack remains usable without SAPI.
            warning = UnicodeString(L"voice.status.sapi_initialization_failed");
            return true;
        }

        result = CoCreateInstance(CLSID_SpVoice, 0, CLSCTX_ALL, IID_ISpVoice,
            reinterpret_cast<void **>(&Voice));
        if(FAILED(result) || Voice == 0)
        {
            warning = UnicodeString(L"voice.status.sapi_unavailable");
            // A matching WAV clip is still a valid offline output. Missing
            // clips fail independently and never reach simulation code.
            return true;
        }

        if(!SelectRequestedVoice() && !SelectSimplifiedChineseVoice())
        {
            // Retain SAPI's default voice. This is deliberately a warning,
            // never a simulation error and never a reason to use the network.
            warning = UnicodeString(L"voice.status.default_voice_fallback");
        }
        Voice->SetRate(ToSapiRate(RequestedRate));
        return true;
    }

    virtual void Configure(const UnicodeString &voiceTokenId, int speechRate)
    {
        RequestedTokenId = voiceTokenId;
        RequestedRate = ClampSpeechRate(speechRate);
    }

    virtual void ConfigureAudioPack(const UnicodeString &audioPackDirectory)
    {
        AudioPackDirectory = audioPackDirectory;
    }

    virtual bool Speak(const UnicodeString &text, int volume, HANDLE stopEvent,
        HANDLE interruptEvent)
    {
        const TClipResult clipResult = PlayPackClip(text, volume, stopEvent,
            interruptEvent);
        if(clipResult == crCompleted || clipResult == crCancelled)
        {
            return true;
        }

        // Local licensed WAV is preferred. SAPI is the offline fallback for
        // a missing or invalid clip, but WAV-only installations also work.
        if(Voice == 0)
        {
            return false;
        }

        Voice->SetVolume(static_cast<USHORT>(ClampVolume(volume)));
        HRESULT result = Voice->Speak(text.c_str(),
            static_cast<SPEAKFLAGS>(SPF_ASYNC | SPF_IS_NOT_XML), 0);
        if(FAILED(result))
        {
            return false;
        }

        HANDLE cancellation[2] = {stopEvent, interruptEvent};
        for(;;)
        {
            if(WaitForMultipleObjects(2, cancellation, false, 50) != WAIT_TIMEOUT)
            {
                Cancel();
                return true;
            }
            result = Voice->WaitUntilDone(0);
            if(result == S_OK)
            {
                return true;
            }
            if(FAILED(result))
            {
                Cancel();
                return false;
            }
        }
    }

    virtual void Shutdown()
    {
        Cancel();
        if(Voice != 0)
        {
            Voice->Release();
            Voice = 0;
        }
        if(ComInitialized)
        {
            CoUninitialize();
            ComInitialized = false;
        }
    }
};
}

TVoiceEventSettings::TVoiceEventSettings() :
    Enabled(true), Volume(100), CooldownMilliseconds(30000)
{
}

TVoiceServiceConfig::TVoiceServiceConfig() :
    Enabled(true), MasterVolume(100), SpeechRate(4), QueueCapacity(32),
    ShutdownWaitMilliseconds(250)
{
    Events[veTrainLate].CooldownMilliseconds = 120000;
    Events[veSignalPassedAtDanger].CooldownMilliseconds = 5000;
    Events[veEmergencyBrake].CooldownMilliseconds = 5000;
    Events[veDerailment].CooldownMilliseconds = 5000;
    Events[veCollision].CooldownMilliseconds = 5000;
    Events[veSafetyReminder].CooldownMilliseconds = 10000;
}

TVoiceServiceStatistics::TVoiceServiceStatistics() :
    Accepted(0), Spoken(0), Throttled(0), Dropped(0), Evicted(0),
    OutputFailures(0)
{
}

struct TVoiceService::TSharedState
{
    struct TQueuedEvent
    {
        TVoiceEvent Event;
        UnicodeString PreviewText;
        bool Force;
        unsigned __int64 Sequence;

        TQueuedEvent() : Force(false), Sequence(0)
        {
        }
    };

    struct TRecentEvent
    {
        UnicodeString Key;
        ULONGLONG Tick;
    };

    volatile LONG References;
    volatile LONG Stopping;
    CRITICAL_SECTION Lock;
    HANDLE StopEvent;
    HANDLE QueueEvent;
    HANDLE InterruptEvent;
    TVoiceServiceConfig Config;
    TVoiceServiceStatistics Stats;
    UnicodeString Status;
    std::deque<TQueuedEvent> Queue;
    std::vector<TRecentEvent> Recent;
    unsigned __int64 NextSequence;
    TVoiceOutputFactory OutputFactory;
    bool Speaking;
    TVoiceEventType CurrentType;

    TSharedState(const TVoiceServiceConfig &config, TVoiceOutputFactory outputFactory) :
        References(1), Stopping(0), StopEvent(0), QueueEvent(0),
        InterruptEvent(0), Config(config), Status(L"voice.status.starting"), NextSequence(0),
        OutputFactory(outputFactory), Speaking(false), CurrentType(veSafetyReminder)
    {
        if(Config.QueueCapacity == 0)
        {
            Config.QueueCapacity = 1;
        }
        // Shutdown is a UI-path operation. Never allow configuration to turn
        // the finite wait into a multi-second or INFINITE wait.
        if(Config.ShutdownWaitMilliseconds > 1000)
        {
            Config.ShutdownWaitMilliseconds = 1000;
        }
        Config.MasterVolume = ClampVolume(Config.MasterVolume);
        Config.SpeechRate = ClampSpeechRate(Config.SpeechRate);
        for(int index = 0; index < veEventTypeCount; ++index)
        {
            Config.Events[index].Volume = ClampVolume(Config.Events[index].Volume);
        }

        InitializeCriticalSection(&Lock);
        StopEvent = CreateEvent(0, true, false, 0);
        QueueEvent = CreateEvent(0, false, false, 0);
        InterruptEvent = CreateEvent(0, true, false, 0);
    }

    ~TSharedState()
    {
        if(InterruptEvent != 0)
        {
            CloseHandle(InterruptEvent);
        }
        if(QueueEvent != 0)
        {
            CloseHandle(QueueEvent);
        }
        if(StopEvent != 0)
        {
            CloseHandle(StopEvent);
        }
        DeleteCriticalSection(&Lock);
    }
};

IVoiceOutput *CreateWindowsSapiVoiceOutput()
{
    return new TWindowsSapiVoiceOutput();
}

bool EnumerateWindowsSapiVoices(std::vector<TVoiceDescriptor> &voices,
    UnicodeString &warning)
{
    voices.clear();
    HRESULT initialized = CoInitializeEx(0, COINIT_APARTMENTTHREADED);
    const bool uninitialize = SUCCEEDED(initialized);
    if(FAILED(initialized) && initialized != RPC_E_CHANGED_MODE)
    {
        warning = UnicodeString(L"voice.status.enumeration_failed");
        return false;
    }

    ISpObjectTokenCategory *category = 0;
    IEnumSpObjectTokens *tokens = 0;
    HRESULT result = CoCreateInstance(CLSID_SpObjectTokenCategory, 0,
        CLSCTX_INPROC_SERVER, IID_ISpObjectTokenCategory,
        reinterpret_cast<void **>(&category));
    if(SUCCEEDED(result))
    {
        result = category->SetId(SPCAT_VOICES, false);
    }
    if(SUCCEEDED(result))
    {
        result = category->EnumTokens(0, 0, &tokens);
    }
    if(SUCCEEDED(result) && tokens != 0)
    {
        ISpObjectToken *token = 0;
        while(tokens->Next(1, &token, 0) == S_OK)
        {
            TVoiceDescriptor descriptor;
            wchar_t *id = 0;
            if(SUCCEEDED(token->GetId(&id)) && id != 0)
            {
                descriptor.Id = UnicodeString(id);
                CoTaskMemFree(id);
            }
            descriptor.Name = TokenString(token, 0);
            descriptor.Language = TokenString(token, L"Language");
            if(!descriptor.Id.IsEmpty())
            {
                if(descriptor.Name.IsEmpty())
                {
                    descriptor.Name = descriptor.Id;
                }
                voices.push_back(descriptor);
            }
            token->Release();
            token = 0;
        }
        tokens->Release();
    }
    if(category != 0)
    {
        category->Release();
    }
    if(uninitialize)
    {
        CoUninitialize();
    }
    if(voices.empty())
    {
        warning = UnicodeString(L"voice.status.no_installed_voices");
        return false;
    }
    warning = UnicodeString();
    return true;
}

void TVoiceService::AddReference(TSharedState *state)
{
    InterlockedIncrement(&state->References);
}

void TVoiceService::ReleaseReference(TSharedState *state)
{
    if(InterlockedDecrement(&state->References) == 0)
    {
        delete state;
    }
}

TVoiceService::TVoiceService(const TVoiceServiceConfig &config,
    TVoiceOutputFactory outputFactory) : State(0), WorkerHandle(0)
{
    State = new TSharedState(config, outputFactory);
    if(State->StopEvent == 0 || State->QueueEvent == 0 || State->InterruptEvent == 0)
    {
        State->Status = UnicodeString(L"voice.status.synchronization_failed");
        State->Config.Enabled = false;
        return;
    }

    AddReference(State); // worker reference; released at WorkerEntry exit
    WorkerHandle = CreateThread(0, 0, WorkerEntry, State, 0, 0);
    if(WorkerHandle == 0)
    {
        ReleaseReference(State);
        State->Status = UnicodeString(L"voice.status.thread_creation_failed");
        State->Config.Enabled = false;
    }
}

TVoiceService::~TVoiceService()
{
    Stop();
    if(WorkerHandle != 0)
    {
        CloseHandle(WorkerHandle);
        WorkerHandle = 0;
    }
    ReleaseReference(State);
    State = 0;
}

bool TVoiceService::Enqueue(const TVoiceEvent &event)
{
    if(!ValidType(event.Type) || State == 0 ||
        InterlockedCompareExchange(&State->Stopping, 0, 0) != 0)
    {
        return false;
    }

    bool accepted = false;
    try
    {
        EnterCriticalSection(&State->Lock);
        // Stop() may have begun after the lock-free fast-path check above.
        // Recheck while holding the queue lock so no event is accepted once
        // shutdown has started.
        if(InterlockedCompareExchange(&State->Stopping, 0, 0) != 0)
        {
            LeaveCriticalSection(&State->Lock);
            return false;
        }
        const int eventIndex = static_cast<int>(event.Type);
        if(!State->Config.Enabled || !State->Config.Events[eventIndex].Enabled)
        {
            ++State->Stats.Dropped;
            LeaveCriticalSection(&State->Lock);
            return false;
        }

        const UnicodeString key = event.DeduplicationKey();
        const ULONGLONG now = GetTickCount64();
        const unsigned int cooldown = State->Config.Events[eventIndex].CooldownMilliseconds;
        for(std::vector<TSharedState::TRecentEvent>::iterator recent = State->Recent.begin();
            recent != State->Recent.end(); ++recent)
        {
            if(recent->Key == key && now - recent->Tick < cooldown)
            {
                ++State->Stats.Throttled;
                LeaveCriticalSection(&State->Lock);
                return false;
            }
        }

        for(std::deque<TSharedState::TQueuedEvent>::iterator queued = State->Queue.begin();
            queued != State->Queue.end(); ++queued)
        {
            if(queued->Event.DeduplicationKey() == key)
            {
                ++State->Stats.Throttled;
                LeaveCriticalSection(&State->Lock);
                return false;
            }
        }

        if(State->Queue.size() >= State->Config.QueueCapacity)
        {
            std::deque<TSharedState::TQueuedEvent>::iterator victim = State->Queue.begin();
            for(std::deque<TSharedState::TQueuedEvent>::iterator item = State->Queue.begin();
                item != State->Queue.end(); ++item)
            {
                if(item->Event.Priority < victim->Event.Priority)
                {
                    victim = item;
                }
            }
            if(event.Priority <= victim->Event.Priority)
            {
                ++State->Stats.Dropped;
                LeaveCriticalSection(&State->Lock);
                return false;
            }
            State->Queue.erase(victim);
            ++State->Stats.Evicted;
        }

        TSharedState::TQueuedEvent queued;
        queued.Event = event;
        queued.Sequence = State->NextSequence++;
        State->Queue.push_back(queued);

        TSharedState::TRecentEvent recent;
        recent.Key = key;
        recent.Tick = now;
        bool replaced = false;
        for(std::vector<TSharedState::TRecentEvent>::iterator item = State->Recent.begin();
            item != State->Recent.end(); ++item)
        {
            if(item->Key == key)
            {
                *item = recent;
                replaced = true;
                break;
            }
        }
        if(!replaced)
        {
            // Keep history bounded independently from user-supplied IDs.
            if(State->Recent.size() >= State->Config.QueueCapacity * 4)
            {
                State->Recent.erase(State->Recent.begin());
            }
            State->Recent.push_back(recent);
        }

        ++State->Stats.Accepted;
        accepted = true;
        LeaveCriticalSection(&State->Lock);
    }
    catch(...)
    {
        // No allocation or formatter failure may escape into the simulation.
        LeaveCriticalSection(&State->Lock);
        accepted = false;
    }

    if(accepted)
    {
        SetEvent(State->QueueEvent);
    }
    return accepted;
}

bool TVoiceService::Preview(const UnicodeString &text)
{
    if(State == 0 || text.Trim().IsEmpty() ||
        InterlockedCompareExchange(&State->Stopping, 0, 0) != 0)
    {
        return false;
    }
    bool accepted = false;
    try
    {
        EnterCriticalSection(&State->Lock);
        if(InterlockedCompareExchange(&State->Stopping, 0, 0) != 0)
        {
            LeaveCriticalSection(&State->Lock);
            return false;
        }
        if(State->Queue.size() >= State->Config.QueueCapacity)
        {
            State->Queue.pop_front();
            ++State->Stats.Evicted;
        }
        TSharedState::TQueuedEvent queued;
        queued.Event.Type = veSafetyReminder;
        queued.Event.Priority = vpCritical;
        queued.PreviewText = text.Trim();
        queued.Force = true;
        queued.Sequence = State->NextSequence++;
        State->Queue.push_back(queued);
        ++State->Stats.Accepted;
        accepted = true;
        LeaveCriticalSection(&State->Lock);
    }
    catch(...)
    {
        LeaveCriticalSection(&State->Lock);
    }
    if(accepted)
    {
        SetEvent(State->QueueEvent);
    }
    return accepted;
}

void TVoiceService::SetEnabled(bool enabled)
{
    if(State == 0)
    {
        return;
    }
    EnterCriticalSection(&State->Lock);
    State->Config.Enabled = enabled;
    if(!enabled)
    {
        State->Queue.clear();
        SetEvent(State->InterruptEvent);
    }
    LeaveCriticalSection(&State->Lock);
    SetEvent(State->QueueEvent);
}

bool TVoiceService::IsEnabled() const
{
    if(State == 0)
    {
        return false;
    }
    EnterCriticalSection(&State->Lock);
    const bool enabled = State->Config.Enabled;
    LeaveCriticalSection(&State->Lock);
    return enabled;
}

void TVoiceService::SetMasterVolume(int volume)
{
    if(State == 0)
    {
        return;
    }
    EnterCriticalSection(&State->Lock);
    State->Config.MasterVolume = ClampVolume(volume);
    LeaveCriticalSection(&State->Lock);
}

void TVoiceService::SetEventEnabled(TVoiceEventType type, bool enabled)
{
    if(State == 0 || !ValidType(type))
    {
        return;
    }
    EnterCriticalSection(&State->Lock);
    State->Config.Events[static_cast<int>(type)].Enabled = enabled;
    if(!enabled)
    {
        for(std::deque<TSharedState::TQueuedEvent>::iterator item = State->Queue.begin();
            item != State->Queue.end();)
        {
            if(item->Event.Type == type)
            {
                item = State->Queue.erase(item);
            }
            else
            {
                ++item;
            }
        }
        if(State->Speaking && State->CurrentType == type)
        {
            SetEvent(State->InterruptEvent);
        }
    }
    LeaveCriticalSection(&State->Lock);
}

void TVoiceService::SetEventVolume(TVoiceEventType type, int volume)
{
    if(State == 0 || !ValidType(type))
    {
        return;
    }
    EnterCriticalSection(&State->Lock);
    State->Config.Events[static_cast<int>(type)].Volume = ClampVolume(volume);
    LeaveCriticalSection(&State->Lock);
}

bool TVoiceService::Stop()
{
    if(State == 0 || WorkerHandle == 0)
    {
        return true;
    }
    InterlockedExchange(&State->Stopping, 1);
    SetEvent(State->StopEvent);
    SetEvent(State->InterruptEvent);
    SetEvent(State->QueueEvent);
    return WaitForSingleObject(WorkerHandle,
        State->Config.ShutdownWaitMilliseconds) == WAIT_OBJECT_0;
}

TVoiceServiceStatistics TVoiceService::Statistics() const
{
    TVoiceServiceStatistics result;
    if(State == 0)
    {
        return result;
    }
    EnterCriticalSection(&State->Lock);
    result = State->Stats;
    LeaveCriticalSection(&State->Lock);
    return result;
}

UnicodeString TVoiceService::LastStatus() const
{
    if(State == 0)
    {
        return UnicodeString();
    }
    EnterCriticalSection(&State->Lock);
    UnicodeString result = State->Status;
    LeaveCriticalSection(&State->Lock);
    return result;
}

DWORD WINAPI TVoiceService::WorkerEntry(void *context)
{
    TSharedState *state = static_cast<TSharedState *>(context);
    IVoiceOutput *output = 0;
    bool outputReady = false;
    try
    {
        if(state->OutputFactory != 0)
        {
            output = state->OutputFactory();
        }
        if(output != 0)
        {
            output->Configure(state->Config.VoiceTokenId, state->Config.SpeechRate);
            output->ConfigureAudioPack(state->Config.AudioPackDirectory);
            UnicodeString warning;
            outputReady = output->Initialize(warning);
            EnterCriticalSection(&state->Lock);
            state->Status = !warning.IsEmpty() ? warning :
                (outputReady ? UnicodeString(L"voice.status.ready") :
                    UnicodeString(L"voice.status.output_unavailable"));
            LeaveCriticalSection(&state->Lock);
        }
        else
        {
            EnterCriticalSection(&state->Lock);
            state->Status = UnicodeString(L"voice.status.output_unavailable");
            LeaveCriticalSection(&state->Lock);
        }

        HANDLE wakeEvents[2] = {state->StopEvent, state->QueueEvent};
        while(WaitForSingleObject(state->StopEvent, 0) != WAIT_OBJECT_0)
        {
            DWORD wake = WaitForMultipleObjects(2, wakeEvents, false, INFINITE);
            if(wake == WAIT_OBJECT_0 || wake == WAIT_FAILED)
            {
                break;
            }

            for(;;)
            {
                TVoiceEvent event;
                UnicodeString previewText;
                bool force = false;
                int volume = 100;
                bool haveEvent = false;

                EnterCriticalSection(&state->Lock);
                if(!state->Queue.empty())
                {
                    std::deque<TSharedState::TQueuedEvent>::iterator selected = state->Queue.begin();
                    for(std::deque<TSharedState::TQueuedEvent>::iterator item = state->Queue.begin();
                        item != state->Queue.end(); ++item)
                    {
                        if(item->Event.Priority > selected->Event.Priority)
                        {
                            selected = item;
                        }
                    }
                    event = selected->Event;
                    previewText = selected->PreviewText;
                    force = selected->Force;
                    state->Queue.erase(selected);
                    const TVoiceEventSettings &settings =
                        state->Config.Events[static_cast<int>(event.Type)];
                    if(force || (state->Config.Enabled && settings.Enabled))
                    {
                        volume = ClampVolume(state->Config.MasterVolume * settings.Volume / 100);
                        ResetEvent(state->InterruptEvent);
                        state->Speaking = true;
                        state->CurrentType = event.Type;
                        haveEvent = true;
                    }
                }
                LeaveCriticalSection(&state->Lock);

                if(!haveEvent)
                {
                    break;
                }

                bool spoken = false;
                if(outputReady)
                {
                    try
                    {
                        const UnicodeString message = force ? previewText :
                            FormatChineseVoiceMessage(event);
                        spoken = output->Speak(message, volume,
                            state->StopEvent, state->InterruptEvent);
                    }
                    catch(...)
                    {
                        spoken = false;
                    }
                }

                EnterCriticalSection(&state->Lock);
                state->Speaking = false;
                if(spoken)
                {
                    ++state->Stats.Spoken;
                }
                else
                {
                    ++state->Stats.OutputFailures;
                }
                LeaveCriticalSection(&state->Lock);

                if(WaitForSingleObject(state->StopEvent, 0) == WAIT_OBJECT_0)
                {
                    break;
                }
            }
        }
    }
    catch(...)
    {
        EnterCriticalSection(&state->Lock);
        state->Status = UnicodeString(L"voice.status.worker_error");
        ++state->Stats.OutputFailures;
        LeaveCriticalSection(&state->Lock);
    }

    if(output != 0)
    {
        try
        {
            output->Shutdown();
        }
        catch(...)
        {
        }
        delete output;
    }
    ReleaseReference(state);
    return 0;
}
