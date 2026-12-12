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

    public async Task SongsAdded(PlaylistLoadResult result)
    {
        if (result.Count == 0)
            return;

        var message = new StringBuilder($"Добавили в коллекцию Post Radio {Tracks(result.Count)}.");
        foreach (var (name, tracks) in result.Playlists.OrderBy(p => p.Name))
        {
            var heading = $"<b>{Label(name)}</b>";
            var first = true;
            foreach (var (author, title) in tracks.OrderBy(t => t.Author).ThenBy(t => t.Title))
            {
                var line = string.IsNullOrWhiteSpace(author) ? Label(title) : $"{Label(author)} — {Label(title)}";
                if (message.Length + (first ? heading.Length : 0) + line.Length > 3900)
                {
                    if (!await Publish(result.Count, message.ToString()))
                        return;

                    message.Clear().Append("Продолжение подборки Post Radio");
                    first = true;
                    await Task.Delay(TimeSpan.FromSeconds(1));
                }

                if (first)
                    message.Append("\n\n").Append(heading);

                message.Append('\n').Append(line);
                first = false;
            }
        }

        await Publish(result.Count, message.ToString());
    }

    private static string Label(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "Без названия";

        var text = value.Trim().ReplaceLineEndings(" ");
        if (text.Length > 240)
            text = text[..(char.IsHighSurrogate(text[239]) ? 239 : 240)] + "…";

        return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    }

    private static string Tracks(int count) => $"{count} {Plural(count, "трек", "трека", "треков")}";

    public Task ImagesAdded(int count) =>
        Publish(count, $"Добавили на Post Radio {count} {Plural(count, "новый фон", "новых фона", "новых фонов")}.");

    private async Task<bool> Publish(int count, string message)
    {
        var token = configuration["Telegram:BotToken"]?.Trim();
        if (count <= 0 || string.IsNullOrEmpty(token))
            return false;

        try
        {
            // Адрес Bot API содержит секрет. Не передаём его в трассировку и журналы ошибок.
            using var scope = SuppressInstrumentationScope.Begin();
            using var response = await client.PostAsJsonAsync($"https://api.telegram.org/bot{token}/sendMessage", new
            {
                chat_id = "@posttradio",
                parse_mode = "HTML",
                text = $"{message}\n\nСлушать радио → https://post-radio.ru/",
                link_preview_options = new { is_disabled = true }
            });
            if (response.IsSuccessStatusCode)
                return true;

            logger.LogWarning("Telegram announcement failed with HTTP {StatusCode}", (int)response.StatusCode);
        }
        catch (Exception ex)
        {
            logger.LogWarning("Telegram announcement failed: {ErrorType}", ex.GetType().Name);
        }

        return false;
    }

    private static string Plural(int count, string one, string few, string many) =>
        count % 100 is >= 11 and <= 14 ? many : (count % 10) switch
        {
            1 => one,
            2 or 3 or 4 => few,
            _ => many
        };
}
