// VoiceService.h
/*
      Asynchronous offline voice service for Railway Operation Simulator.
      Copyright (C) 2026 RailOS Chinese Community Edition contributors

      This program is free software: you can redistribute it and/or modify
      it under the terms of the GNU General Public License as published by
      the Free Software Foundation, either version 3 of the License, or
      (at your option) any later version.
 */

#ifndef VoiceServiceH
#define VoiceServiceH

#include "VoiceEvent.h"
#include <windows.h>
#include <vector>

struct TVoiceDescriptor
{
    UnicodeString Id;
    UnicodeString Name;
    UnicodeString Language;
};

struct TVoiceEventSettings
{
    bool Enabled;
    int Volume;
    unsigned int CooldownMilliseconds;

    TVoiceEventSettings();
};

struct TVoiceServiceConfig
{
    bool Enabled;
    int MasterVolume;
    int SpeechRate;
    UnicodeString VoiceTokenId;
    UnicodeString AudioPackDirectory;
    unsigned int QueueCapacity;
    unsigned int ShutdownWaitMilliseconds;
    TVoiceEventSettings Events[veEventTypeCount];

    TVoiceServiceConfig();
};

struct TVoiceServiceStatistics
{
    unsigned __int64 Accepted;
    unsigned __int64 Spoken;
    unsigned __int64 Throttled;
    unsigned __int64 Dropped;
    unsigned __int64 Evicted;
    unsigned __int64 OutputFailures;

    TVoiceServiceStatistics();
};

/** Audio output boundary.  WAV and optional plug-in implementations can be
 * added later without coupling them to simulation code or the queue. */
class IVoiceOutput
{
public:
    virtual ~IVoiceOutput() {}

    /** Return false only when the adapter cannot be used.  A successful
     * fallback (for example, to the default non-Chinese SAPI voice) returns
     * true and describes the fallback in warning. */
    virtual bool Initialize(UnicodeString &warning) = 0;

    /** Applied on the worker thread after COM initialization. The default
     * implementation keeps existing test and third-party adapters source
     * compatible. */
    virtual void Configure(const UnicodeString &voiceTokenId, int speechRate)
    {
    }
    virtual void ConfigureAudioPack(const UnicodeString &audioPackDirectory)
    {
    }

    /** Perform one utterance on the voice worker. Implementations must watch
     * stopEvent and interruptEvent and cancel promptly when either is set. */
    virtual bool Speak(const UnicodeString &text, int volume, HANDLE stopEvent,
        HANDLE interruptEvent) = 0;
    virtual void Shutdown() = 0;
};

typedef IVoiceOutput *(*TVoiceOutputFactory)();

/** Creates the built-in offline Windows SAPI output. Ownership is transferred
 * to the caller. No network service or packaged WAV resource is used. */
IVoiceOutput *CreateWindowsSapiVoiceOutput();

/** Enumerates installed desktop SAPI voices. This never accesses the
 * network. The returned token IDs are suitable for VoiceTokenId. */
bool EnumerateWindowsSapiVoices(std::vector<TVoiceDescriptor> &voices,
    UnicodeString &warning);

class TVoiceService
{
private:
    struct TSharedState;
    TSharedState *State;
    HANDLE WorkerHandle;

    static DWORD WINAPI WorkerEntry(void *context);
    static void AddReference(TSharedState *state);
    static void ReleaseReference(TSharedState *state);

    TVoiceService(const TVoiceService &);
    TVoiceService &operator=(const TVoiceService &);

public:
    explicit TVoiceService(const TVoiceServiceConfig &config = TVoiceServiceConfig(),
        TVoiceOutputFactory outputFactory = CreateWindowsSapiVoiceOutput);
    ~TVoiceService();

    /** Non-blocking producer call. Returns false if disabled, throttled,
     * stopping or rejected by the bounded queue. */
    bool Enqueue(const TVoiceEvent &event);

    /** Queues a user-requested audition even when announcements are disabled.
     * It still uses the bounded worker queue and never runs SAPI on the UI
     * thread. */
    bool Preview(const UnicodeString &text);

    void SetEnabled(bool enabled);
    bool IsEnabled() const;
    void SetMasterVolume(int volume);
    void SetEventEnabled(TVoiceEventType type, bool enabled);
    void SetEventVolume(TVoiceEventType type, int volume);

    /** Requests cancellation and waits no longer than the configured bound.
     * The worker owns a reference-counted state, so a rare timed-out SAPI/COM
     * call cannot access a destroyed TVoiceService. */
    bool Stop();

    TVoiceServiceStatistics Statistics() const;
    UnicodeString LastStatus() const;
};

#endif
