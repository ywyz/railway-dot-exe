// Build as a small console test together with ../VoiceEvent.cpp.  It has no
// VCL, SAPI, audio-device or network dependency when compiled by a non-Borland
// Windows C++ compiler.

#include "../VoiceEvent.h"
#include <cassert>

static bool Contains(const UnicodeString &text, const wchar_t *value)
{
#if defined(__BORLANDC__) && !defined(RAILOS_VOICE_PORTABLE_TEST)
    return text.Pos(UnicodeString(value)) > 0;
#else
    return text.find(value) != UnicodeString::npos;
#endif
}

int main()
{
    TVoiceEvent entering(veTrainEnteredArea);
    entering.TrainId = UnicodeString(L"G1001");
    entering.Location = UnicodeString(L"南京南");
    UnicodeString enteringText = FormatChineseVoiceMessage(entering);
    assert(Contains(enteringText, L"G1001"));
    assert(Contains(enteringText, L"南京南"));
    assert(Contains(enteringText, L"已进入调度辖区"));

    TVoiceEvent spad(veSignalPassedAtDanger);
    spad.TrainId = UnicodeString(L"D2286");
    spad.Location = UnicodeString(L"南通站");
    assert(spad.Priority == vpCritical);
    UnicodeString spadText = FormatChineseVoiceMessage(spad);
    assert(Contains(spadText, L"信号冒进"));

    TVoiceEvent late(veTrainLate);
    late.TrainId = UnicodeString(L"K95");
    late.DelayMinutes = 12;
    assert(Contains(FormatChineseVoiceMessage(late), L"12"));

    TVoiceEvent sameTrainDifferentEvent(veEmergencyBrake);
    sameTrainDifferentEvent.TrainId = entering.TrainId;
    sameTrainDifferentEvent.Location = entering.Location;
    assert(sameTrainDifferentEvent.DeduplicationKey() != entering.DeduplicationKey());

    TVoiceEvent reminderOne(veSafetyReminder);
    reminderOne.Location = UnicodeString(L"南通站");
    reminderOne.Detail = UnicodeString(L"确认上行进路");
    TVoiceEvent reminderTwo(reminderOne);
    reminderTwo.Detail = UnicodeString(L"确认下行进路");
    assert(reminderOne.DeduplicationKey() != reminderTwo.DeduplicationKey());

    TVoiceEvent stopped(veTrainStoppedAtStation);
    stopped.TrainId = UnicodeString(L"G7007");
    stopped.Destination = UnicodeString(L"上海");
    stopped.Location = UnicodeString(L"南京南");
    stopped.Platform = 5;
    stopped.StopMinutes = 2;
    stopped.HasDelay = true;
    assert(Contains(FormatChineseVoiceMessage(stopped), L"5 道"));
    assert(Contains(FormatChineseVoiceMessage(stopped), L"停车 2 分钟"));
    return 0;
}
