using System.Text.RegularExpressions;

namespace DeskPilot.Core.P6;

/// <summary>Strips secrets and over-specific schedule data from text before memory persistence.</summary>
public static partial class ExperienceSanitizer
{
    private static readonly Regex ApiKeyLike = ApiKeyRegex();
    private static readonly Regex PasswordLike = PasswordRegex();
    private static readonly Regex BearerLike = BearerRegex();
    private static readonly Regex LongDigitRun = DigitRunRegex();

    public static string SanitizeIntent(string? text, int maxChars = 400)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var s = text.Trim();
        s = ApiKeyLike.Replace(s, "[redacted-key]");
        s = PasswordLike.Replace(s, "$1[redacted]");
        s = BearerLike.Replace(s, "Bearer [redacted]");
        // Avoid storing long numeric IDs that may be account numbers; keep short activity-like ids.
        s = LongDigitRun.Replace(s, "[redacted-digits]");
        if (s.Length > maxChars) s = s[..maxChars] + "…";
        return s;
    }

    public static string SanitizeNotes(string? text, int maxChars = 240) => SanitizeIntent(text, maxChars);

    [GeneratedRegex(@"\b(sk-|rk-|ghp_|xox[baprs]-)[A-Za-z0-9_\-]{8,}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ApiKeyRegex();

    [GeneratedRegex(@"(?i)(password|passwd|pwd|secret|api[_-]?key)\s*[:=]\s*\S+")]
    private static partial Regex PasswordRegex();

    [GeneratedRegex(@"\bBearer\s+[A-Za-z0-9\-._~+/]+=*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"\b\d{10,}\b")]
    private static partial Regex DigitRunRegex();
}
