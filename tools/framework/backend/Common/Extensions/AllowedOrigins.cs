using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Common.Extensions;

// Browser origins the WebGL client is served from. Configured as a comma-separated list under
// ConfigurationKey (env Cors__AllowedOrigins); in Development any loopback origin
// (localhost, 127.0.0.1, any port) is allowed on top of the list. Outside Development an empty list fails startup;
// a project without browser clients says so explicitly with NoBrowserOrigins as the whole value.
// An entry that is not a bare origin (path, query, fragment, user info) fails startup.
// An entry https://*.example.com allows the subdomains of example.com at any depth (same scheme and port), not
// example.com itself: hosts that serve every game from its own subdomain (CrazyGames: <slug>.game-files.crazygames.com).
public sealed class AllowedOrigins
{
    public AllowedOrigins(IReadOnlyList<string> origins, bool allowLoopback)
    {
        Origins = origins.Select(Normalize).ToArray();
        AllowLoopback = allowLoopback;
    }

    public const string ConfigurationKey = "Cors:AllowedOrigins";

    // The whole value of ConfigurationKey for a project whose clients are native only (they send no Origin): no
    // browser origin is allowed, Development still adds loopback. It is not an origin, so a list cannot contain it
    // by mistake, and an empty value still fails startup outside Development.
    public const string NoBrowserOrigins = "none";

    public IReadOnlyList<string> Origins { get; }
    public bool AllowLoopback { get; }

    public static AllowedOrigins Read(IConfiguration configuration, IHostEnvironment environment)
    {
        var raw = configuration[ConfigurationKey] ?? "";
        var origins = raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var isDevelopment = environment.IsDevelopment();

        if (origins.Contains(NoBrowserOrigins) == true)
        {
            if (origins.Length > 1)
            {
                throw new InvalidOperationException(
                    $"{ConfigurationKey}: '{NoBrowserOrigins}' is the whole value, " +
                    $"it cannot be combined with origins ('{raw}')");
            }

            return new AllowedOrigins([], isDevelopment);
        }

        if (origins.Length == 0 && isDevelopment == false)
        {
            throw new InvalidOperationException(
                $"{ConfigurationKey} is empty in {environment.EnvironmentName}: list the origins the client is served from " +
                $"(e.g. https://game.example,https://html-classic.itch.zone) or set '{NoBrowserOrigins}' " +
                "when the clients are native only");
        }

        return new AllowedOrigins(origins, isDevelopment);
    }

    public bool IsAllowed(string origin)
    {
        if (Uri.TryCreate(origin, UriKind.Absolute, out var uri) == false)
            return false;

        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            return false;

        if (AllowLoopback == true && uri.IsLoopback == true)
            return true;

        var normalized = uri.GetLeftPart(UriPartial.Authority);

        foreach (var allowed in Origins)
        {
            if (string.Equals(allowed, normalized, StringComparison.OrdinalIgnoreCase) == true)
                return true;

            if (IsWildcardMatch(allowed, normalized) == true)
                return true;
        }

        return false;
    }

    private const string WildcardMarker = "://*.";
    private const string WildcardProbe = "://wildcard.";

    // allowed: scheme://*.suffix[:port]; origin matches with the same scheme, a host ending in .suffix and the same port.
    private static bool IsWildcardMatch(string allowed, string origin)
    {
        var marker = allowed.IndexOf(WildcardMarker, StringComparison.Ordinal);

        if (marker < 0)
            return false;

        var scheme = allowed[..marker];
        var suffix = allowed[(marker + WildcardMarker.Length)..];

        return origin.StartsWith(scheme + "://", StringComparison.OrdinalIgnoreCase) == true
               && origin.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase) == true;
    }

    private static string Normalize(string origin)
    {
        var isWildcard = origin.Contains(WildcardMarker, StringComparison.Ordinal);
        var probe = isWildcard == true ? origin.Replace(WildcardMarker, WildcardProbe) : origin;

        if (Uri.TryCreate(probe, UriKind.Absolute, out var uri) == false
            || (isWildcard == true && uri.Host.Count(c => c == '.') < 2)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || uri.PathAndQuery != "/"
            || uri.Fragment.Length > 0
            || uri.UserInfo.Length > 0)
        {
            throw new InvalidOperationException($"{ConfigurationKey}: '{origin}' is not an origin (scheme://host[:port] or scheme://*.domain[:port])");
        }

        var normalized = uri.GetLeftPart(UriPartial.Authority);
        return isWildcard == true ? normalized.Replace(WildcardProbe, WildcardMarker) : normalized;
    }
}
