using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Meta.Chat;

internal static class ChatLinks
{
    private static readonly Regex _link = new(
        """
        (?:^|[^\p{L}\p{N}_])
        (?:
            (?:[a-z][a-z0-9+.-]*:)?//[^\s/]
          | (?:https?|ftp|file|ws|wss|mailto|tel|sms|sip|data|blob|javascript|about|magnet|tg|discord|steam|geo|urn):[^\s]
          | (?:[0-9]{1,3}\.){3}[0-9]{1,3}(?:$|[^\p{L}\p{N}_])
          | \[[0-9a-f]*:[0-9a-f:.]+\]
          | localhost(?::[0-9]+|/)
          | !?\[[^\]\r\n]*\]\(\s*[^\s)]
          | <a\s+[^>]*\bhref\s*=\s*[^\s>]
        )
        """,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace |
        RegexOptions.NonBacktracking);

    private static readonly Regex _domain = new(
        """
        (?:^|[^\p{L}\p{N}_])
        (?:[\p{L}\p{N}][\p{L}\p{N}\p{M}-]*[.\u3002\uff0e\uff61])+
        (?<suffix>[\p{L}\p{N}\p{M}_-]+)
        """,
        RegexOptions.IgnorePatternWhitespace | RegexOptions.NonBacktracking);

    private static readonly HashSet<string> _domainSuffixes = LoadDomainSuffixes();

    public static bool ContainsLink(string value)
    {
        if (_link.IsMatch(value))
            return true;

        foreach (Match domain in _domain.Matches(value))
        {
            if (IsKnownDomainSuffix(domain.Groups["suffix"].Value))
                return true;
        }

        return false;
    }

    private static bool IsKnownDomainSuffix(string suffix)
    {
        if (Ascii.IsValid(suffix))
            return _domainSuffixes.Contains(suffix);

        try
        {
            return _domainSuffixes.Contains(new IdnMapping().GetAscii(suffix));
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static HashSet<string> LoadDomainSuffixes()
    {
        using var stream = typeof(ChatLinks).Assembly.GetManifestResourceStream("Meta.Chat.tlds-alpha-by-domain.txt")
                           ?? throw new InvalidOperationException("The IANA top-level domain list is missing.");
        using var reader = new StreamReader(stream);
        var suffixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        reader.ReadLine(); // IANA snapshot version.
        while (reader.ReadLine() is { } suffix)
            suffixes.Add(suffix);

        return suffixes;
    }
}
