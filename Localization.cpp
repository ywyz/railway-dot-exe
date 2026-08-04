#include <vcl.h>
#pragma hdrstop

#include "Localization.h"

#include <System.IOUtils.hpp>
#include <System.JSON.hpp>
#include <System.StrUtils.hpp>
#include <System.SysUtils.hpp>

#include <memory>
#include <set>

#pragma package(smart_init)

namespace RailOSLocalization
{

namespace
{
typedef std::multiset<System::UnicodeString, TUnicodeStringLess> TPlaceholderSet;

bool IsPlaceholderType(const System::UnicodeString &Value)
{
    return Value == L"text" || Value == L"int" || Value == L"number" ||
           Value == L"time" || Value == L"location";
}

bool ParsePlaceholders(const System::UnicodeString &Text,
                       TPlaceholderSet &Placeholders,
                       System::UnicodeString &Failure)
{
    int Position = 1;
    while (Position <= Text.Length())
    {
        const int Open = System::Strutils::PosEx(L"{", Text, Position);
        if (Open == 0)
            break;

        if (Open < Text.Length() && Text[Open + 1] == L'{')
        {
            Position = Open + 2;
            continue;
        }

        const int Close = System::Strutils::PosEx(L"}", Text, Open + 1);
        if (Close == 0)
        {
            Failure = L"unclosed placeholder";
            return false;
        }

        const System::UnicodeString Token =
            Text.SubString(Open + 1, Close - Open - 1);
        const int Colon = Token.Pos(L":");
        if (Colon <= 1 || Colon == Token.Length())
        {
            Failure = L"placeholder must use {name:type}: " + Token;
            return false;
        }

        const System::UnicodeString Name = Token.SubString(1, Colon - 1);
        const System::UnicodeString Type =
            Token.SubString(Colon + 1, Token.Length() - Colon);
        if (!IsPlaceholderType(Type))
        {
            Failure = L"unsupported placeholder type: " + Type;
            return false;
        }
        Placeholders.insert(Name + L":" + Type);
        Position = Close + 1;
    }
    return true;
}

System::UnicodeString LocaleFileName(const System::UnicodeString &Directory,
                                     const System::UnicodeString &LocaleName)
{
    return System::Ioutils::TPath::Combine(Directory, LocaleName + L".json");
}

void AppendFailure(System::UnicodeString &Failure,
                   const System::UnicodeString &Message)
{
    if (!Failure.IsEmpty())
        Failure += L"; ";
    Failure += Message;
}
} // namespace

bool TUnicodeStringLess::operator()(const System::UnicodeString &Left,
                                    const System::UnicodeString &Right) const
{
    return System::Sysutils::CompareStr(Left, Right) < 0;
}

TLocalization::TLocalization()
    : FCurrentLocale(L"en-GB")
{
    InstallEmergencyEnglish();
    FActive = FEnglish;
}

void TLocalization::InstallEmergencyEnglish()
{
    FEnglish.clear();
    FEnglish[L"app.title"] = L"Railway Operation Simulator";
    FEnglish[L"error.locale.load_failed"] =
        L"The selected language could not be loaded. English will be used.";
    FEnglish[L"error.locale.invalid_entry"] =
        L"A damaged translation was ignored.";
}

bool TLocalization::LoadLocaleFile(const System::UnicodeString &FileName,
                                   TStringMap &Destination,
                                   System::UnicodeString &Failure) const
{
    Destination.clear();
    try
    {
        if (!System::Sysutils::FileExists(FileName))
        {
            Failure = L"file not found: " + FileName;
            return false;
        }

        const System::UnicodeString JsonText =
            System::Ioutils::TFile::ReadAllText(FileName,
                                                System::Sysutils::TEncoding::UTF8);
        std::unique_ptr<System::Json::TJSONValue> Root(
            System::Json::TJSONObject::ParseJSONValue(JsonText));
        System::Json::TJSONObject *Object =
            dynamic_cast<System::Json::TJSONObject *>(Root.get());
        if (Object == NULL)
        {
            Failure = L"root value must be a JSON object";
            return false;
        }

        for (int Index = 0; Index < Object->Count; ++Index)
        {
            System::Json::TJSONPair *Pair = Object->Pairs[Index];
            System::Json::TJSONString *StringValue =
                dynamic_cast<System::Json::TJSONString *>(Pair->JsonValue);
            if (StringValue == NULL)
            {
                AppendFailure(Failure, L"entry is not a string: " +
                                           Pair->JsonString->Value());
                continue;
            }

            const System::UnicodeString Key = Pair->JsonString->Value().Trim();
            if (Key.IsEmpty())
            {
                AppendFailure(Failure, L"empty translation key ignored");
                continue;
            }
            if (Destination.find(Key) != Destination.end())
            {
                AppendFailure(Failure, L"duplicate translation key ignored: " +
                                           Key);
                continue;
            }
            Destination[Key] = StringValue->Value();
        }
        return true;
    }
    catch (const System::Sysutils::Exception &Error)
    {
        Failure = Error.Message;
        Destination.clear();
        return false;
    }
    catch (...)
    {
        Failure = L"unexpected error while reading locale file";
        Destination.clear();
        return false;
    }
}

bool TLocalization::IsTranslationCompatible(
    const System::UnicodeString &EnglishText,
    const System::UnicodeString &TranslatedText,
    System::UnicodeString &Failure) const
{
    TPlaceholderSet EnglishPlaceholders;
    TPlaceholderSet TranslatedPlaceholders;
    if (!ParsePlaceholders(EnglishText, EnglishPlaceholders, Failure))
        return false;
    if (!ParsePlaceholders(TranslatedText, TranslatedPlaceholders, Failure))
        return false;
    if (EnglishPlaceholders != TranslatedPlaceholders)
    {
        Failure = L"placeholder names or types differ from en-GB";
        return false;
    }
    return true;
}

bool TLocalization::LoadFromDirectory(
    const System::UnicodeString &Directory,
    const System::UnicodeString &RequestedLocale)
{
    FDiagnostics.clear();
    FDirectory = Directory;

    TStringMap LoadedEnglish;
    System::UnicodeString Failure;
    InstallEmergencyEnglish();
    if (LoadLocaleFile(LocaleFileName(Directory, L"en-GB"), LoadedEnglish,
                       Failure))
    {
        for (TStringMap::const_iterator It = LoadedEnglish.begin();
             It != LoadedEnglish.end(); ++It)
            FEnglish[It->first] = It->second;
        if (!Failure.IsEmpty())
            AddDiagnostic(L"en-GB ignored damaged entries: " + Failure);
    }
    else
    {
        AddDiagnostic(L"en-GB load failed; emergency English installed: " +
                      Failure);
    }

    return SetLocale(RequestedLocale);
}

bool TLocalization::SetLocale(const System::UnicodeString &LocaleName)
{
    FActive = FEnglish;
    FCurrentLocale = L"en-GB";

    if (LocaleName.IsEmpty() || LocaleName == L"en-GB")
        return true;

    TStringMap Candidate;
    System::UnicodeString Failure;
    if (!LoadLocaleFile(LocaleFileName(FDirectory, LocaleName), Candidate,
                        Failure))
    {
        AddDiagnostic(LocaleName + L" load failed; en-GB selected: " + Failure);
        return false;
    }
    if (!Failure.IsEmpty())
        AddDiagnostic(LocaleName + L" ignored damaged entries: " + Failure);

    for (TStringMap::const_iterator It = Candidate.begin();
         It != Candidate.end(); ++It)
    {
        const TStringMap::const_iterator English = FEnglish.find(It->first);
        if (English == FEnglish.end())
        {
            AddDiagnostic(LocaleName + L" contains unknown key: " + It->first);
            continue;
        }
        if (!IsTranslationCompatible(English->second, It->second, Failure))
        {
            AddDiagnostic(LocaleName + L" ignored damaged entry " + It->first +
                          L": " + Failure);
            continue;
        }
        FActive[It->first] = It->second;
    }

    for (TStringMap::const_iterator It = FEnglish.begin(); It != FEnglish.end();
         ++It)
    {
        if (Candidate.find(It->first) == Candidate.end())
            AddDiagnostic(LocaleName + L" missing key; en-GB used: " + It->first);
    }

    FCurrentLocale = LocaleName;
    return true;
}

System::UnicodeString TLocalization::Resolve(
    const System::UnicodeString &Key) const
{
    TStringMap::const_iterator It = FActive.find(Key);
    if (It != FActive.end())
        return It->second;

    It = FEnglish.find(Key);
    if (It != FEnglish.end())
        return It->second;

    return L"[" + Key + L"]";
}

System::UnicodeString TLocalization::Text(
    const System::UnicodeString &Key) const
{
    return Resolve(Key);
}

System::UnicodeString TLocalization::Format(
    const System::UnicodeString &Key,
    const std::vector<TFormatArgument> &Arguments) const
{
    System::UnicodeString Result = Resolve(Key);
    for (std::vector<TFormatArgument>::const_iterator It = Arguments.begin();
         It != Arguments.end(); ++It)
    {
        const System::UnicodeString Prefix = L"{" + It->Name + L":";
        int Open = Result.Pos(Prefix);
        while (Open != 0)
        {
            const int Close = System::Strutils::PosEx(L"}", Result,
                                                       Open + Prefix.Length());
            if (Close == 0)
                break;
            Result = Result.Delete(Open, Close - Open + 1).Insert(It->Value, Open);
            Open = Result.Pos(Prefix);
        }
    }
    return Result;
}

System::UnicodeString TLocalization::CurrentLocale() const
{
    return FCurrentLocale;
}

const std::vector<System::UnicodeString> &TLocalization::Diagnostics() const
{
    return FDiagnostics;
}

void TLocalization::AddDiagnostic(const System::UnicodeString &Message)
{
    FDiagnostics.push_back(Message);
}

} // namespace RailOSLocalization
