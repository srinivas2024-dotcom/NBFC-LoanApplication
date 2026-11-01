using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Nbfc.BuildingBlocks.Messaging.RabbitMq;

public sealed class HandlerRegistry
{
    internal sealed record Registration(Type MessageType, string Consumer, Func<IServiceProvider, object, MessageContext, CancellationToken, Task> Invoke);

    private readonly Dictionary<string, Registration> _byType = [];

    internal IEnumerable<Type> MessageTypes => _byType.Values.Select(r => r.MessageType);
    internal bool HasHandlers => _byType.Count > 0;

    internal void Add<TMessage, THandler>() where TMessage : class where THandler : IMessageHandler<TMessage>
    {
        _byType[typeof(TMessage).Name] = new Registration(
            typeof(TMessage),
            typeof(THandler).Name,
            (sp, msg, ctx, ct) => sp.GetRequiredService<THandler>().HandleAsync((TMessage)msg, ctx, ct));
    }

    internal bool TryGet(string? typeName, out Registration registration) =>
        _byType.TryGetValue(typeName ?? "", out registration!);
}

/// <summary>
/// Consumes this service's queue. Each message is processed in one DB transaction together with its
/// inbox row (exactly-once processing). Failures go through delayed retry queues, then the DLQ.
/// </summary>
internal sealed partial class MessageConsumerHost<TDbContext>(
    RabbitMqConnection connection,
    HandlerRegistry registry,
    IServiceScopeFactory scopes,
    IOptions<RabbitMqOptions> options,
    TimeProvider clock,
    ILogger<MessageConsumerHost<TDbContext>> logger) : BackgroundService where TDbContext : DbContext
{
    internal static readonly ActivitySource Source = new("Nbfc.Messaging");
    private const string RetryHeader = "x-retry-count";
    private readonly RabbitMqOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var conn = await connection.GetAsync(stoppingToken);
                await using var channel = await conn.CreateChannelAsync(cancellationToken: stoppingToken);
                await Topology.DeclareExchangesAsync(channel, stoppingToken);
                await Topology.DeclareServiceQueuesAsync(channel, _options.ServiceName, registry.MessageTypes, stoppingToken);
                await channel.BasicQosAsync(0, _options.Prefetch, global: false, stoppingToken);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += (_, ea) => OnMessageAsync(channel, ea, stoppingToken);
                await channel.BasicConsumeAsync(_options.ServiceName, autoAck: false, consumer, stoppingToken);
                LogConsuming(_options.ServiceName);

                while (channel.IsOpen && !stoppingToken.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogBrokerUnavailable(ex);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task OnMessageAsync(IChannel channel, BasicDeliverEventArgs ea, CancellationToken ct)
    {
        var body = ea.Body.ToArray();
        var props = ea.BasicProperties;
        var headers = props.Headers;

        ActivityContext.TryParse(Topology.GetString(headers, "traceparent"), null, out var parent);
        using var activity = Source.StartActivity($"consume {props.Type}", ActivityKind.Consumer, parent);
        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.message.id", props.MessageId);

        if (!registry.TryGet(props.Type, out var registration))
        {
            await DeadLetterAsync(channel, ea, body, $"No handler for message type '{props.Type}'", ct);
            return;
        }

        object message;
        try
        {
            message = JsonSerializer.Deserialize(body, registration.MessageType, MessagingJson.Options)
                      ?? throw new JsonException("Empty message body");
        }
        catch (JsonException ex)
        {
            await DeadLetterAsync(channel, ea, body, ex.Message, ct);
            return;
        }

        var context = new MessageContext(
            Guid.Parse(props.MessageId!),
            Guid.TryParse(props.CorrelationId, out var correlationId) ? correlationId : Guid.Empty,
            Guid.TryParse(Topology.GetString(headers, "causation-id"), out var causationId) ? causationId : null,
            DateTimeOffset.TryParse(Topology.GetString(headers, "occurred-at"), out var occurredAt) ? occurredAt : clock.GetUtcNow(),
            props.Type!);

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<MessageContextAccessor>().Current = context;
            var db = scope.ServiceProvider.GetRequiredService<TDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            var alreadyProcessed = await db.Set<InboxMessage>()
                .AnyAsync(x => x.MessageId == context.MessageId && x.Consumer == registration.Consumer, ct);
            if (!alreadyProcessed)
            {
                db.Set<InboxMessage>().Add(new InboxMessage
                {
                    MessageId = context.MessageId,
                    Consumer = registration.Consumer,
                    ProcessedAt = clock.GetUtcNow(),
                });
                await registration.Invoke(scope.ServiceProvider, message, context, ct);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }

            await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            await RetryOrDeadLetterAsync(channel, ea, body, ex, ct);
        }
    }

    private async Task RetryOrDeadLetterAsync(IChannel channel, BasicDeliverEventArgs ea, byte[] body, Exception ex, CancellationToken ct)
    {
        var attempt = ea.BasicProperties.Headers is { } h && h.TryGetValue(RetryHeader, out var v) && v is int i ? i : 0;
        var max = Math.Min(_options.MaxRetries, Topology.RetryDelays.Length);
        if (attempt >= max)
        {
            await DeadLetterAsync(channel, ea, body, ex.ToString(), ct);
            return;
        }

        LogRetrying(ex, ea.BasicProperties.Type, attempt + 1);
        var props = CopyProperties(ea.BasicProperties);
        props.Headers![RetryHeader] = attempt + 1;
        props.Headers["x-last-error"] = ex.Message;
        await channel.BasicPublishAsync("", Topology.RetryQueue(_options.ServiceName, attempt + 1), mandatory: false, props, body, ct);
        await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, ct);
    }

    private async Task DeadLetterAsync(IChannel channel, BasicDeliverEventArgs ea, byte[] body, string reason, CancellationToken ct)
    {
        LogDeadLettered(ea.BasicProperties.Type, ea.BasicProperties.MessageId, reason);
        var props = CopyProperties(ea.BasicProperties);
        props.Headers!["x-dead-letter-reason"] = reason.Length > 2000 ? reason[..2000] : reason;
        await channel.BasicPublishAsync("", Topology.DeadLetterQueue(_options.ServiceName), mandatory: false, props, body, ct);
        await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, ct);
    }

    private static BasicProperties CopyProperties(IReadOnlyBasicProperties source) => new()
    {
        MessageId = source.MessageId,
        Type = source.Type,
        CorrelationId = source.CorrelationId,
        ContentType = source.ContentType,
        Persistent = true,
        Timestamp = source.Timestamp,
        Headers = source.Headers is null ? [] : new Dictionary<string, object?>(source.Headers),
    };

    [LoggerMessage(LogLevel.Information, "Consuming queue {Queue}")]
    private partial void LogConsuming(string queue);

    [LoggerMessage(LogLevel.Warning, "RabbitMQ unavailable; reconnecting in 5s")]
    private partial void LogBrokerUnavailable(Exception ex);

    [LoggerMessage(LogLevel.Warning, "Handling {MessageType} failed; scheduling retry {Attempt}")]
    private partial void LogRetrying(Exception ex, string? messageType, int attempt);

    [LoggerMessage(LogLevel.Error, "Message {MessageType} {MessageId} moved to DLQ: {Reason}")]
    private partial void LogDeadLettered(string? messageType, string? messageId, string reason);
}
