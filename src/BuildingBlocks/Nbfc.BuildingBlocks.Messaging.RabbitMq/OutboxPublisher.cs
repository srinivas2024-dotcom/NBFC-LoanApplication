using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Nbfc.BuildingBlocks.Messaging.RabbitMq;

/// <summary>Scoped per request / per consumed message so causation flows from the message being handled.</summary>
public sealed class MessageContextAccessor
{
    public MessageContext? Current { get; set; }
}

internal sealed class OutboxPublisher<TDbContext>(TDbContext db, MessageContextAccessor contextAccessor, TimeProvider clock)
    : IMessagePublisher where TDbContext : DbContext
{
    public void Publish<TMessage>(TMessage message, Guid correlationId) where TMessage : class
    {
        var type = typeof(TMessage);
        db.Set<OutboxMessage>().Add(new OutboxMessage
        {
            Exchange = Exchanges.For(type),
            RoutingKey = Exchanges.RoutingKey(type),
            MessageType = type.Name,
            CorrelationId = correlationId,
            CausationId = contextAccessor.Current?.MessageId,
            Payload = JsonSerializer.Serialize(message, MessagingJson.Options),
            TraceParent = Activity.Current?.Id,
            OccurredAt = clock.GetUtcNow(),
        });
    }
}

public static class MessagingJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
