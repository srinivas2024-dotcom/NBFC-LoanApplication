using Nbfc.BuildingBlocks.Messaging;

// Integration messages shared between services. Rules: records only, additive changes only,
// a breaking change means a new type (e.g. KycVerifiedV2). The type name is the routing key.

namespace Nbfc.Contracts.Identity
{
    public sealed record UserRegistered(Guid UserId, string FullName, string Email, string Mobile, string UserType) : IIntegrationEvent;
}

namespace Nbfc.Contracts.Customers
{
    public sealed record CustomerContactUpdated(Guid CustomerId, string FullName, string Email, string Mobile) : IIntegrationEvent;

    public sealed record VerifyKyc(Guid ApplicationId, Guid CustomerId) : IIntegrationCommand;

    public sealed record KycVerified(Guid? ApplicationId, Guid CustomerId, Guid KycCaseId) : IIntegrationEvent;

    public sealed record KycRejected(Guid? ApplicationId, Guid CustomerId, Guid KycCaseId, string Reason) : IIntegrationEvent;

    public sealed record KycManualReviewRequired(Guid? ApplicationId, Guid CustomerId, Guid KycCaseId, string Reason) : IIntegrationEvent;
}

namespace Nbfc.Contracts.Loans
{
    public sealed record LoanApplicationSubmitted(
        Guid ApplicationId, string ApplicationNumber, Guid CustomerId, string ProductCode, decimal Amount) : IIntegrationEvent;

    public sealed record LoanApplicationStatusChanged(
        Guid ApplicationId, string ApplicationNumber, Guid CustomerId, string Status, string? Reason) : IIntegrationEvent;

    public sealed record SanctionIssued(
        Guid ApplicationId, string ApplicationNumber, Guid CustomerId, string SanctionNumber,
        decimal Amount, decimal InterestRate, int TenureMonths, decimal EmiAmount, decimal Apr, DateTimeOffset ExpiresAt) : IIntegrationEvent;

    public sealed record SanctionAccepted(Guid ApplicationId, Guid CustomerId, Guid SanctionId) : IIntegrationEvent;

    public sealed record RunCreditAssessment(
        Guid ApplicationId,
        string ApplicationNumber,
        Guid CustomerId,
        string ProductCode,
        decimal RequestedAmount,
        int TenureMonths,
        string RepaymentType,
        string EmploymentType,
        decimal MonthlyIncome,
        decimal MonthlyObligations,
        int? BusinessVintageMonths,
        decimal? GoldValuation,
        decimal MinRate,
        decimal MaxRate,
        decimal? MaxFoirPct,
        decimal? MaxLtvPct) : IIntegrationCommand;

    public sealed record ReleaseExposure(Guid ApplicationId, Guid CustomerId, string Reason) : IIntegrationCommand;

    public sealed record InitiateDisbursement(
        Guid ApplicationId,
        string ApplicationNumber,
        Guid CustomerId,
        string ProductCode,
        decimal SanctionedAmount,
        decimal ProcessingFee,
        decimal NetDisbursalAmount,
        decimal InterestRate,
        int TenureMonths,
        string RepaymentType) : IIntegrationCommand;

    /// <summary>
    /// The verification state of an application's required documents changed (a document was verified, rejected or
    /// re-uploaded). Credit refuses to recommend or approve until <see cref="AllRequiredVerified"/>; <see cref="AsOf"/>
    /// lets it ignore an older state that arrives late.
    /// </summary>
    public sealed record ApplicationDocumentsReviewed(
        Guid ApplicationId, bool AllRequiredVerified, int VerifiedCount, int RequiredCount, DateTimeOffset AsOf) : IIntegrationEvent;

    /// <summary>Raised by the Loans timeout scheduler into its own saga.</summary>
    public sealed record SanctionAcceptanceTimedOut(Guid ApplicationId) : IIntegrationCommand;
}

namespace Nbfc.Contracts.Credit
{
    public sealed record CreditAssessmentCompleted(
        Guid ApplicationId, Guid AssessmentId, string Outcome, string RiskGrade, decimal EligibleAmount, decimal RecommendedRate) : IIntegrationEvent;

    public sealed record CreditAssessmentFailed(Guid ApplicationId, Guid AssessmentId, string Reason) : IIntegrationEvent;

    /// <summary>Approval and exposure reservation happen in one Credit transaction, so they travel together.</summary>
    public sealed record UnderwritingApproved(
        Guid ApplicationId, Guid CustomerId, decimal ApprovedAmount, decimal InterestRate, int TenureMonths,
        string? Conditions, Guid ApprovedBy, Guid ExposureEntryId) : IIntegrationEvent;

    public sealed record UnderwritingRejected(Guid ApplicationId, Guid CustomerId, string Reason) : IIntegrationEvent;

    public sealed record ExposureReleased(Guid ApplicationId, Guid CustomerId) : IIntegrationEvent;
}

namespace Nbfc.Contracts.Disbursements
{
    public sealed record DisbursementCompleted(
        Guid ApplicationId, Guid CustomerId, Guid LoanAccountId, string LoanAccountNumber,
        decimal DisbursedAmount, string Utr, decimal InstallmentAmount, DateOnly FirstDueDate, int Installments) : IIntegrationEvent;

    public sealed record DisbursementFailed(Guid ApplicationId, Guid CustomerId, string Reason) : IIntegrationEvent;
}
