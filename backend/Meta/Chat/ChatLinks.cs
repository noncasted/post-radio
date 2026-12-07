using System.Text.RegularExpressions;

namespace Meta.Chat;

internal static class ChatLinks
{
    private static readonly Regex Link = new(
        """
        (?:^|[^\p{L}\p{N}_])
        (?:
            (?:[a-z][a-z0-9+.-]*:)?//[^\s/]
          | (?:https?|ftp|file|ws|wss|mailto|tel|sms|sip|data|blob|javascript|about|magnet|tg|discord|steam|geo|urn):[^\s]
          | (?:[\p{L}\p{N}][\p{L}\p{N}\p{M}-]*[.\u3002\uff0e\uff61])+
            (?:\p{L}[\p{L}\p{M}]{1,62}|xn--[a-z0-9-]+)(?:$|[^\p{L}\p{N}\p{M}_-])
          | (?:[0-9]{1,3}\.){3}[0-9]{1,3}(?:$|[^\p{L}\p{N}_])
          | \[[0-9a-f]*:[0-9a-f:.]+\]
          | localhost(?::[0-9]+|/)
          | !?\[[^\]\r\n]*\]\(\s*[^\s)]
          | <a\s+[^>]*\bhref\s*=\s*[^\s>]
        )
        """,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace |
        RegexOptions.NonBacktracking);

    public static bool ContainsLink(string value) => Link.IsMatch(value);
}
