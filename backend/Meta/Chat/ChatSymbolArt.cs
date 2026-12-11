using System.Text.RegularExpressions;

namespace Meta.Chat;

internal static class ChatSymbolArt
{
    private static readonly Regex Drawing = new(
        @"(?:[\u2500-\u25ff\u2840-\u28ff!#%*+./:=@\\_|~-][\s\p{Cf}\u034f\u2800-\u283f\ufe00-\ufe0f]*){24}",
        RegexOptions.NonBacktracking);

    public static bool ContainsDrawing(string text) => Drawing.IsMatch(text);
}
