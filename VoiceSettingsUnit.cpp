#include <vcl.h>
#pragma hdrstop

#include "VoiceSettingsUnit.h"

#include "CommunityVoice.h"

#include <System.SysUtils.hpp>
#include <Vcl.Clipbrd.hpp>

#pragma package(smart_init)

namespace
{
int Clamp(int Value, int Minimum, int Maximum)
{
    if(Value < Minimum)
        return Minimum;
    if(Value > Maximum)
        return Maximum;
    return Value;
}

TLabel *CreateLabel(TComponent *Owner, TWinControl *Parent, int Left, int Top,
                    int Width)
{
    TLabel *Label = new TLabel(Owner);
    Label->Parent = Parent;
    Label->Left = Left;
    Label->Top = Top;
    Label->Width = Width;
    Label->AutoSize = false;
    return Label;
}
}

TVoiceSettingsModel::TVoiceSettingsModel()
    : Enabled(false), OperationalEventsEnabled(true),
      SafetyEventsEnabled(true), MasterVolume(100), SpeechRate(4)
{
}

__fastcall TVoiceSettingsForm::TVoiceSettingsForm(
    TComponent *Owner,
    RailOSLocalization::TLocalization *Localization,
    const TVoiceSettingsModel &Settings,
    const std::vector<TVoiceDescriptor> &Voices)
    : TForm(Owner), FLocalization(Localization), FOriginal(Settings),
      FVoices(Voices)
{
    BorderStyle = bsDialog;
    Position = poOwnerFormCenter;
    ClientWidth = 520;
    ClientHeight = 390;
    Caption = Text(L"voice.settings.title");
    Font->Name = L"Segoe UI";
    Font->Size = 9;

    EnabledCheckBox = new TCheckBox(this);
    EnabledCheckBox->Parent = this;
    EnabledCheckBox->SetBounds(24, 20, 465, 24);
    EnabledCheckBox->Caption = Text(L"voice.settings.enabled");
    EnabledCheckBox->Checked = Settings.Enabled;
    EnabledCheckBox->OnClick = SettingsChanged;

    OperationalCheckBox = new TCheckBox(this);
    OperationalCheckBox->Parent = this;
    OperationalCheckBox->SetBounds(42, 54, 445, 24);
    OperationalCheckBox->Caption = Text(L"voice.settings.operational_events");
    OperationalCheckBox->Checked = Settings.OperationalEventsEnabled;
    OperationalCheckBox->OnClick = SettingsChanged;

    SafetyCheckBox = new TCheckBox(this);
    SafetyCheckBox->Parent = this;
    SafetyCheckBox->SetBounds(42, 84, 445, 24);
    SafetyCheckBox->Caption = Text(L"voice.settings.safety_events");
    SafetyCheckBox->Checked = Settings.SafetyEventsEnabled;
    SafetyCheckBox->OnClick = SettingsChanged;

    VoiceLabel = CreateLabel(this, this, 24, 125, 125);
    VoiceLabel->Caption = Text(L"voice.settings.voice");
    VoiceComboBox = new TComboBox(this);
    VoiceComboBox->Parent = this;
    VoiceComboBox->Style = csDropDownList;
    VoiceComboBox->SetBounds(155, 120, 335, 27);
    VoiceComboBox->Items->Add(Text(L"voice.settings.automatic"));
    VoiceComboBox->ItemIndex = 0;
    for(unsigned int Index = 0; Index < FVoices.size(); ++Index)
    {
        VoiceComboBox->Items->Add(FVoices[Index].Name);
        if(Settings.VoiceTokenId == FVoices[Index].Id)
            VoiceComboBox->ItemIndex = static_cast<int>(Index) + 1;
    }
    VoiceComboBox->OnChange = SettingsChanged;

    RateLabel = CreateLabel(this, this, 24, 170, 125);
    RateLabel->Caption = Text(L"voice.settings.rate");
    RateTrackBar = new TTrackBar(this);
    RateTrackBar->Parent = this;
    RateTrackBar->SetBounds(150, 154, 290, 45);
    RateTrackBar->Min = 1;
    RateTrackBar->Max = 7;
    RateTrackBar->Frequency = 1;
    RateTrackBar->Position = Clamp(Settings.SpeechRate, 1, 7);
    RateTrackBar->OnChange = SettingsChanged;
    RateValueLabel = CreateLabel(this, this, 455, 170, 35);

    VolumeLabel = CreateLabel(this, this, 24, 217, 125);
    VolumeLabel->Caption = Text(L"voice.settings.volume");
    VolumeTrackBar = new TTrackBar(this);
    VolumeTrackBar->Parent = this;
    VolumeTrackBar->SetBounds(150, 201, 290, 45);
    VolumeTrackBar->Min = 0;
    VolumeTrackBar->Max = 100;
    VolumeTrackBar->Frequency = 10;
    VolumeTrackBar->Position = Clamp(Settings.MasterVolume, 0, 100);
    VolumeTrackBar->OnChange = SettingsChanged;
    VolumeValueLabel = CreateLabel(this, this, 450, 217, 45);

    BackendTitleLabel = CreateLabel(this, this, 24, 260, 125);
    BackendTitleLabel->Caption = Text(L"voice.settings.backend");
    BackendStatusLabel = CreateLabel(this, this, 155, 260, 335);
    BackendStatusLabel->WordWrap = true;
    BackendStatusLabel->Height = 42;
    BackendStatusLabel->Caption = BackendStatusText();

    PreviewButton = new TButton(this);
    PreviewButton->Parent = this;
    PreviewButton->SetBounds(24, 310, 115, 30);
    PreviewButton->Caption = Text(L"voice.settings.preview");
    PreviewButton->OnClick = PreviewClick;

    CopyDiagnosticsButton = new TButton(this);
    CopyDiagnosticsButton->Parent = this;
    CopyDiagnosticsButton->SetBounds(148, 310, 160, 30);
    CopyDiagnosticsButton->Caption = Text(L"voice.settings.copy_diagnostics");
    CopyDiagnosticsButton->OnClick = CopyDiagnosticsClick;

    OkButton = new TButton(this);
    OkButton->Parent = this;
    OkButton->SetBounds(330, 340, 78, 30);
    OkButton->Caption = Text(L"action.ok");
    OkButton->Default = true;
    OkButton->ModalResult = mrOk;

    CancelButton = new TButton(this);
    CancelButton->Parent = this;
    CancelButton->SetBounds(416, 340, 78, 30);
    CancelButton->Caption = Text(L"action.cancel");
    CancelButton->Cancel = true;
    CancelButton->ModalResult = mrCancel;

    UpdateControlState();
}

