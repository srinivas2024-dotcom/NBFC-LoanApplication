using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Domain;

namespace Nbfc.BuildingBlocks.Infrastructure;

/// <summary>Conventions shared by every service database (see docs/03-database-schema.md §1).</summary>
public abstract class ServiceDbContext(DbContextOptions options) : DbContext(options)
{
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(40);
        configurationBuilder.Properties<string>().HaveMaxLength(500);
        configurationBuilder.Conventions.Add(_ => new ClientGeneratedGuidKeyConvention());
    }
}

/// <summary>
/// Guid keys are assigned in code (Guid.CreateVersion7), never by the database. Without this, EF treats them as
/// store-generated, so a new child added to an already-tracked aggregate (an address, a KYC check, a schedule) has a
/// "set" key, is assumed to exist, and is UPDATEd instead of INSERTed — failing as a bogus concurrency conflict.
/// </summary>
internal sealed class ClientGeneratedGuidKeyConvention : IModelFinalizingConvention
{
    public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
    {
        foreach (var entityType in modelBuilder.Metadata.GetEntityTypes())
        {
            if (entityType.FindPrimaryKey() is { Properties: [{ ClrType: var type } property] } && type == typeof(Guid))
                property.Builder.ValueGenerated(ValueGenerated.Never);
        }
    }
}

public static class ModelBuilderExtensions
{
    /// <summary>Optimistic concurrency on PostgreSQL's xmin system column (no extra column is created).</summary>
    public static EntityTypeBuilder<T> UseXminConcurrency<T>(this EntityTypeBuilder<T> builder) where T : class
    {
        builder.Property<uint>("Version").IsRowVersion();
        return builder;
    }

    public static PropertyBuilder<decimal> IsRate(this PropertyBuilder<decimal> property) => property.HasPrecision(7, 4);
    public static PropertyBuilder<decimal?> IsRate(this PropertyBuilder<decimal?> property) => property.HasPrecision(7, 4);
    public static PropertyBuilder<decimal> IsWeight(this PropertyBuilder<decimal> property) => property.HasPrecision(10, 3);
    public static PropertyBuilder<T> IsLongText<T>(this PropertyBuilder<T> property) => property.HasMaxLength(4000);
    public static PropertyBuilder<T> IsJson<T>(this PropertyBuilder<T> property) => property.HasColumnType("jsonb");
}

internal sealed class AuditingInterceptor(IServiceProvider services, TimeProvider clock) : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } db)
        {
            var user = services.GetService<ICurrentUser>();
            var actor = user is { IsAuthenticated: true } ? user.UserId.ToString() : "system";
            var now = clock.GetUtcNow();
            foreach (var entry in db.ChangeTracker.Entries<IAuditable>())
            {
                if (entry.State == EntityState.Added)
                {
                    entry.Entity.CreatedAt = now;
                    entry.Entity.CreatedBy = actor;
                }
                else if (entry.State == EntityState.Modified)
                {
                    entry.Entity.UpdatedAt = now;
                    entry.Entity.UpdatedBy = actor;
                }
            }
        }

        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}

internal sealed class BusinessNumberGenerator<TDbContext>(TDbContext db, TimeProvider clock) : IBusinessNumberGenerator
    where TDbContext : DbContext
{
    public async Task<string> NextAsync(string prefix, string sequenceName, CancellationToken ct)
    {
        // Sequence names are compile-time constants from our own code, never user input.
#pragma warning disable EF1002
        var next = await db.Database.SqlQueryRaw<long>($"SELECT nextval('{sequenceName}') AS \"Value\"").SingleAsync(ct);
#pragma warning restore EF1002
        return $"{prefix}-{clock.GetUtcNow().Year}-{next:D6}";
    }
}

public static class PersistenceServiceCollectionExtensions
{
    public static IServiceCollection AddServiceDbContext<TDbContext>(this IServiceCollection services, IConfiguration configuration)
        where TDbContext : DbContext
    {
        var connectionString = configuration.GetConnectionString("Database")
                               ?? throw new InvalidOperationException("ConnectionStrings:Database is not configured.");

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<AuditingInterceptor>();
        services.AddDbContext<TDbContext>((sp, options) => options
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(sp.GetRequiredService<AuditingInterceptor>()));

        services.AddScoped<IBusinessNumberGenerator, BusinessNumberGenerator<TDbContext>>();
        services.AddHealthChecks().AddDbContextCheck<TDbContext>("database", tags: ["ready"]);
        return services;
    }

    public static IServiceCollection AddPiiProtection(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IPiiProtector>(_ => new AesGcmPiiProtector(
            configuration["Pii:EncryptionKey"] ?? throw new InvalidOperationException("Pii:EncryptionKey is not configured."),
            configuration["Pii:HashKey"] ?? throw new InvalidOperationException("Pii:HashKey is not configured.")));
        return services;
    }
}
