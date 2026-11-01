using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Nbfc.BuildingBlocks.Messaging.RabbitMq;

public sealed class MessagingBuilder(IServiceCollection services, HandlerRegistry registry)
{
    public MessagingBuilder Handle<TMessage, THandler>()
        where TMessage : class
        where THandler : class, IMessageHandler<TMessage>
    {
        services.TryAddScoped<THandler>();
        registry.Add<TMessage, THandler>();
        return this;
    }
}

public static class MessagingServiceCollectionExtensions
{
    public const string ActivitySourceName = "Nbfc.Messaging";

    /// <summary>
    /// Registers the outbox publisher, outbox dispatcher and (if any handlers are registered) the queue consumer
    /// for a service whose DbContext includes <see cref="MessagingModelBuilderExtensions.AddMessagingTables"/>.
    /// </summary>
    public static IServiceCollection AddRabbitMqMessaging<TDbContext>(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<MessagingBuilder>? configure = null) where TDbContext : DbContext
    {
        services.AddOptions<RabbitMqOptions>().Bind(configuration.GetSection("RabbitMq"));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<RabbitMqConnection>();
        services.TryAddScoped<MessageContextAccessor>();
        services.AddScoped<IMessagePublisher, OutboxPublisher<TDbContext>>();

        var registry = new HandlerRegistry();
        configure?.Invoke(new MessagingBuilder(services, registry));
        services.AddSingleton(registry);

        services.AddHostedService<OutboxDispatcher<TDbContext>>();
        if (registry.HasHandlers) services.AddHostedService<MessageConsumerHost<TDbContext>>();

        services.AddHealthChecks().AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: ["ready"]);
        return services;
    }
}
