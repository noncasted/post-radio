using System.Text;
using Meta.Media;
using Microsoft.AspNetCore.Mvc;

namespace MetaGateway;

public static class SuggestionEndpoint
{
    private static readonly SemaphoreSlim Writers = new(3);

    public static void MapSuggestions(this RouteGroupBuilder group)
    {
        group.MapPost("/suggestions/{kind}", Receive);
    }

    private static async Task<IResult> Receive(string kind, HttpRequest request,
        [FromServices] SuggestionInbox inbox, CancellationToken cancellationToken)
    {
        if (kind is not ("music" or "image"))
            return Results.BadRequest();

        if (!await Writers.WaitAsync(0, cancellationToken))
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);

        try
        {
            var limit = kind == "music" ? 8192 : 10 * 1024 * 1024;
            var path = inbox.CreatePath(kind, limit);
            if (path == null)
                return Results.StatusCode(StatusCodes.Status507InsufficientStorage);

            return await Save(request.Body, kind, path, limit, cancellationToken);
        }
        finally
        {
            Writers.Release();
        }
    }

    private static async Task<IResult> Save(Stream body, string kind, string path, int limit,
        CancellationToken cancellationToken)
    {
        var temp = path + ".tmp";
        try
        {
            string extension;
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             bufferSize: 65536, useAsync: true))
            {
                var buffer = new byte[65536];
                var count = await body.ReadAtLeastAsync(buffer, kind == "music" ? limit + 1 : 12,
                    throwOnEndOfStream: false, cancellationToken);
                if (count > limit)
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

                if (kind == "music")
                {
                    var link = Encoding.UTF8.GetString(buffer, 0, count).Trim();
                    if (link.Length > 2048 || link.Any(char.IsWhiteSpace) || link.Any(char.IsControl) ||
                        !Uri.TryCreate(link, UriKind.Absolute, out var uri) ||
                        uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0)
                        return Results.BadRequest();

                    extension = ".txt";
                    await file.WriteAsync(Encoding.UTF8.GetBytes(link), cancellationToken);
                }
                else
                {
                    extension = DetectExtension(buffer.AsSpan(0, count));
                    if (extension.Length == 0)
                        return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

                    while (count > 0)
                    {
                        if (file.Position + count > limit)
                            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

                        await file.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                        count = await body.ReadAsync(buffer, cancellationToken);
                    }
                }
            }

            File.Move(temp, path + extension);
            return Results.Created();
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private static string DetectExtension(ReadOnlySpan<byte> header)
    {
        if (header.Length < 12)
            return "";

        if (header.StartsWith((ReadOnlySpan<byte>)[0xff, 0xd8, 0xff]))
            return ".jpg";

        if (header.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4e, 0x47, 13, 10, 26, 10]))
            return ".png";

        return header.StartsWith("RIFF"u8) && header[8..].StartsWith("WEBP"u8) ? ".webp" : "";
    }
}
