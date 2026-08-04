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

/**
 * Loads flat UTF-8 JSON locale files and provides a fail-safe English fallback.
 *
 * Placeholder tokens use the form {name:type}.  Supported type names are a
 * translation contract (text, int, number, time and location); formatting is
 * deliberately string based so callers retain control over RailOS-specific
 * number and time rendering.
 */
class TLocalization
{
public:
    TLocalization();

    /** Load en-GB.json and the requested locale from Directory. */
    bool LoadFromDirectory(const System::UnicodeString &Directory,
                           const System::UnicodeString &RequestedLocale);

    /** Switch to a locale in the directory used by LoadFromDirectory(). */
    bool SetLocale(const System::UnicodeString &LocaleName);

    /** Return localized text, English text, or a visible [key] sentinel. */
    System::UnicodeString Text(const System::UnicodeString &Key) const;

    /** Substitute named {name:type} placeholders in localized text. */
    System::UnicodeString Format(
        const System::UnicodeString &Key,
        const std::vector<TFormatArgument> &Arguments) const;

    System::UnicodeString CurrentLocale() const;
    const std::vector<System::UnicodeString> &Diagnostics() const;

private:
    System::UnicodeString FDirectory;
    System::UnicodeString FCurrentLocale;
    TStringMap FEnglish;
    TStringMap FActive;
    std::vector<System::UnicodeString> FDiagnostics;

    void InstallEmergencyEnglish();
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
