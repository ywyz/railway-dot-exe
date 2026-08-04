// VoiceEvent.h
/*
      Railway Operation Simulator voice event model.
      Copyright (C) 2026 RailOS Chinese Community Edition contributors

      This program is free software: you can redistribute it and/or modify
      it under the terms of the GNU General Public License as published by
      the Free Software Foundation, either version 3 of the License, or
      (at your option) any later version.
 */

#ifndef VoiceEventH
#define VoiceEventH

#if defined(__BORLANDC__) && !defined(RAILOS_VOICE_PORTABLE_TEST)
#include <System.hpp>
#else
#include <string>
typedef std::wstring UnicodeString;
#endif

/** Events are data only.  Simulation code supplies fields and never builds a
 * translated sentence itself. */
enum TVoiceEventType
{
    veTrainApproachingArea = 0,
    veTrainEnteredArea,
    veTrainReadyToDepart,
    veTrainLate,
    veTrainApproachingPass,
    veTrainStoppedAtStation,
    veTrainDeparted,
    veTrainPassing,
    veTrainDirectionChange,
    veSignalPassedAtDanger,
    veEmergencyBrake,
    veDerailment,
    veCollision,
    veSafetyReminder,
    veEventTypeCount
};

enum TVoicePriority
{
    vpLow = 0,
    vpNormal = 1,
    vpHigh = 2,
    vpCritical = 3
};

/** Structured values associated with one operational event.
 *
 * PlannedTime is deliberately a display-neutral value supplied by the
 * timetable boundary (for example "08:31").  A future localisation pass may
 * replace it with a richer time value without changing train logic call sites.
 */
struct TVoiceEvent
{
    TVoiceEventType Type;
    TVoicePriority Priority;
    UnicodeString TrainId;
    UnicodeString Location;
    UnicodeString PlannedTime;
    UnicodeString Destination;
    UnicodeString NextLocation;
    int DelayMinutes;
    int Platform;
    int NextPlatform;
    int StopMinutes;
    bool HasDelay;
    bool NextLocationNonStop;
    bool RequiresDirectionChange;
    UnicodeString Detail;

    TVoiceEvent();
    explicit TVoiceEvent(TVoiceEventType type);

    /** Key used for queue coalescing and cooldown checks. */
    UnicodeString DeduplicationKey() const;

    static TVoicePriority DefaultPriority(TVoiceEventType type);
};

/** Chinese presentation belongs at the output boundary, not in simulation
 * event producers.  This function is deterministic and has no audio side
 * effects, so it can be tested separately from SAPI. */
UnicodeString FormatChineseVoiceMessage(const TVoiceEvent &event);

#endif
