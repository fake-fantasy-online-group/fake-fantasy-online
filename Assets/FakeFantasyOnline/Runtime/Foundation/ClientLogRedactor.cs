using System.Text.RegularExpressions;

namespace FakeFantasyOnline.Foundation
{
/// <summary>
/// /report redaction, applied on the client before compression; the server re-applies its own set
/// (session/client_log.go clientLogRedactions) as a backstop. Rule order matches the server.
/// </summary>
/// <remarks>
/// Differences, both deliberate and both stricter-or-safer for the player:
/// <list type="bullet">
/// <item>The key/value rule also accepts the full-width colon (<c>密码：123456</c>).</item>
/// <item>A long base64-like run is only masked when it mixes letters and digits. Pure-letter runs
/// are file paths and type names in stack traces (Assets/FakeFantasyOnline/Runtime/...), which the
/// unconditional server rule would otherwise turn into [b64].</item>
/// </list>
/// </remarks>
public static class ClientLogRedactor
{
    private static readonly Regex Authorization = new Regex(
        @"(?i)(authorization\s*[:=：]\s*)(bearer\s+|basic\s+)?[^\s,;""'&]+", RegexOptions.CultureInvariant);
    private static readonly Regex KeyValue = new Regex(
        @"(?i)((?:token|ticket|session|password|passwd|pwd|secret|密码)[A-Za-z_]*[""']?\s*[:=：]\s*[""']?)[^\s,;""'&]+",
        RegexOptions.CultureInvariant);
    private static readonly Regex Email = new Regex(
        @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant);
    private static readonly Regex Hex = new Regex(@"\b[0-9a-fA-F]{32,}\b", RegexOptions.CultureInvariant);
    private static readonly Regex Base64 = new Regex(@"[A-Za-z0-9+/_\-]{32,}={0,2}", RegexOptions.CultureInvariant);
    private static readonly Regex Phone = new Regex(
        @"(?<![0-9])(?:\+?86[\- ]?)?1[3-9][0-9]{9}(?![0-9])", RegexOptions.CultureInvariant);

    public static string Redact(string text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
        text = Authorization.Replace(text, "${1}***");
        text = KeyValue.Replace(text, "${1}***");
        text = Email.Replace(text, "[email]");
        text = Hex.Replace(text, "[hex]");
        text = Base64.Replace(text, match => MixesLettersAndDigits(match.Value) ? "[b64]" : match.Value);
        text = Phone.Replace(text, "[phone]");
        return text;
    }

    private static bool MixesLettersAndDigits(string value)
    {
        bool letter = false, digit = false;
        foreach (char c in value)
        {
            if (c >= '0' && c <= '9') digit = true;
            else if (c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z') letter = true;
            if (letter && digit) return true;
        }
        return false;
    }
}
}
