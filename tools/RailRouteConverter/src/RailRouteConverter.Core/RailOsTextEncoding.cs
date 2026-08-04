using System.Text;

namespace RailRouteConverter;

internal static class RailOsTextEncoding
{
    static RailOsTextEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Value = Encoding.GetEncoding(
            936,
            EncoderFallback.ExceptionFallback,
            DecoderFallback.ExceptionFallback);
    }

    public static Encoding Value { get; }

    public static bool CanEncode(string? value)
    {
        if (string.IsNullOrEmpty(value)) return true;
        try
        {
            _ = Value.GetByteCount(value);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    public static string Sanitize(string? value, bool rejectComma = false)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var result = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (character is '\0' or '\n' or '\r' || (rejectComma && character == ','))
            {
                result.Append('?');
                continue;
            }
            try
            {
                _ = Value.GetByteCount(character.ToString());
                result.Append(character);
            }
            catch (EncoderFallbackException)
            {
                result.Append('?');
            }
        }
        return result.ToString();
    }
}
