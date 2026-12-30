using System.Text.RegularExpressions;

namespace Lumen.Services.Logging;

/// <summary>
/// The last line of defence. Callers must not log anything private, but an error message
/// from somewhere else can carry it, so everything is checked again before it is written.
/// </summary>
internal static partial class Redactor
{
    public static string Clean(string text)
    {
        text = Address().Replace(text, "[address]");
        text = Email().Replace(text, "[email]");
        text = Named().Replace(text, "$1=[hidden]");
        text = Pair().Replace(text, "[location]");
        text = Precise().Replace(text, "[number]");
        text = Hex().Replace(text, "[hidden]");
        text = Coded().Replace(text, m => LooksSecret(m.Value) ? "[hidden]" : m.Value);
        return UserFolder().Replace(text, "${1}[user]");
    }

    private static bool LooksSecret(string word) =>
        word.Length >= 40 || (word.Any(char.IsAsciiDigit) && word.Any(char.IsAsciiLetter));

    [GeneratedRegex(@"\b[a-z][a-z0-9+.\-]*://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    [GeneratedRegex(@"[^\s@<>""'(),;:=]+(@|%40)[^\s@<>""'(),;:=]+\.[^\s@<>""'(),;:=]+")]
    private static partial Regex Email();

    [GeneratedRegex(@"\b(token|password|passwd|pwd|secret|key|sign|authorization|latitude|longitude|ssid)[""']?\s*[:=]\s*(""[^""]*""|'[^']*'|[^\s,;&)]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Named();

    [GeneratedRegex(@"-?\d{1,3}\.\d{2,}\s*,\s*-?\d{1,3}\.\d{2,}")]
    private static partial Regex Pair();

    [GeneratedRegex(@"(?<![\d.])-?\d{1,3}\.\d{4,}")]
    private static partial Regex Precise();

    [GeneratedRegex(@"(?<![A-Za-z0-9])[0-9a-fA-F]{8}(-?[0-9a-fA-F]{4}){2,}(-?[0-9a-fA-F]+)*(?![A-Za-z0-9])")]
    private static partial Regex Hex();

    [GeneratedRegex(@"[A-Za-z0-9+/_=\-]{20,}")]
    private static partial Regex Coded();

    [GeneratedRegex(@"([\\/]Users[\\/])[^\\/'""]+", RegexOptions.IgnoreCase)]
    private static partial Regex UserFolder();
}
