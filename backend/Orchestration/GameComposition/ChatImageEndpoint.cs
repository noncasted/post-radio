using Meta.Chat;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Orchestration;

public static class ChatImageEndpoint
{
    public static void MapChatImage(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/radio/chat/messages/{id:long}/image", GetImage);
    }

    private static async Task<IResult> GetImage(long id, ChatStorage storage, HttpResponse response,
        CancellationToken cancellation)
    {
        var image = await storage.ReadImage(id, cancellation);
        if (image is null)
            return Results.NotFound();

        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers.CacheControl = "no-store";
        return Results.File(image.Bytes, image.ContentType);
    }
}
