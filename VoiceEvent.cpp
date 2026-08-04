// VoiceEvent.cpp

#include "VoiceEvent.h"

#if defined(__BORLANDC__) && !defined(RAILOS_VOICE_PORTABLE_TEST)
#include <System.SysUtils.hpp>
#endif

namespace
{
UnicodeString NumberText(int value)
{
#if defined(__BORLANDC__) && !defined(RAILOS_VOICE_PORTABLE_TEST)
    return IntToStr(value);
#else
    return std::to_wstring(value);
#endif
}

bool IsEmpty(const UnicodeString &value)
{
#if defined(__BORLANDC__) && !defined(RAILOS_VOICE_PORTABLE_TEST)
    return value.IsEmpty();
#else
    return value.empty();
#endif
}

UnicodeString WithTrain(const TVoiceEvent &event)
{
    if(IsEmpty(event.TrainId))
    {
        return UnicodeString(L"列车");
    }
    return UnicodeString(L"列车 ") + event.TrainId;
}

UnicodeString AtLocation(const TVoiceEvent &event)
{
    if(IsEmpty(event.Location))
    {
        return UnicodeString();
    }
    return UnicodeString(L"，位置 ") + event.Location;
}

UnicodeString AtPlannedTime(const TVoiceEvent &event)
{
    if(IsEmpty(event.PlannedTime))
    {
        return UnicodeString();
    }
    return UnicodeString(L"，计划时间 ") + event.PlannedTime;
}
}

TVoiceEvent::TVoiceEvent() :
    Type(veSafetyReminder),
    Priority(DefaultPriority(veSafetyReminder)),
    DelayMinutes(0), Platform(0), NextPlatform(0), StopMinutes(0),
    HasDelay(false), NextLocationNonStop(false), RequiresDirectionChange(false)
{
}

TVoiceEvent::TVoiceEvent(TVoiceEventType type) :
    Type(type),
    Priority(DefaultPriority(type)),
    DelayMinutes(0), Platform(0), NextPlatform(0), StopMinutes(0),
    HasDelay(false), NextLocationNonStop(false), RequiresDirectionChange(false)
{
}

TVoicePriority TVoiceEvent::DefaultPriority(TVoiceEventType type)
{
    switch(type)
    {
    case veSignalPassedAtDanger:
    case veDerailment:
    case veCollision:
        return vpCritical;
    case veEmergencyBrake:
    case veSafetyReminder:
        return vpHigh;
    case veTrainApproachingArea:
    case veTrainEnteredArea:
    case veTrainReadyToDepart:
    case veTrainApproachingPass:
    case veTrainStoppedAtStation:
    case veTrainDeparted:
    case veTrainPassing:
    case veTrainDirectionChange:
        return vpNormal;
    case veTrainLate:
    default:
        return vpLow;
    }
}

UnicodeString TVoiceEvent::DeduplicationKey() const
{
    UnicodeString key = NumberText(static_cast<int>(Type)) + UnicodeString(L"|") + TrainId +
        UnicodeString(L"|") + Location;
    // Distinct operator-authored reminders at the same location must not
    // suppress one another merely because they share an event category.
    if(Type == veSafetyReminder)
    {
        key = key + UnicodeString(L"|") + Detail;
    }
    return key;
}

