using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Meta.Chat;

internal static class ChatNames
{
    private static readonly Regex Admin = new(
        @"[aаαɑᴀᎪ][dдԁᴅ][mмμᴍ][iиіιıɪ][nнhηɴʜ]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsReserved(string name, string? adminName = null)
    {
        const char rightToLeftOverride = '\u202e';
        if (name.Contains(rightToLeftOverride))
            return true;

        var key = ComparisonKey(name);
        return Admin.IsMatch(key) ||
            adminName is not null && key.Equals(ComparisonKey(adminName), StringComparison.OrdinalIgnoreCase);
    }

    public static string GuestDisplayName(string name) =>
        IsReserved(name) ? ChatService.GuestName : name;

    public static string ComparisonKey(string name)
    {
        var key = new StringBuilder(name.Length);
        foreach (var rune in name.Normalize(NormalizationForm.FormKD).EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format
                or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
                continue;

            key.Append(rune);
        }

        return key.ToString();
    }
}