UnicodeString TVoiceSettingsForm::Text(const UnicodeString &Key) const
{
    return FLocalization != NULL ? FLocalization->Text(Key) : L"[" + Key + L"]";
}

UnicodeString TVoiceSettingsForm::BackendStatusText() const
{
    const UnicodeString StatusKey = RailOSVoice::Status();
    if(StatusKey.IsEmpty())
        return Text(L"voice.status.starting");
    if(StatusKey.Pos(L"voice.status.") == 1)
        return Text(StatusKey);
    return Text(L"voice.status.unknown");
}

void TVoiceSettingsForm::UpdateControlState()
{
    const bool Enabled = EnabledCheckBox->Checked;
    OperationalCheckBox->Enabled = Enabled;
    SafetyCheckBox->Enabled = Enabled;
    VoiceComboBox->Enabled = Enabled;
    RateTrackBar->Enabled = Enabled;
    VolumeTrackBar->Enabled = Enabled;
    RateValueLabel->Caption = IntToStr(RateTrackBar->Position);
    VolumeValueLabel->Caption = IntToStr(VolumeTrackBar->Position) + L"%";
}

void __fastcall TVoiceSettingsForm::SettingsChanged(TObject *Sender)
{
    UpdateControlState();
}

void __fastcall TVoiceSettingsForm::PreviewClick(TObject *Sender)
{
    const int VoiceIndex = VoiceComboBox->ItemIndex - 1;
    RailOSVoice::SetVoice(VoiceIndex >= 0 &&
        VoiceIndex < static_cast<int>(FVoices.size())
            ? FVoices[VoiceIndex].Id : UnicodeString());
    RailOSVoice::SetSpeechRate(RateTrackBar->Position);
    RailOSVoice::SetMasterVolume(VolumeTrackBar->Position);
    if(!RailOSVoice::Preview(Text(L"voice.settings.preview_text")))
    {
        BackendStatusLabel->Caption = Text(L"voice.settings.preview_unavailable");
        return;
    }
    BackendStatusLabel->Caption = Text(L"voice.settings.preview_queued");
}

UnicodeString TVoiceSettingsForm::BuildDiagnostics() const
{
    // Deliberately excludes paths, user names, timetable/map names and event
    // content so the text is safe to paste into a public issue.
    TCustomForm *OwnerForm = dynamic_cast<TCustomForm *>(Owner);
    UnicodeString WindowState = Text(L"diagnostics.window.available");
    if(OwnerForm == NULL || !::IsWindowVisible(OwnerForm->Handle))
        WindowState = Text(L"diagnostics.window.not_visible");

    return Text(L"diagnostics.header") + L"\r\n" +
        Text(L"diagnostics.version") + L": " + FOriginal.ApplicationVersion + L"\r\n" +
        Text(L"diagnostics.language") + L": " + FOriginal.Language + L"\r\n" +
        Text(L"diagnostics.window_state") + L": " + WindowState + L"\r\n" +
        Text(L"diagnostics.voice_enabled") + L": " +
            (EnabledCheckBox->Checked ? Text(L"diagnostics.yes") : Text(L"diagnostics.no")) + L"\r\n" +
        Text(L"diagnostics.voice_backend") + L": " + BackendStatusText();
}

void __fastcall TVoiceSettingsForm::CopyDiagnosticsClick(TObject *Sender)
{
    Clipboard()->AsText = BuildDiagnostics();
    BackendStatusLabel->Caption = Text(L"voice.settings.diagnostics_copied");
}

TVoiceSettingsModel TVoiceSettingsForm::Settings() const
{
    TVoiceSettingsModel Result = FOriginal;
    Result.Enabled = EnabledCheckBox->Checked;
    Result.OperationalEventsEnabled = OperationalCheckBox->Checked;
    Result.SafetyEventsEnabled = SafetyCheckBox->Checked;
    Result.MasterVolume = VolumeTrackBar->Position;
    Result.SpeechRate = RateTrackBar->Position;
    const int VoiceIndex = VoiceComboBox->ItemIndex - 1;
    Result.VoiceTokenId = VoiceIndex >= 0 &&
        VoiceIndex < static_cast<int>(FVoices.size())
            ? FVoices[VoiceIndex].Id : UnicodeString();
    return Result;
}

bool EditVoiceSettings(
    TComponent *Owner,
    RailOSLocalization::TLocalization *Localization,
    TVoiceSettingsModel &Settings,
    const std::vector<TVoiceDescriptor> &Voices)
{
    TVoiceSettingsForm *Form = new TVoiceSettingsForm(
        Owner, Localization, Settings, Voices);
    try
    {
        if(Form->ShowModal() != mrOk)
            return false;
        Settings = Form->Settings();
        return true;
    }
    __finally
    {
        delete Form;
    }
}
