namespace Nbfc.Credit.Domain;

/// <summary>
/// Local copy of an application's document verification state, built from Loans' ApplicationDocumentsReviewed
/// events. Recommendation and approval wait until every required document is verified.
/// </summary>
public sealed class ApplicationDocumentCheck
{
    private ApplicationDocumentCheck() { }

    public Guid ApplicationId { get; private set; }
    public bool AllRequiredVerified { get; private set; }
    public int VerifiedCount { get; private set; }
    public int RequiredCount { get; private set; }
    public DateTimeOffset AsOf { get; private set; }

    public static ApplicationDocumentCheck Create(Guid applicationId) => new() { ApplicationId = applicationId, AsOf = DateTimeOffset.MinValue };

    /// <summary>Applies a newer state; an older one delivered late is ignored.</summary>
    public void Apply(bool allVerified, int verified, int required, DateTimeOffset asOf)
    {
        if (asOf <= AsOf) return;
        AllRequiredVerified = allVerified;
        VerifiedCount = verified;
        RequiredCount = required;
        AsOf = asOf;
    }
}
