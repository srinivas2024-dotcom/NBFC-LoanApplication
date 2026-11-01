using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Infrastructure;
using Nbfc.BuildingBlocks.Messaging.RabbitMq;
using Nbfc.Contracts.Customers;
using Nbfc.Contracts.Disbursements;
using Nbfc.Contracts.Identity;
using Nbfc.Contracts.Loans;
using Nbfc.Notifications.Application;
using Nbfc.Notifications.Domain;
using Polly;
using Polly.Registry;

namespace Nbfc.Notifications.Infrastructure;

public sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options) : ServiceDbContext(options), INotificationsDbContext
{
    public DbSet<Recipient> Recipients => Set<Recipient>();
    public DbSet<NotificationTemplate> Templates => Set<NotificationTemplate>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Recipient>(e =>
        {
            e.HasKey(r => r.UserId);
            e.Ignore(r => r.FirstName);
        });

        b.Entity<NotificationTemplate>(e =>
        {
            e.ToTable("notification_templates");
            e.HasIndex(t => new { t.Code, t.Channel, t.Language, t.Version }).IsUnique();
            e.Property(t => t.Body).IsLongText();
        });

        b.Entity<Notification>(e =>
        {
            e.HasIndex(n => new { n.SourceMessageId, n.Channel, n.TemplateCode }).IsUnique();
            e.HasIndex(n => n.CreatedAt);
            e.Property(n => n.Model).IsJson();
            e.Property(n => n.LastError).IsLongText();
        });

        b.Entity<UserNotification>(e =>
        {
            e.HasIndex(n => new { n.UserId, n.IsRead, n.CreatedAt });
            e.Property(n => n.Body).IsLongText();
        });

        b.AddMessagingTables();
    }
}

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<NotificationsDbContext>
{
    public NotificationsDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<NotificationsDbContext>()
            .UseNpgsql("Host=localhost;Database=notification_db;Username=nbfc;Password=nbfc")
            .UseSnakeCaseNamingConvention()
            .Options);
}

/// <summary>SMS gateway stand-in: logs the masked number and DLT template id instead of calling an aggregator.</summary>
internal sealed partial class LoggingSmsSender(ResiliencePipelineProvider<string> pipelines, ILogger<LoggingSmsSender> logger) : ISmsSender
{
    private readonly ResiliencePipeline _pipeline = pipelines.GetPipeline("messaging-provider");

    public async Task<string> SendAsync(string mobile, string text, string? dltTemplateId, string? senderId, CancellationToken ct) =>
        await _pipeline.ExecuteAsync(async token =>
        {
            await Task.Delay(20, token);
            LogSms(senderId, Mask.Mobile(mobile), dltTemplateId, text);
            return $"SMS-{Guid.NewGuid():N}"[..20];
        }, ct);

    [LoggerMessage(LogLevel.Information, "[SMS {SenderId} → {Mobile}] (DLT {DltTemplateId}) {Text}")]
    private partial void LogSms(string? senderId, string mobile, string? dltTemplateId, string text);
}

/// <summary>SMTP sender (Mailpit locally). With no Smtp:Host configured it only logs.</summary>
internal sealed partial class SmtpEmailSender(ResiliencePipelineProvider<string> pipelines, IConfiguration configuration, ILogger<SmtpEmailSender> logger)
    : IEmailSender
{
    private readonly ResiliencePipeline _pipeline = pipelines.GetPipeline("messaging-provider");

    public async Task<string> SendAsync(string to, string subject, string body, CancellationToken ct)
    {
        var host = configuration["Smtp:Host"];
        if (string.IsNullOrEmpty(host))
        {
            LogEmail(Mask.Email(to), subject);
            return $"LOG-{Guid.NewGuid():N}"[..20];
        }

        return await _pipeline.ExecuteAsync(async token =>
        {
            using var client = new SmtpClient(host, configuration.GetValue("Smtp:Port", 1025));
            using var message = new MailMessage(configuration["Smtp:From"] ?? "no-reply@nbfc.local", to, subject, body);
            await client.SendMailAsync(message, token);
            return $"SMTP-{Guid.NewGuid():N}"[..20];
        }, ct);
    }

    [LoggerMessage(LogLevel.Information, "[EMAIL → {To}] {Subject}")]
    private partial void LogEmail(string to, string subject);
}

public static class NotificationsSeeder
{
    private const string Grievance = "Grievances: grievance@nbfc.local";

