using System.Net.Http.Json;
using System.Text;
using Meta.Audio;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenTelemetry;

namespace Meta.Telegram;

public sealed class TelegramAnnouncements(
    HttpClient client,
    IConfiguration configuration,
    ILogger<TelegramAnnouncements> logger) : IDisposable
{
    public void Dispose() => client.Dispose();

    public Task SongsAdded(PlaylistFetchResult result)
    {
        var message = new StringBuilder($"Добавили в коллекцию Post Radio {Tracks(result.Count)}.\n");
        var groups = result.Playlists.OrderByDescending(p => p.Count).ThenBy(p => p.Name).ToArray();
        foreach (var (name, count) in groups)
        {
            var title = string.IsNullOrWhiteSpace(name) ? "Без названия" : name.Trim().ReplaceLineEndings(" ");
            var line = $"\n{title} — {Tracks(count)}";
            if (message.Length + line.Length > 3900)
            {
                message.Append("\n…");
                break;
            }

            message.Append(line);
        }

        if (groups.Sum(p => p.Count) > result.Count)
            message.Append("\n\nВ общем итоге каждый трек учтён один раз.");

        return Publish(result.Count, message.ToString());
    }

    private static string Tracks(int count) => $"{count} {Plural(count, "трек", "трека", "треков")}";

    public Task ImagesAdded(int count) =>
        Publish(count, $"Добавили на Post Radio {count} {Plural(count, "новый фон", "новых фона", "новых фонов")}.");

    private async Task Publish(int count, string message)
    {
        var token = configuration["Telegram:BotToken"]?.Trim();
        if (count <= 0 || string.IsNullOrEmpty(token))
            return;

        try
        {
            // Адрес Bot API содержит секрет. Не передаём его в трассировку и журналы ошибок.
            using var scope = SuppressInstrumentationScope.Begin();
            using var response = await client.PostAsJsonAsync($"https://api.telegram.org/bot{token}/sendMessage", new
            {
                chat_id = "@posttradio",
                text = $"{message}\n\nСлушать радио → https://post-radio.ru/",
                link_preview_options = new { is_disabled = true }
            });
            if (!response.IsSuccessStatusCode)
                logger.LogWarning("Telegram announcement failed with HTTP {StatusCode}", (int)response.StatusCode);
        }
        catch (Exception ex)
        {
            logger.LogWarning("Telegram announcement failed: {ErrorType}", ex.GetType().Name);
        }
    }

    private static string Plural(int count, string one, string few, string many) =>
        count % 100 is >= 11 and <= 14 ? many : (count % 10) switch
        {
            1 => one,
            2 or 3 or 4 => few,
            _ => many
        };
}
