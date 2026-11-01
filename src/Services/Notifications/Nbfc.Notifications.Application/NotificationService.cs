using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Domain;
using Nbfc.BuildingBlocks.Messaging;
using Nbfc.Contracts.Customers;
using Nbfc.Contracts.Disbursements;
using Nbfc.Contracts.Identity;
using Nbfc.Contracts.Loans;
using Nbfc.Notifications.Domain;

namespace Nbfc.Notifications.Application;

public interface INotificationsDbContext
{
    DbSet<Recipient> Recipients { get; }
    DbSet<NotificationTemplate> Templates { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<UserNotification> UserNotifications { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

public interface ISmsSender
{
    /// <returns>Provider message id.</returns>
    Task<string> SendAsync(string mobile, string text, string? dltTemplateId, string? senderId, CancellationToken ct);
}

public interface IEmailSender
{
    Task<string> SendAsync(string to, string subject, string body, CancellationToken ct);
}

public sealed record UserNotificationDto(Guid Id, string Title, string Body, string? Link, bool IsRead, DateTimeOffset CreatedAt);

public sealed record DeliveryLogDto(Guid Id, Guid UserId, string Channel, string TemplateCode, string Recipient, string Status,
    string? Provider, string? LastError, DateTimeOffset CreatedAt, DateTimeOffset? SentAt);

/// <summary>
/// Renders a template for every active channel and delivers it. Delivery failures are recorded, never thrown:
/// a notification problem must not hold up the loan workflow (choreography, not orchestration).
/// </summary>
public sealed partial class NotificationDispatcher(
    INotificationsDbContext db, ISmsSender sms, IEmailSender email, TimeProvider clock, ILogger<NotificationDispatcher> logger)
{
    public async Task SendAsync(Guid userId, string templateCode, Dictionary<string, string> model, string? link, Guid sourceMessageId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var recipient = await db.Recipients.SingleOrDefaultAsync(r => r.UserId == userId, ct);
        if (recipient is not null) model.TryAdd("name", recipient.FirstName);
        model.TryAdd("name", "Customer");

        var templates = await db.Templates.Where(t => t.Code == templateCode && t.IsActive && t.Language == "en").ToListAsync(ct);
        foreach (var template in templates)
        {
            var (subject, body) = template.Render(model);
            if (template.Channel == Channel.InApp)
            {
                db.UserNotifications.Add(UserNotification.Create(userId, subject ?? templateCode, body, link, now));
                continue;
            }

            var address = template.Channel == Channel.Sms ? recipient?.Mobile : recipient?.Email;
            var notification = Notification.Create(userId, template.Channel, templateCode,
                address is null ? "" : template.Channel == Channel.Sms ? Mask.Mobile(address) : Mask.Email(address),
                JsonSerializer.Serialize(model), sourceMessageId, now);
            db.Notifications.Add(notification);

            if (address is null || (template.Channel == Channel.Sms ? !recipient!.SmsOptIn : !recipient!.EmailOptIn))
            {
                notification.MarkSkipped(address is null ? "No contact details on file" : "Recipient opted out");
                continue;
            }

            try
            {
                var id = template.Channel == Channel.Sms
                    ? await sms.SendAsync(address, body, template.DltTemplateId, template.SenderId, ct)
                    : await email.SendAsync(address, subject ?? templateCode, body, ct);
                notification.MarkSent(template.Channel == Channel.Sms ? "sms-gateway" : "smtp", id, clock.GetUtcNow());
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                notification.MarkFailed(ex.Message);
                LogDeliveryFailed(ex, template.Channel.ToString(), templateCode);
            }
        }
    }

    [LoggerMessage(LogLevel.Warning, "{Channel} delivery of {TemplateCode} failed")]
    private partial void LogDeliveryFailed(Exception ex, string channel, string templateCode);
}

public sealed class NotificationHandlers(INotificationsDbContext db, NotificationDispatcher dispatcher, TimeProvider clock) :
    IMessageHandler<UserRegistered>,
    IMessageHandler<CustomerContactUpdated>,
    IMessageHandler<LoanApplicationStatusChanged>,
    IMessageHandler<SanctionIssued>,
    IMessageHandler<DisbursementCompleted>
{
    private static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");

    public async Task HandleAsync(UserRegistered m, MessageContext context, CancellationToken ct)
    {
        await UpsertRecipientAsync(m.UserId, m.FullName, m.Email, m.Mobile, ct);
        await db.SaveChangesAsync(ct);
        if (m.UserType == "Customer") await dispatcher.SendAsync(m.UserId, "WELCOME", [], "/", context.MessageId, ct);
    }

    public async Task HandleAsync(CustomerContactUpdated m, MessageContext context, CancellationToken ct) =>
        await UpsertRecipientAsync(m.CustomerId, m.FullName, m.Email, m.Mobile, ct);

    public Task HandleAsync(LoanApplicationStatusChanged m, MessageContext context, CancellationToken ct)
    {
        // Sanction and disbursement have richer dedicated events; other intermediate states stay in-app silent.
        var template = m.Status switch
        {
            "KycPending" => "APPLICATION_RECEIVED",
            "KycManualReview" => "KYC_REVIEW",
            "UnderReview" => "UNDER_REVIEW",
            "DisbursementPending" => "SANCTION_ACCEPTED",
            "Rejected" => "APPLICATION_REJECTED",
            "Cancelled" => "APPLICATION_CANCELLED",
            _ => null,
        };
        if (template is null) return Task.CompletedTask;

        return dispatcher.SendAsync(m.CustomerId, template, new()
        {
            ["applicationNumber"] = m.ApplicationNumber,
            ["reason"] = m.Reason ?? "",
        }, $"/applications/{m.ApplicationId}", context.MessageId, ct);
    }

    public Task HandleAsync(SanctionIssued m, MessageContext context, CancellationToken ct) =>
        dispatcher.SendAsync(m.CustomerId, "SANCTION_ISSUED", new()
        {
            ["applicationNumber"] = m.ApplicationNumber,
            ["sanctionNumber"] = m.SanctionNumber,
            ["amount"] = m.Amount.ToString("N0", India),
            ["rate"] = m.InterestRate.ToString("0.##", India),
            ["tenure"] = m.TenureMonths.ToString(India),
            ["emi"] = m.EmiAmount.ToString("N2", India),
            ["apr"] = m.Apr.ToString("0.##", India),
            ["expiresOn"] = m.ExpiresAt.ToString("dd MMM yyyy", India),
        }, $"/applications/{m.ApplicationId}", context.MessageId, ct);

    public Task HandleAsync(DisbursementCompleted m, MessageContext context, CancellationToken ct) =>
        dispatcher.SendAsync(m.CustomerId, "LOAN_DISBURSED", new()
        {
            ["amount"] = m.DisbursedAmount.ToString("N2", India),
            ["utr"] = m.Utr,
            ["loanAccountNumber"] = m.LoanAccountNumber,
            ["emi"] = m.InstallmentAmount.ToString("N2", India),
            ["firstDueDate"] = m.FirstDueDate.ToString("dd MMM yyyy", India),
        }, $"/loans/{m.LoanAccountId}", context.MessageId, ct);

    private async Task UpsertRecipientAsync(Guid userId, string name, string email, string mobile, CancellationToken ct)
    {
        var r = await db.Recipients.SingleOrDefaultAsync(x => x.UserId == userId, ct);
        if (r is null) db.Recipients.Add(Recipient.Create(userId, name, email, mobile, clock.GetUtcNow()));
        else r.Update(name, email, mobile, clock.GetUtcNow());
    }
}

public sealed class InboxService(INotificationsDbContext db, TimeProvider clock)
{
    public async Task<PagedResult<UserNotificationDto>> MineAsync(Guid userId, bool unreadOnly, int page, int pageSize, CancellationToken ct)
    {
        var q = db.UserNotifications.AsNoTracking().Where(n => n.UserId == userId);
        if (unreadOnly) q = q.Where(n => !n.IsRead);
        var paged = await q.OrderByDescending(n => n.CreatedAt).ToPagedAsync(page, pageSize, ct);
        return new PagedResult<UserNotificationDto>(
            paged.Items.Select(n => new UserNotificationDto(n.Id, n.Title, n.Body, n.Link, n.IsRead, n.CreatedAt)).ToList(),
            paged.Page, paged.PageSize, paged.TotalCount);
    }

    public Task<int> UnreadCountAsync(Guid userId, CancellationToken ct) =>
        db.UserNotifications.CountAsync(n => n.UserId == userId && !n.IsRead, ct);

    public async Task<Result> MarkReadAsync(Guid userId, Guid? id, CancellationToken ct)
    {
        var items = await db.UserNotifications.Where(n => n.UserId == userId && !n.IsRead && (id == null || n.Id == id)).ToListAsync(ct);
        if (id is not null && items.Count == 0 && !await db.UserNotifications.AnyAsync(n => n.Id == id && n.UserId == userId, ct))
            return Error.NotFound("Notification");
        foreach (var n in items) n.MarkRead(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<PagedResult<DeliveryLogDto>> DeliveryLogAsync(string? status, int page, int pageSize, CancellationToken ct)
    {
        var q = db.Notifications.AsNoTracking();
        if (Enum.TryParse<DeliveryStatus>(status, true, out var s)) q = q.Where(n => n.Status == s);
        var paged = await q.OrderByDescending(n => n.CreatedAt).ToPagedAsync(page, pageSize, ct);
        return new PagedResult<DeliveryLogDto>(paged.Items.Select(n => new DeliveryLogDto(n.Id, n.UserId, n.Channel.ToString(), n.TemplateCode,
            n.RecipientAddressMasked, n.Status.ToString(), n.Provider, n.LastError, n.CreatedAt, n.SentAt)).ToList(), paged.Page, paged.PageSize, paged.TotalCount);
    }
}

public static class DependencyInjection
{
    public static IServiceCollection AddNotificationsApplication(this IServiceCollection services)
    {
        services.AddScoped<NotificationDispatcher>();
        services.AddScoped<NotificationHandlers>();
        services.AddScoped<InboxService>();
        return services;
    }
}
