#ifndef LocalizationH
#define LocalizationH

#include <System.hpp>

#include <map>
#include <vector>

namespace RailOSLocalization
{

struct TUnicodeStringLess
{
    bool operator()(const System::UnicodeString &Left,
                    const System::UnicodeString &Right) const;
};

typedef std::map<System::UnicodeString, System::UnicodeString,
                 TUnicodeStringLess> TStringMap;

struct TFormatArgument
{
    System::UnicodeString Name;
    System::UnicodeString Value;

    TFormatArgument(const System::UnicodeString &AName,
                    const System::UnicodeString &AValue)
        : Name(AName), Value(AValue)
    {
    }
};

struct TLocaleDescriptor
{
    System::UnicodeString LocaleName;
    System::UnicodeString DisplayName;
};

/**
 * Language-neutral UTF-8 JSON localization service.
 *
 * Locale files are flat JSON objects.  The en-GB file is the complete source
 * of fallback strings.  Other locales may be partial and must preserve named
 * placeholders in the form {name:type}.
 */
class TLocalization
{
public:
    TLocalization();

    bool LoadFromDirectory(const System::UnicodeString &Directory,
                           const System::UnicodeString &RequestedLocale);
    bool SetLocale(const System::UnicodeString &LocaleName);

    System::UnicodeString Text(const System::UnicodeString &Key) const;
    System::UnicodeString Format(
        const System::UnicodeString &Key,
        const std::vector<TFormatArgument> &Arguments) const;

    System::UnicodeString CurrentLocale() const;
    const std::vector<TLocaleDescriptor> &AvailableLocales() const;
    const std::vector<System::UnicodeString> &Diagnostics() const;

private:
    System::UnicodeString FDirectory;
    System::UnicodeString FCurrentLocale;
    TStringMap FEnglish;
    TStringMap FActive;
    std::vector<TLocaleDescriptor> FAvailableLocales;
    std::vector<System::UnicodeString> FDiagnostics;

    void InstallEmergencyEnglish();
    void DiscoverLocales();
    bool IsKnownLocale(const System::UnicodeString &LocaleName) const;
    bool LoadLocaleFile(const System::UnicodeString &FileName,
                        TStringMap &Destination,
                        System::UnicodeString &Failure) const;
    bool IsTranslationCompatible(const System::UnicodeString &EnglishText,
                                 const System::UnicodeString &TranslatedText,
                                 System::UnicodeString &Failure) const;
    System::UnicodeString Resolve(const System::UnicodeString &Key) const;
    void AddDiagnostic(const System::UnicodeString &Message);
};

} // namespace RailOSLocalization

#endif
