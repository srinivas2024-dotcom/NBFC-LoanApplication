using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace Nbfc.BuildingBlocks.Messaging.RabbitMq;

/// <summary>
/// Polls outbox_messages and publishes them with publisher confirms. Rows are locked with
/// FOR UPDATE SKIP LOCKED so several instances of a service can dispatch in parallel safely.
/// </summary>
internal sealed partial class OutboxDispatcher<TDbContext>(
    RabbitMqConnection connection,
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<OutboxDispatcher<TDbContext>> logger) : BackgroundService where TDbContext : DbContext
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan Retention = TimeSpan.FromDays(7);
    private DateTimeOffset _lastCleanup = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        IChannel? channel = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (channel is not { IsOpen: true })
                {
                    var conn = await connection.GetAsync(stoppingToken);
                    channel = await conn.CreateChannelAsync(
                        new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
                        stoppingToken);
                    await Topology.DeclareExchangesAsync(channel, stoppingToken);
                }

                var dispatched = await DispatchBatchAsync(channel, stoppingToken);
                await CleanupAsync(stoppingToken);
                if (dispatched == 0) await Task.Delay(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogDispatchFailed(ex);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }

        if (channel is not null) await channel.DisposeAsync();
    }

    private async Task<int> DispatchBatchAsync(IChannel channel, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var batch = await db.Set<OutboxMessage>()
            .FromSql($"SELECT * FROM outbox_messages WHERE dispatched_at IS NULL ORDER BY occurred_at LIMIT 50 FOR UPDATE SKIP LOCKED")
            .ToListAsync(ct);

        foreach (var message in batch)
        {
            var props = new BasicProperties
            {
                MessageId = message.Id.ToString(),
                Type = message.MessageType,
                CorrelationId = message.CorrelationId.ToString(),
                ContentType = "application/json",
                Persistent = true,
                Timestamp = new AmqpTimestamp(message.OccurredAt.ToUnixTimeSeconds()),
                Headers = new Dictionary<string, object?>
                {
                    ["causation-id"] = message.CausationId?.ToString(),
                    ["occurred-at"] = message.OccurredAt.ToString("O"),
                    ["traceparent"] = message.TraceParent,
                },
            };

            try
            {
                // With confirmation tracking enabled this completes only after the broker has confirmed the message.
                // Commands are mandatory: if the target service has never declared its queue the broker returns
                // the message, the publish throws, and the row stays pending until the queue exists.
                await channel.BasicPublishAsync(message.Exchange, message.RoutingKey,
                    mandatory: message.Exchange == Exchanges.Commands, props,
                    Encoding.UTF8.GetBytes(message.Payload), ct);
                message.DispatchedAt = clock.GetUtcNow();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.Attempts++;
                message.LastError = ex.Message;
                LogPublishFailed(ex, message.Id, message.MessageType);
                if (!channel.IsOpen) break;
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return batch.Count(m => m.DispatchedAt is not null);
    }

    private async Task CleanupAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (now - _lastCleanup < TimeSpan.FromHours(1)) return;
        _lastCleanup = now;

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDbContext>();
        var cutoff = now - Retention;
        await db.Set<OutboxMessage>().Where(m => m.DispatchedAt < cutoff).ExecuteDeleteAsync(ct);
        await db.Set<InboxMessage>().Where(m => m.ProcessedAt < cutoff).ExecuteDeleteAsync(ct);
    }

    [LoggerMessage(LogLevel.Warning, "Outbox dispatch loop failed; retrying shortly")]
    private partial void LogDispatchFailed(Exception ex);

    [LoggerMessage(LogLevel.Warning, "Publishing outbox message {MessageId} ({MessageType}) failed")]
    private partial void LogPublishFailed(Exception ex, Guid messageId, string messageType);
}
