#include <vcl.h>
#pragma hdrstop

#include "Localization.h"

#include <System.IOUtils.hpp>
#include <System.JSON.hpp>
#include <System.StrUtils.hpp>
#include <System.SysUtils.hpp>

#include <algorithm>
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

bool IsSafeLocaleName(const System::UnicodeString &Value)
{
    if (Value.IsEmpty() || Value.Length() > 32)
        return false;
    for (int Index = 1; Index <= Value.Length(); ++Index)
    {
        const wchar_t Character = Value[Index];
        if (!((Character >= L'a' && Character <= L'z') ||
              (Character >= L'A' && Character <= L'Z') ||
              (Character >= L'0' && Character <= L'9') || Character == L'-' ||
              Character == L'_'))
            return false;
    }
    return true;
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
            Failure = L"placeholder must use {name:type}";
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
    FEnglish[L"meta.locale"] = L"en-GB";
    FEnglish[L"meta.name"] = L"English (United Kingdom)";
    FEnglish[L"menu.file"] = L"File";
    FEnglish[L"menu.mode"] = L"Mode";
    FEnglish[L"menu.language"] = L"Language";
    FEnglish[L"menu.help"] = L"Help";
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
        const System::UnicodeString JsonText = System::Ioutils::TFile::ReadAllText(
            FileName, System::Sysutils::TEncoding::UTF8);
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
                AppendFailure(Failure, L"non-string entry ignored");
                continue;
            }
            const System::UnicodeString Key = Pair->JsonString->Value().Trim();
            if (Key.IsEmpty() || Destination.find(Key) != Destination.end())
            {
                AppendFailure(Failure, L"empty or duplicate key ignored");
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

void TLocalization::DiscoverLocales()
{
    FAvailableLocales.clear();
    try
    {
        const System::TStringDynArray Files =
            System::Ioutils::TDirectory::GetFiles(FDirectory, L"*.json");
        for (int Index = 0; Index < Files.Length; ++Index)
        {
            const System::UnicodeString LocaleName =
                System::Ioutils::TPath::GetFileNameWithoutExtension(Files[Index]);
            if (!IsSafeLocaleName(LocaleName))
                continue;
            TStringMap Candidate;
            System::UnicodeString Failure;
            if (!LoadLocaleFile(Files[Index], Candidate, Failure))
                continue;
            TStringMap::const_iterator Metadata = Candidate.find(L"meta.locale");
            if (Metadata == Candidate.end() || Metadata->second != LocaleName)
                continue;
            Metadata = Candidate.find(L"meta.name");
            if (Metadata == Candidate.end() || Metadata->second.IsEmpty())
                continue;
            TLocaleDescriptor Descriptor;
            Descriptor.LocaleName = LocaleName;
            Descriptor.DisplayName = Metadata->second;
            FAvailableLocales.push_back(Descriptor);
        }
    }
    catch (...)
    {
        AddDiagnostic(L"locale discovery failed");
    }
    std::sort(FAvailableLocales.begin(), FAvailableLocales.end(),
              [](const TLocaleDescriptor &Left, const TLocaleDescriptor &Right) {
                  return System::Sysutils::CompareText(Left.DisplayName,
                                                        Right.DisplayName) < 0;
              });
}

bool TLocalization::IsKnownLocale(const System::UnicodeString &LocaleName) const
{
    for (std::vector<TLocaleDescriptor>::const_iterator It =
             FAvailableLocales.begin();
         It != FAvailableLocales.end(); ++It)
    {
        if (It->LocaleName == LocaleName)
            return true;
    }
    return false;
}

bool TLocalization::IsTranslationCompatible(
    const System::UnicodeString &EnglishText,
    const System::UnicodeString &TranslatedText,
    System::UnicodeString &Failure) const
{
    TPlaceholderSet EnglishPlaceholders;
    TPlaceholderSet TranslatedPlaceholders;
    return ParsePlaceholders(EnglishText, EnglishPlaceholders, Failure) &&
           ParsePlaceholders(TranslatedText, TranslatedPlaceholders, Failure) &&
           EnglishPlaceholders == TranslatedPlaceholders;
}

bool TLocalization::LoadFromDirectory(
    const System::UnicodeString &Directory,
    const System::UnicodeString &RequestedLocale)
{
    FDiagnostics.clear();
    FDirectory = Directory;
    InstallEmergencyEnglish();

    TStringMap LoadedEnglish;
    System::UnicodeString Failure;
    if (LoadLocaleFile(LocaleFileName(Directory, L"en-GB"), LoadedEnglish,
                       Failure))
    {
        for (TStringMap::const_iterator It = LoadedEnglish.begin();
             It != LoadedEnglish.end(); ++It)
            FEnglish[It->first] = It->second;
    }
    else
        AddDiagnostic(L"en-GB load failed; emergency English installed");

    DiscoverLocales();
    FActive = FEnglish;
    return SetLocale(RequestedLocale);
}

bool TLocalization::SetLocale(const System::UnicodeString &LocaleName)
{
    FActive = FEnglish;
    FCurrentLocale = L"en-GB";
    if (LocaleName == L"en-GB")
        return true;
    if (!IsSafeLocaleName(LocaleName) || !IsKnownLocale(LocaleName))
    {
        AddDiagnostic(L"unknown locale; en-GB selected");
        return false;
    }

    TStringMap Candidate;
    System::UnicodeString Failure;
    if (!LoadLocaleFile(LocaleFileName(FDirectory, LocaleName), Candidate,
                        Failure))
        return false;
    for (TStringMap::const_iterator It = Candidate.begin();
         It != Candidate.end(); ++It)
    {
        const TStringMap::const_iterator English = FEnglish.find(It->first);
        if (English == FEnglish.end())
            continue;
        Failure = L"";
        if (IsTranslationCompatible(English->second, It->second, Failure))
            FActive[It->first] = It->second;
        else
            AddDiagnostic(L"incompatible translation ignored: " + It->first);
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
    return It != FEnglish.end() ? It->second : L"[" + Key + L"]";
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
            const int Close =
                System::Strutils::PosEx(L"}", Result, Open + Prefix.Length());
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

const std::vector<TLocaleDescriptor> &TLocalization::AvailableLocales() const
{
    return FAvailableLocales;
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
