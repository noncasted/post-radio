using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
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
                    if (!await Publish(message.ToString()))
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

        await Publish(message.ToString());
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

    private const string Channel = "@posttradio";

    public async Task<int> ImagesAdded(IEnumerable<string> keys, Func<string, Task<byte[]>> preparePhoto)
    {
        if (string.IsNullOrWhiteSpace(configuration["Telegram:BotToken"]))
            return 0;

        var failed = 0;
        var photos = new List<byte[]>(8);
        var sent = false;
        var uploaded = 0;
        foreach (var key in keys)
        {
            uploaded++;
            byte[] photo;
            try
            {
                photo = await preparePhoto(key);
            }
            catch (Exception ex)
            {
                logger.LogWarning("Telegram photo preparation failed: {ErrorType}", ex.GetType().Name);
                failed++;
                continue;
            }

            // Оставляем последний альбом до конца, даже если дальше остались только ошибки подготовки.
            if (photos.Count == 8)
            {
                if (!await PublishPhotos(photos, sent, ""))
                    failed += photos.Count;
                sent = true;
                photos.Clear();
            }
            photos.Add(photo);
        }

        var caption = $"Добавили на Post Radio {uploaded} {Plural(uploaded, "новый фон", "новых фона", "новых фонов")}.";
        if (photos.Count > 0 && !await PublishPhotos(photos, sent, caption))
            failed += photos.Count;

        return failed;
    }

    private async Task<bool> PublishPhotos(List<byte[]> photos, bool continuation, string caption)
    {
        if (continuation)
            await Task.Delay(TimeSpan.FromSeconds(1));

        var count = photos.Count;
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(Channel), "chat_id");
        form.Add(new StringContent("true"), "disable_notification");
        if (count == 1)
            form.Add(new StringContent(caption), "caption");
        else
        {
            var media = photos.Select((_, i) => new
            {
                type = "photo",
                media = $"attach://photo{i}",
                caption = i == 0 ? caption : ""
            });
            form.Add(new StringContent(JsonSerializer.Serialize(media)), "media");
        }

        for (var i = 0; i < count; i++)
        {
            var file = new ByteArrayContent(photos[i]);
            file.Headers.ContentType = new("image/jpeg");
            form.Add(file, count == 1 ? "photo" : $"photo{i}", $"background-{i}.jpg");
        }

        return await Send(count == 1 ? "sendPhoto" : "sendMediaGroup", form);
    }

    private async Task<bool> Publish(string message)
    {
        using var content = JsonContent.Create(new
        {
            chat_id = Channel,
            disable_notification = true,
            parse_mode = "HTML",
            text = message,
            link_preview_options = new { is_disabled = true }
        });
        return await Send("sendMessage", content);
    }

    private async Task<bool> Send(string method, HttpContent content)
    {
        var token = configuration["Telegram:BotToken"]?.Trim();
        if (string.IsNullOrEmpty(token))
            return false;

        try
        {
            using var scope = SuppressInstrumentationScope.Begin();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(method == "sendMessage" ? 5 : 60));
            using var response = await client.PostAsync($"https://api.telegram.org/bot{token}/{method}", content, timeout.Token);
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
