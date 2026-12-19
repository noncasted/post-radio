using System.Threading.Channels;
using Internal;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Meta.Chat.Moderation;

public sealed class ChatModerationWorker(
    ChatModerationQueue queue,
    ChatModeration moderation,
    ChatStorage storage,
    ChatFeed feed,
    ILogger<ChatModerationWorker> logger) : BackgroundService
{
    private static readonly TimeSpan RecoveryInterval = TimeSpan.FromSeconds(30);

    private readonly Channel<bool> _wakeUp = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropWrite
    });
    private long _publishedThrough;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var lifetime = new Lifetime();

        try
        {
            feed.View(lifetime, snapshot => {
                if (snapshot is null)
                    return;

                Interlocked.Exchange(ref _publishedThrough, snapshot.Page.LastId);
                _wakeUp.Writer.TryWrite(true);
            });

            while (!stoppingToken.IsCancellationRequested)
            {
                using var wakeUp = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                wakeUp.CancelAfter(RecoveryInterval);
                try
                {
                    await _wakeUp.Reader.ReadAsync(wakeUp.Token);
                }
                catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                {
                }

                try
                {
                    await Drain(stoppingToken);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning(exception, "Could not drain pending chat moderation");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            lifetime.Terminate();
        }
    }

    private async Task Drain(CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested)
        {
            // Сначала сообщение должно попасть в поток, который получают слушатели.
            var claims = await queue.Claim(Interlocked.Read(ref _publishedThrough), cancellation);
            if (claims.Count == 0)
                return;

            await Task.WhenAll(claims.Select(claim => Moderate(claim, cancellation)));
        }
    }

    private async Task Moderate(ChatModerationClaim claim, CancellationToken cancellation)
    {
        var message = claim.Message;
        if (!await moderation.ShouldBlock(message.Name, message.Text, cancellation))
        {
            await queue.Complete(claim, cancellation);
            return;
        }

        if (await storage.Remove(message.Id, claim.LeaseUntil, cancellation))
            feed.Announce(message.Id);
    }
}
