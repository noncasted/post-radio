using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Cluster.Deploy;
using Cluster.Monitoring.Online;
using Internal;
using Meta.Chat;
using MetaGateway.Presence;
using Microsoft.AspNetCore.Mvc;
using Orchestration;

namespace MetaGateway.Chat;

public static class ChatEndpoints
{
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);

    public static void MapChatEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapChatImage();
        var group = app.MapGroup("/api/radio/chat");
        group.MapGet("/stream", (ChatFeed feed, IDeploymentState<OnlineStatsLiveData> online, HttpContext context) => {
            context.Response.Headers["X-Accel-Buffering"] = "no";
            return TypedResults.ServerSentEvents(StreamMessages(feed, online, context.RequestAborted));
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

    private static async IAsyncEnumerable<SseItem<object>> StreamMessages(
        ChatFeed feed, IDeploymentState<OnlineStatsLiveData> online, [EnumeratorCancellation] CancellationToken cancellation)
    {
        var updates = Channel.CreateBounded<(ChatSnapshot? Snapshot, int Count)>(new BoundedChannelOptions(16)
        {
            SingleReader = true
        });
        var lifetime = new Lifetime();
        ChatSnapshot? previous = null;

        try
        {
            int? lastCount = null;
            online.View(lifetime, data => {
                if (data.UpdatedAt == default || data.Current == lastCount)
                    return;

                lastCount = data.Current;
                if (!updates.Writer.TryWrite((null, data.Current)))
                    updates.Writer.TryComplete();
            });

            feed.View(lifetime, snapshot => {
                if (snapshot is not null && !updates.Writer.TryWrite((snapshot, default)))
                    updates.Writer.TryComplete();
            });

            while (!cancellation.IsCancellationRequested)
            {
                var ready = await WaitForUpdate();

                if (!ready)
                {
                    if (updates.Reader.Completion.IsCompleted)
                        yield break;

                    yield return new SseItem<object>(Array.Empty<ChatMessage>(), "heartbeat");
                    continue;
                }

                if (!updates.Reader.TryRead(out var update))
                    continue;

                if (update.Snapshot is not { } snapshot)
                {
                    yield return new SseItem<object>(update.Count, "online");
                    continue;
                }

                var replace = previous is null || previous.RemovalVersion != snapshot.RemovalVersion;
                var after = replace ? 0 : previous!.Page.LastId;
                previous = snapshot;
                yield return new SseItem<object>(
                    snapshot.Page.Messages.Where(message => message.Id > after).ToArray(),
                    replace ? "snapshot" : "messages");
            }
        }
        finally
        {
            lifetime.Terminate();
        }

        async Task<bool> WaitForUpdate()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(HeartbeatInterval);

            try
            {
                return await updates.Reader.WaitToReadAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                return false;
            }
        }
    }
}