    public static async Task SeedAsync(IServiceProvider sp)
    {
        var db = sp.GetRequiredService<NotificationsDbContext>();
        if (await db.Templates.AnyAsync()) return;

        void All(string code, string title, string sms, string email, string dlt)
        {
            db.Templates.Add(NotificationTemplate.Create(code, Channel.Sms, null, sms + " -NBFC", dlt));
            db.Templates.Add(NotificationTemplate.Create(code, Channel.Email, title, $"Dear {{{{name}}}},\n\n{email}\n\n{Grievance}\nNBFC Loans"));
            db.Templates.Add(NotificationTemplate.Create(code, Channel.InApp, title, email));
        }

        All("WELCOME", "Welcome to NBFC Loans",
            "Welcome {{name}}! Your NBFC Loans account is ready.",
            "Your account is ready. Complete your profile and KYC to apply for a loan.", "1107160000000000001");
        All("APPLICATION_RECEIVED", "Application {{applicationNumber}} received",
            "We have received loan application {{applicationNumber}}. KYC verification has started.",
            "We have received your loan application {{applicationNumber}} and started KYC verification.", "1107160000000000002");
        All("KYC_REVIEW", "KYC under review",
            "KYC for application {{applicationNumber}} needs a quick manual review. We will update you shortly.",
            "Your KYC for application {{applicationNumber}} is being reviewed by our team.", "1107160000000000003");
        All("UNDER_REVIEW", "Application {{applicationNumber}} under review",
            "Application {{applicationNumber}} has passed initial checks and is with our credit team.",
            "Your application {{applicationNumber}} has passed KYC and credit checks and is now with our credit team.", "1107160000000000004");
        All("SANCTION_ISSUED", "Loan sanctioned – {{sanctionNumber}}",
            "Loan of Rs {{amount}} sanctioned at {{rate}}% p.a. (APR {{apr}}%), EMI Rs {{emi}}. Accept by {{expiresOn}} in the app.",
            "Your loan {{applicationNumber}} is sanctioned: ₹{{amount}} for {{tenure}} months at {{rate}}% p.a. EMI ₹{{emi}}, APR {{apr}}%. "
            + "Please review the Key Fact Statement and accept by {{expiresOn}}.", "1107160000000000005");
        All("SANCTION_ACCEPTED", "Sanction accepted",
            "Thank you. Disbursement for {{applicationNumber}} is in progress.",
            "Thank you for accepting the sanction for {{applicationNumber}}. Disbursement to your bank account is in progress.", "1107160000000000006");
        All("LOAN_DISBURSED", "Loan disbursed – {{loanAccountNumber}}",
            "Rs {{amount}} credited (UTR {{utr}}). Loan a/c {{loanAccountNumber}}. First EMI Rs {{emi}} on {{firstDueDate}}.",
            "₹{{amount}} has been credited to your bank account (UTR {{utr}}). Loan account {{loanAccountNumber}}; first EMI of ₹{{emi}} is due on {{firstDueDate}}.",
            "1107160000000000007");
        All("APPLICATION_REJECTED", "Update on application {{applicationNumber}}",
            "We are unable to approve application {{applicationNumber}} at this time.",
            "We are unable to approve your application {{applicationNumber}} at this time. Reason: {{reason}}", "1107160000000000008");
        All("APPLICATION_CANCELLED", "Application {{applicationNumber}} cancelled",
            "Application {{applicationNumber}} has been cancelled.",
            "Your application {{applicationNumber}} has been cancelled. {{reason}}", "1107160000000000009");

        await db.SaveChangesAsync();
    }
}

public static class DependencyInjection
{
    public static IServiceCollection AddNotificationsInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddServiceDbContext<NotificationsDbContext>(configuration);
        services.AddScoped<INotificationsDbContext>(sp => sp.GetRequiredService<NotificationsDbContext>());
        services.AddProviderResilience("messaging-provider");
        services.AddScoped<ISmsSender, LoggingSmsSender>();
        services.AddScoped<IEmailSender, SmtpEmailSender>();

        services.AddRabbitMqMessaging<NotificationsDbContext>(configuration, m => m
            .Handle<UserRegistered, NotificationHandlers>()
            .Handle<CustomerContactUpdated, NotificationHandlers>()
            .Handle<LoanApplicationStatusChanged, NotificationHandlers>()
            .Handle<SanctionIssued, NotificationHandlers>()
            .Handle<DisbursementCompleted, NotificationHandlers>());
        return services;
    }
}
