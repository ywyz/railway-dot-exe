#include "../VoiceService.h"

#include <cassert>
#include <vector>

namespace
{
CRITICAL_SECTION RecordedLock;
std::vector<UnicodeString> RecordedText;
std::vector<int> RecordedVolume;
HANDLE SpeechObserved = 0;
HANDLE ReleaseSpeech = 0;

class TFakeVoiceOutput : public IVoiceOutput
{
public:
    virtual bool Initialize(UnicodeString &warning)
    {
        warning = UnicodeString();
        return true;
    }

    virtual bool Speak(const UnicodeString &text, int volume, HANDLE stopEvent,
        HANDLE interruptEvent)
    {
        EnterCriticalSection(&RecordedLock);
        RecordedText.push_back(text);
        RecordedVolume.push_back(volume);
        LeaveCriticalSection(&RecordedLock);
        SetEvent(SpeechObserved);

        HANDLE wake[3] = {stopEvent, interruptEvent, ReleaseSpeech};
        WaitForMultipleObjects(3, wake, false, 5000);
        return true;
    }

    virtual void Shutdown()
    {
    }
};

IVoiceOutput *CreateFakeOutput()
{
    return new TFakeVoiceOutput();
}

unsigned int RecordedCount()
{
    EnterCriticalSection(&RecordedLock);
    const unsigned int result = static_cast<unsigned int>(RecordedText.size());
    LeaveCriticalSection(&RecordedLock);
    return result;
}

bool WaitForRecordedCount(unsigned int count)
{
    const ULONGLONG deadline = GetTickCount64() + 3000;
    while(RecordedCount() < count && GetTickCount64() < deadline)
    {
        WaitForSingleObject(SpeechObserved, 25);
    }
    return RecordedCount() >= count;
}

UnicodeString RecordedMessage(unsigned int index)
{
    EnterCriticalSection(&RecordedLock);
    UnicodeString result = RecordedText[index];
    LeaveCriticalSection(&RecordedLock);
    return result;
}

int RecordedMessageVolume(unsigned int index)
{
    EnterCriticalSection(&RecordedLock);
    const int result = RecordedVolume[index];
    LeaveCriticalSection(&RecordedLock);
    return result;
}
}

int main()
{
    InitializeCriticalSection(&RecordedLock);
    SpeechObserved = CreateEvent(0, false, false, 0);
    ReleaseSpeech = CreateEvent(0, false, false, 0);
    assert(SpeechObserved != 0 && ReleaseSpeech != 0);

    TVoiceServiceConfig config;
    config.QueueCapacity = 2;
    config.MasterVolume = 50;
    config.Events[veTrainEnteredArea].Volume = 40;
    config.Events[veCollision].Enabled = false;
    TVoiceService service(config, CreateFakeOutput);

    TVoiceEvent first(veTrainLate);
    first.TrainId = UnicodeString(L"LOW-FIRST");
    first.Location = UnicodeString(L"A");
    assert(service.Enqueue(first));
    assert(!service.Enqueue(first)); // same event is inside its cooldown
    assert(WaitForRecordedCount(1));

    TVoiceEvent evicted(veTrainEnteredArea);
    evicted.TrainId = UnicodeString(L"NORMAL-EVICTED");
    evicted.Location = UnicodeString(L"B");
    assert(service.Enqueue(evicted));

    TVoiceEvent retained(veTrainEnteredArea);
    retained.TrainId = UnicodeString(L"NORMAL-RETAINED");
    retained.Location = UnicodeString(L"C");
    assert(service.Enqueue(retained));

    TVoiceEvent critical(veSignalPassedAtDanger);
    critical.TrainId = UnicodeString(L"CRITICAL");
    critical.Location = UnicodeString(L"D");
    assert(service.Enqueue(critical)); // evicts the oldest lowest priority

    TVoiceEvent disabled(veCollision);
    disabled.TrainId = UnicodeString(L"DISABLED");
    assert(!service.Enqueue(disabled));

    SetEvent(ReleaseSpeech);
    assert(WaitForRecordedCount(2));
    assert(RecordedMessage(1).Pos(L"CRITICAL") > 0);
    SetEvent(ReleaseSpeech);
    assert(WaitForRecordedCount(3));
    assert(RecordedMessage(2).Pos(L"NORMAL-RETAINED") > 0);
    assert(RecordedMessageVolume(2) == 20);
    SetEvent(ReleaseSpeech);

    const TVoiceServiceStatistics stats = service.Statistics();
    assert(stats.Accepted == 4);
    assert(stats.Throttled == 1);
    assert(stats.Evicted == 1);
    assert(stats.Dropped == 1);

    service.SetEnabled(false);
    TVoiceEvent afterDisable(veTrainEnteredArea);
    afterDisable.TrainId = UnicodeString(L"AFTER-DISABLE");
    assert(!service.Enqueue(afterDisable));
    assert(service.Stop());

    CloseHandle(ReleaseSpeech);
    CloseHandle(SpeechObserved);
    DeleteCriticalSection(&RecordedLock);
    return 0;
}
