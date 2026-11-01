using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Nbfc.BuildingBlocks.Messaging;
using Nbfc.Contracts.Loans;
using Nbfc.Loans.Application;
using Nbfc.Loans.Application.Products;
using Nbfc.Loans.Domain;
using Nbfc.Loans.Infrastructure.Persistence;

namespace Nbfc.Loans.Infrastructure;

/// <summary>Typed client for Customers' internal API (service token + Polly standard resilience pipeline).</summary>
internal sealed class CustomerDirectoryClient(HttpClient http) : ICustomerDirectory
{
    public async Task<CustomerSummary?> GetSummaryAsync(Guid customerId, CancellationToken ct)
    {
        using var response = await http.GetAsync($"internal/v1/customers/{customerId}/summary", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<CustomerSummary>(ct);
    }
}

/// <summary>
/// Fires due saga timeouts (e.g. sanction not accepted within 30 days) by sending a command to this
/// service's own queue through the outbox, so the saga handles it like any other message.
/// </summary>
internal sealed partial class SagaTimeoutScheduler(IServiceScopeFactory scopes, TimeProvider clock, ILogger<SagaTimeoutScheduler> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        do
        {
            try
            {
                await FireDueAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogFailed(ex);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task FireDueAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LoansDbContext>();
        var bus = scope.ServiceProvider.GetRequiredService<IMessagePublisher>();
        var now = clock.GetUtcNow();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var due = await db.SagaTimeouts
            .FromSql($"SELECT * FROM saga_timeouts WHERE due_at <= {now} AND fired_at IS NULL AND cancelled_at IS NULL ORDER BY due_at LIMIT 20 FOR UPDATE SKIP LOCKED")
            .ToListAsync(ct);

        foreach (var timeout in due)
        {
            timeout.Fire(now);
            if (timeout.TimeoutType == TimeoutType.SanctionAcceptance)
                bus.Publish(new SanctionAcceptanceTimedOut(timeout.CorrelationId), timeout.CorrelationId);
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    [LoggerMessage(LogLevel.Warning, "Saga timeout scheduler run failed")]
    private partial void LogFailed(Exception ex);
}

public static class LoansSeeder
{
    public static async Task SeedAsync(IServiceProvider sp)
    {
        var db = sp.GetRequiredService<LoansDbContext>();
        if (await db.Products.AnyAsync()) return;
        db.Products.AddRange(ProductService.Defaults());
        await db.SaveChangesAsync();
    }
}
