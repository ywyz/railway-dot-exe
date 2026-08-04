#ifndef VoiceSettingsUnitH
#define VoiceSettingsUnitH

#include <System.Classes.hpp>
#include <System.hpp>
#include <Vcl.ComCtrls.hpp>
#include <Vcl.Controls.hpp>
#include <Vcl.ExtCtrls.hpp>
#include <Vcl.Forms.hpp>
#include <Vcl.StdCtrls.hpp>

#include <vector>

#include "Localization.h"
#include "VoiceService.h"

struct TVoiceSettingsModel
{
    bool Enabled;
    bool OperationalEventsEnabled;
    bool SafetyEventsEnabled;
    int MasterVolume;
    int SpeechRate;
    UnicodeString VoiceTokenId;
    UnicodeString ApplicationVersion;
    UnicodeString Language;

    TVoiceSettingsModel();
};

/**
 * Programmatically constructed modal form.  Keeping the form independent of a
 * DFM makes the community feature easy to review and avoids translated text in
 * designer resources.  Every user-visible string is supplied by TLocalization.
 */
class TVoiceSettingsForm : public TForm
{
private:
    RailOSLocalization::TLocalization *FLocalization;
    TVoiceSettingsModel FOriginal;
    std::vector<TVoiceDescriptor> FVoices;

    TCheckBox *EnabledCheckBox;
    TCheckBox *OperationalCheckBox;
    TCheckBox *SafetyCheckBox;
    TLabel *VoiceLabel;
    TComboBox *VoiceComboBox;
    TLabel *RateLabel;
    TTrackBar *RateTrackBar;
    TLabel *RateValueLabel;
    TLabel *VolumeLabel;
    TTrackBar *VolumeTrackBar;
    TLabel *VolumeValueLabel;
    TLabel *BackendTitleLabel;
    TLabel *BackendStatusLabel;
    TButton *PreviewButton;
    TButton *CopyDiagnosticsButton;
    TButton *OkButton;
    TButton *CancelButton;

    UnicodeString Text(const UnicodeString &Key) const;
    UnicodeString BackendStatusText() const;
    UnicodeString BuildDiagnostics() const;
    void UpdateControlState();
    void __fastcall SettingsChanged(TObject *Sender);
    void __fastcall PreviewClick(TObject *Sender);
    void __fastcall CopyDiagnosticsClick(TObject *Sender);

public:
    __fastcall TVoiceSettingsForm(
        TComponent *Owner,
        RailOSLocalization::TLocalization *Localization,
        const TVoiceSettingsModel &Settings,
        const std::vector<TVoiceDescriptor> &Voices);

    TVoiceSettingsModel Settings() const;
};

/** Returns true only when the user accepted the dialog. */
bool EditVoiceSettings(
    TComponent *Owner,
    RailOSLocalization::TLocalization *Localization,
    TVoiceSettingsModel &Settings,
    const std::vector<TVoiceDescriptor> &Voices);

#endif
