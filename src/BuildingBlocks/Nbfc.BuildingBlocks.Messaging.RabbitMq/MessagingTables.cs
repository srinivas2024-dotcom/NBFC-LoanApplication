using Microsoft.EntityFrameworkCore;

namespace Nbfc.BuildingBlocks.Messaging.RabbitMq;

public sealed class OutboxMessage
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required string Exchange { get; init; }
    public required string RoutingKey { get; init; }
    public required string MessageType { get; init; }
    public Guid CorrelationId { get; init; }
    public Guid? CausationId { get; init; }
    public required string Payload { get; init; }
    public string? TraceParent { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public DateTimeOffset? DispatchedAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}

public sealed class InboxMessage
{
    public Guid MessageId { get; init; }
    public required string Consumer { get; init; }
    public DateTimeOffset ProcessedAt { get; init; }
}

public static class MessagingModelBuilderExtensions
{
    /// <summary>Adds outbox_messages and inbox_messages to a service's DbContext model.</summary>
    public static ModelBuilder AddMessagingTables(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OutboxMessage>(b =>
        {
            b.ToTable("outbox_messages");
            b.HasKey(x => x.Id);
            b.Property(x => x.Payload).HasColumnType("jsonb");
            b.HasIndex(x => x.OccurredAt).HasFilter("dispatched_at IS NULL").HasDatabaseName("ix_outbox_pending");
        });

        modelBuilder.Entity<InboxMessage>(b =>
        {
            b.ToTable("inbox_messages");
            b.HasKey(x => new { x.MessageId, x.Consumer });
        });

        return modelBuilder;
    }
}
