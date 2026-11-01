using Nbfc.BuildingBlocks.Domain;

namespace Nbfc.Credit.Domain;

public enum ExposureEntryType { Reserve, Release, Utilise }

/// <summary>
/// A customer's total lending exposure. Approval reserves headroom; disbursement turns the reservation into
/// utilisation; compensation releases it. Each entry is unique per (application, type), so redelivered
/// commands can never double-reserve or double-release.
/// </summary>
public sealed class CustomerExposure
{
    public const decimal DefaultLimit = 5_000_000m;

    private CustomerExposure() { }

    public Guid CustomerId { get; private set; }
    public decimal ExposureLimit { get; private set; }
    public decimal ReservedAmount { get; private set; }
    public decimal UtilisedAmount { get; private set; }

    public decimal Available => ExposureLimit - ReservedAmount - UtilisedAmount;

    public static CustomerExposure Open(Guid customerId) => new() { CustomerId = customerId, ExposureLimit = DefaultLimit };

    public ExposureEntry Reserve(Guid applicationId, decimal amount, DateTimeOffset now)
    {
        if (amount > Available)
            throw new DomainException("exposure.limit", $"Approval exceeds the customer's available exposure of ₹{Available:N0}.");
        ReservedAmount += amount;
        return ExposureEntry.Create(CustomerId, applicationId, ExposureEntryType.Reserve, amount, now);
    }

    public ExposureEntry Release(Guid applicationId, decimal amount, DateTimeOffset now)
    {
        ReservedAmount = Math.Max(0, ReservedAmount - amount);
        return ExposureEntry.Create(CustomerId, applicationId, ExposureEntryType.Release, amount, now);
    }

    public ExposureEntry Utilise(Guid applicationId, decimal amount, DateTimeOffset now)
    {
        ReservedAmount = Math.Max(0, ReservedAmount - amount);
        UtilisedAmount += amount;
        return ExposureEntry.Create(CustomerId, applicationId, ExposureEntryType.Utilise, amount, now);
    }
}

public sealed class ExposureEntry : Entity
{
    private ExposureEntry() { }

    public Guid CustomerId { get; private set; }
    public Guid ApplicationId { get; private set; }
    public ExposureEntryType EntryType { get; private set; }
    public decimal Amount { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    internal static ExposureEntry Create(Guid customerId, Guid applicationId, ExposureEntryType type, decimal amount, DateTimeOffset now) =>
        new() { CustomerId = customerId, ApplicationId = applicationId, EntryType = type, Amount = amount, CreatedAt = now };
}
