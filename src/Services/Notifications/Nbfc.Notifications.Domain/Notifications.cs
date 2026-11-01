using System.Text.RegularExpressions;
using Nbfc.BuildingBlocks.Domain;

namespace Nbfc.Notifications.Domain;

public enum Channel { Sms, Email, InApp }
public enum DeliveryStatus { Pending, Sent, Failed, Skipped }

/// <summary>Local copy of contact details, maintained from Identity/Customers events so sends never call another service.</summary>
public sealed class Recipient
{
    private Recipient() { }

    public Guid UserId { get; private set; }
    public string FullName { get; private set; } = "";
    public string Email { get; private set; } = "";
    public string Mobile { get; private set; } = "";
    public string PreferredLanguage { get; private set; } = "en";
    public bool SmsOptIn { get; private set; } = true;
    public bool EmailOptIn { get; private set; } = true;
    public DateTimeOffset UpdatedAt { get; private set; }

    public static Recipient Create(Guid userId, string name, string email, string mobile, DateTimeOffset now) =>
        new() { UserId = userId, FullName = name, Email = email, Mobile = mobile, UpdatedAt = now };

    public void Update(string name, string email, string mobile, DateTimeOffset now)
    {
        FullName = name;
        Email = email;
        Mobile = mobile;
        UpdatedAt = now;
    }

    public string FirstName => FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? FullName;
}

public sealed partial class NotificationTemplate : Entity
{
    private NotificationTemplate() { }

    public string Code { get; private set; } = "";
    public Channel Channel { get; private set; }
    public string Language { get; private set; } = "en";
    public string? Subject { get; private set; }
    public string Body { get; private set; } = "";

    /// <summary>TRAI DLT registered template id (SMS only).</summary>
    public string? DltTemplateId { get; private set; }
    public string? SenderId { get; private set; }
    public int Version { get; private set; } = 1;
    public bool IsActive { get; private set; } = true;

    public static NotificationTemplate Create(string code, Channel channel, string? subject, string body, string? dltTemplateId = null) =>
        new() { Code = code, Channel = channel, Subject = subject, Body = body, DltTemplateId = dltTemplateId, SenderId = channel == Channel.Sms ? "NBFCLN" : null };

    public (string? Subject, string Body) Render(IReadOnlyDictionary<string, string> model) =>
        (Subject is null ? null : Fill(Subject, model), Fill(Body, model));

    private static string Fill(string text, IReadOnlyDictionary<string, string> model) =>
        Placeholder().Replace(text, m => model.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);

    [GeneratedRegex(@"\{\{(\w+)\}\}")]
    private static partial Regex Placeholder();
}

public sealed class Notification : Entity
{
    private Notification() { }

    public Guid UserId { get; private set; }
    public Channel Channel { get; private set; }
    public string TemplateCode { get; private set; } = "";
    public string RecipientAddressMasked { get; private set; } = "";
    public string Model { get; private set; } = "{}";
    public DeliveryStatus Status { get; private set; } = DeliveryStatus.Pending;
    public string? Provider { get; private set; }
    public string? ProviderMessageId { get; private set; }
    public int Attempts { get; private set; }
    public string? LastError { get; private set; }
    public Guid SourceMessageId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }

    public static Notification Create(Guid userId, Channel channel, string templateCode, string addressMasked, string modelJson,
        Guid sourceMessageId, DateTimeOffset now) => new()
    {
        UserId = userId,
        Channel = channel,
        TemplateCode = templateCode,
        RecipientAddressMasked = addressMasked,
        Model = modelJson,
        SourceMessageId = sourceMessageId,
        CreatedAt = now,
    };

    public void MarkSent(string provider, string providerMessageId, DateTimeOffset now)
    {
        Attempts++;
        Status = DeliveryStatus.Sent;
        Provider = provider;
        ProviderMessageId = providerMessageId;
        SentAt = now;
    }

    public void MarkFailed(string error)
    {
        Attempts++;
        Status = DeliveryStatus.Failed;
        LastError = error.Length > 1000 ? error[..1000] : error;
    }

    public void MarkSkipped(string reason)
    {
        Status = DeliveryStatus.Skipped;
        LastError = reason;
    }
}

public sealed class UserNotification : Entity
{
    private UserNotification() { }

    public Guid UserId { get; private set; }
    public string Title { get; private set; } = "";
    public string Body { get; private set; } = "";
    public string? Link { get; private set; }
    public bool IsRead { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? ReadAt { get; private set; }

    public static UserNotification Create(Guid userId, string title, string body, string? link, DateTimeOffset now) =>
        new() { UserId = userId, Title = title, Body = body, Link = link, CreatedAt = now };

    public void MarkRead(DateTimeOffset now)
    {
        if (IsRead) return;
        IsRead = true;
        ReadAt = now;
    }
}
