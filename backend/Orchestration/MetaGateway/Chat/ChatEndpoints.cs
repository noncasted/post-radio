using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Internal;
using Meta.Chat;
using MetaGateway.Presence;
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

        var clientIds = context.Request.Headers["X-Radio-Client-Id"];
        var clientId = clientIds.Count == 1 ? clientIds[0]?.Trim() : null;
        if (clientId is { Length: 0 or > ListenerPresence.MaxClientIdLength } || clientId?.Any(char.IsControl) == true)
            clientId = null;

        var status = await chat.SendGuest(remoteIp?.ToString() ?? "unknown", clientId, post.Name, post.Text,
            context.RequestAborted);

        if (status == ChatSendStatus.RateLimited)
            context.Response.Headers.RetryAfter = ChatCooldown.Seconds.ToString();

        return status switch
        {
            ChatSendStatus.Sent => Results.NoContent(),
            ChatSendStatus.Invalid => Results.BadRequest(),
            ChatSendStatus.LinkBlocked => Results.UnprocessableEntity(),
            ChatSendStatus.SymbolArtBlocked => Results.Text("symbol_art", statusCode: StatusCodes.Status422UnprocessableEntity),
            ChatSendStatus.RateLimited => Results.StatusCode(StatusCodes.Status429TooManyRequests),
            _ => throw new ArgumentOutOfRangeException(nameof(status))
        };
    }

    private static async IAsyncEnumerable<SseItem<ChatMessage[]>> StreamMessages(
        ChatFeed feed, [EnumeratorCancellation] CancellationToken cancellation)
    {
        var snapshots = Channel.CreateBounded<ChatSnapshot>(new BoundedChannelOptions(16)
        {
            SingleReader = true,
            SingleWriter = true
        });
        var lifetime = new Lifetime();
        ChatSnapshot? previous = null;

        try
        {
            feed.View(lifetime, snapshot => {
                if (snapshot is not null && !snapshots.Writer.TryWrite(snapshot))
                    snapshots.Writer.TryComplete();
            });

            while (!cancellation.IsCancellationRequested)
            {
                var ready = await WaitForSnapshot();

                if (!ready)
                {
                    if (snapshots.Reader.Completion.IsCompleted)
                        yield break;

                    yield return new SseItem<ChatMessage[]>([], "heartbeat");
                    continue;
                }

                if (!snapshots.Reader.TryRead(out var snapshot))
                    continue;

                var replace = previous is null || previous.RemovalVersion != snapshot.RemovalVersion;
                var after = replace ? 0 : previous!.Page.LastId;
                previous = snapshot;
                yield return new SseItem<ChatMessage[]>(
                    snapshot.Page.Messages.Where(message => message.Id > after).ToArray(),
                    replace ? "snapshot" : "messages");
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
