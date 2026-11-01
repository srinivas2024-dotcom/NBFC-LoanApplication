namespace Nbfc.BuildingBlocks.Messaging;

/// <summary>A fact that happened; any number of services may subscribe.</summary>
public interface IIntegrationEvent;

/// <summary>A request for exactly one service to do something.</summary>
public interface IIntegrationCommand;

public static class Exchanges
{
    public const string Events = "nbfc.events";
    public const string Commands = "nbfc.commands";

    public static string For(Type messageType) =>
        typeof(IIntegrationCommand).IsAssignableFrom(messageType) ? Commands : Events;

    /// <summary>Routing key = contract type name, e.g. "KycVerified". Contract names are unique across services.</summary>
    public static string RoutingKey(Type messageType) => messageType.Name;
}

public sealed record MessageContext(
    Guid MessageId,
    Guid CorrelationId,
    Guid? CausationId,
    DateTimeOffset OccurredAt,
    string MessageType);

public interface IMessageHandler<in TMessage> where TMessage : class
{
    Task HandleAsync(TMessage message, MessageContext context, CancellationToken ct);
}

/// <summary>
/// Stages a message in the transactional outbox of the current unit of work.
/// Nothing is sent until the caller's SaveChanges commits.
/// </summary>
public interface IMessagePublisher
{
    void Publish<TMessage>(TMessage message, Guid correlationId) where TMessage : class;
}