UnicodeString FormatChineseVoiceMessage(const TVoiceEvent &event)
{
    UnicodeString train = WithTrain(event);
    const UnicodeString platform = event.Platform > 0
        ? UnicodeString(L"，") + NumberText(event.Platform) + UnicodeString(L" 道")
        : UnicodeString();
    const UnicodeString nextPlatform = event.NextPlatform > 0
        ? UnicodeString(L" ") + NumberText(event.NextPlatform) + UnicodeString(L" 道")
        : UnicodeString();
    const UnicodeString destination = IsEmpty(event.Destination)
        ? UnicodeString() : UnicodeString(L"开往 ") + event.Destination + UnicodeString(L" 方向的");
    UnicodeString scheduleStatus;
    if(event.HasDelay)
    {
        if(event.DelayMinutes > 0)
            scheduleStatus = UnicodeString(L"晚点 ") + NumberText(event.DelayMinutes) + UnicodeString(L" 分钟");
        else if(event.DelayMinutes < 0)
            scheduleStatus = UnicodeString(L"早点 ") + NumberText(-event.DelayMinutes) + UnicodeString(L" 分钟");
        else
            scheduleStatus = UnicodeString(L"正点");
    }
    switch(event.Type)
    {
    case veTrainApproachingArea:
        return train + UnicodeString(L" 即将进入调度辖区") + AtLocation(event) +
            AtPlannedTime(event);
    case veTrainEnteredArea:
        return train + UnicodeString(L" 已进入调度辖区") + AtLocation(event);
    case veTrainReadyToDepart:
        return event.Location + platform + UnicodeString(L"，") + train +
            UnicodeString(L" 即将发车，请做好准备") +
            AtPlannedTime(event);
    case veTrainLate:
        return train + UnicodeString(L" 晚点 ") + NumberText(event.DelayMinutes < 0 ? 0 : event.DelayMinutes) +
            UnicodeString(L" 分钟") + AtLocation(event);
    case veTrainApproachingPass:
        return train + UnicodeString(L" 即将通过 ") + event.Location + platform +
            UnicodeString(L"，请做好接车准备");
    case veTrainStoppedAtStation:
        return destination + train + UnicodeString(L" ") + scheduleStatus +
            UnicodeString(L"到达 ") + event.Location + platform +
            (event.StopMinutes > 0
                ? UnicodeString(L"，本次停车 ") + NumberText(event.StopMinutes) + UnicodeString(L" 分钟")
                : UnicodeString(L"，本次停车时间待定")) +
            (event.RequiresDirectionChange ? UnicodeString(L"，本次列车需要调向") : UnicodeString());
    case veTrainDeparted:
        return destination + train + UnicodeString(L" ") + scheduleStatus + UnicodeString(L"发车") +
            (IsEmpty(event.NextLocation) ? UnicodeString() : UnicodeString(L"，下一站 ") +
                (event.NextLocationNonStop ? UnicodeString(L"通过 ") : UnicodeString()) +
                event.NextLocation + nextPlatform);
    case veTrainPassing:
        return train + UnicodeString(L" ") + scheduleStatus + UnicodeString(L"通过 ") +
            event.Location + platform +
            (IsEmpty(event.NextLocation) ? UnicodeString() : UnicodeString(L"，下一站 ") +
                (event.NextLocationNonStop ? UnicodeString(L"通过 ") : UnicodeString()) +
                event.NextLocation + nextPlatform);
    case veTrainDirectionChange:
        return train + UnicodeString(L" 在 ") + event.Location + UnicodeString(L" 需要调向");
    case veSignalPassedAtDanger:
        return UnicodeString(L"紧急安全告警：") + train + UnicodeString(L" 信号冒进") +
            AtLocation(event);
    case veEmergencyBrake:
        return UnicodeString(L"安全告警：") + train + UnicodeString(L" 紧急制动") + AtLocation(event);
    case veDerailment:
        return UnicodeString(L"紧急安全告警：") + train + UnicodeString(L" 发生脱轨事故") +
            AtLocation(event);
    case veCollision:
        return UnicodeString(L"紧急安全告警：") + train + UnicodeString(L" 发生碰撞事故") +
            AtLocation(event);
    case veSafetyReminder:
        if(!IsEmpty(event.Detail))
        {
            return UnicodeString(L"安全提醒：") + event.Detail;
        }
        return UnicodeString(L"安全提醒：请确认进路、道岔和信号状态");
    default:
        return UnicodeString(L"调度事件");
    }
}
