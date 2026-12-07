using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Internal;
using Meta.Chat;
using Microsoft.AspNetCore.Mvc;

namespace MetaGateway.Chat;

public static class ChatEndpoints
{
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);

    public static void MapChatEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/radio/chat");
        group.MapGet("/stream", (ChatFeed feed, HttpContext context) => {
            context.Response.Headers["X-Accel-Buffering"] = "no";
            return TypedResults.ServerSentEvents(StreamMessages(feed, context.RequestAborted));
        });
        group.MapPost("/messages", SendMessage).WithMetadata(new RequestSizeLimitAttribute(8 * 1024));
    }

    private static async Task<IResult> SendMessage(GuestChatPost post, ChatService chat, HttpContext context)
    {
        var remoteIp = context.Connection.RemoteIpAddress;
        if (remoteIp?.IsIPv4MappedToIPv6 == true)
            remoteIp = remoteIp.MapToIPv4();

        var status = await chat.SendGuest(remoteIp?.ToString() ?? "unknown", post.Name, post.Text, context.RequestAborted);

        if (status == ChatSendStatus.RateLimited)
            context.Response.Headers.RetryAfter = ChatCooldown.Seconds.ToString();

        return status switch
        {
            ChatSendStatus.Sent => Results.NoContent(),
            ChatSendStatus.Invalid => Results.BadRequest(),
            ChatSendStatus.Rejected => Results.StatusCode(StatusCodes.Status422UnprocessableEntity),
            ChatSendStatus.RateLimited => Results.StatusCode(StatusCodes.Status429TooManyRequests),
            ChatSendStatus.ModerationUnavailable => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
            _ => throw new ArgumentOutOfRangeException(nameof(status))
        };
    }

    private static async IAsyncEnumerable<SseItem<ChatMessage[]>> StreamMessages(
        ChatFeed feed, [EnumeratorCancellation] CancellationToken cancellation)
    {
        var snapshots = Channel.CreateBounded<ChatPage>(new BoundedChannelOptions(1)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });
        var lifetime = new Lifetime();
        long? lastId = null;

        try
        {
            feed.View(lifetime, page => {
                if (page is not null)
                    snapshots.Writer.TryWrite(page);
            });

            while (!cancellation.IsCancellationRequested)
            {
                var ready = await WaitForSnapshot();

                if (!ready)
                {
                    yield return new SseItem<ChatMessage[]>([], "heartbeat");
                    continue;
                }

                if (!snapshots.Reader.TryRead(out var page))
                    continue;

                var messages = page.Messages.Where(message => message.Id > lastId.GetValueOrDefault()).ToArray();
                var eventType = lastId is null ? "snapshot" : "messages";
                lastId = page.LastId;
                yield return new SseItem<ChatMessage[]>(messages, eventType);
            }
        }
        finally
        {
            lifetime.Terminate();
        }

        async Task<bool> WaitForSnapshot()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(HeartbeatInterval);

            try
            {
                return await snapshots.Reader.WaitToReadAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                return false;
            }
        }
    }
}
