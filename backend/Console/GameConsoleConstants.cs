namespace Console;

// Pages of the radio console. The infrastructure pages are in ConsoleConstants of the framework console.
public static class GameConsoleConstants
{
    public static class Pages
    {
        public const string Benchmarks = "/benchmarks";
        public const string FrontendOptions = "/frontend-options";
        public const string Statistics = "/statistics";
        public const string Actions = "/actions";
        public const string Playlists = "/playlists";
        public const string Songs = "/songs";
        public const string Images = "/images";
        public const string Suggestions = "/suggestions";
        public const string Listener = "/listeners";

        public static string ListenerDetail(string clientId)
        {
            return $"{Listener}?clientId={Uri.EscapeDataString(clientId)}";
        }

        public static string PlaylistDetail(Guid id)
        {
            return $"{Playlists}/{id}";
        }
    }
}
