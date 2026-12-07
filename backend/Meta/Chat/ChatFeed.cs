using System.Threading.Channels;
using Infrastructure;
using Internal;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Meta.Chat;

public sealed class ChatFeed(ChatStorage storage, IMessaging messaging, ILogger<ChatFeed> logger) : BackgroundService
{
    private static readonly TimeSpan RecoveryInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);

    private readonly SharedViewableProperty<ChatPage?> _recent = new(null);
    private readonly Channel<bool> _refresh = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropWrite
    });

    public void View(IReadOnlyLifetime lifetime, Action<ChatPage?> onChanged)
    {
        _recent.View(lifetime, onChanged);
    }

    internal void Refresh()
    {
        _refresh.Writer.TryWrite(true);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var lifetime = new Lifetime();
        var subscribed = false;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                if (!subscribed)
                {
                    try
                    {
                        await messaging.RuntimeChannel.Listen<long>(lifetime, ChatService.UpdatesChannel,
                            _ => {
                                Refresh();
                                return Task.CompletedTask;
                            }, Refresh).WaitAsync(stoppingToken);
                        subscribed = true;
                    }
                    catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                    {
                        logger.LogWarning(exception, "Could not subscribe to chat updates");
                    }
                }

                _refresh.Reader.TryRead(out _);

                try
                {
                    var page = await storage.ReadRecent(stoppingToken);
                    if (page.LastId != _recent.Value?.LastId)
                        _recent.Set(page);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning(exception, "Could not read the recent chat messages");
                    await Task.Delay(RetryDelay, stoppingToken);
                    continue;
                }

                // Сверка с БД восстанавливает доставку, если запись сохранилась, а публикация не прошла.
                using var wakeUp = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                wakeUp.CancelAfter(subscribed ? RecoveryInterval : RetryDelay);
                try
                {
                    await _refresh.Reader.WaitToReadAsync(wakeUp.Token);
                }
                catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                {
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
}
