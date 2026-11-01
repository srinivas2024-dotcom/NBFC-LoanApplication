using Microsoft.EntityFrameworkCore;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Domain;
using Nbfc.BuildingBlocks.Messaging;
using Nbfc.Contracts.Customers;
using Nbfc.Customers.Application.Profiles;
using Nbfc.Customers.Domain;

namespace Nbfc.Customers.Application.Kyc;

public sealed record KycCheckDto(string CheckType, string Status, string Provider, string ProviderReference, decimal? Score, string? Detail, DateTimeOffset CheckedAt);

public sealed record KycCaseDto(
    Guid Id, Guid CustomerId, string CustomerNumber, string CustomerName, Guid? LoanApplicationId, string Status, string TriggeredBy,
    DateTimeOffset StartedAt, DateTimeOffset? CompletedAt, Guid? ReviewedBy, string? DecisionReason, IReadOnlyList<KycCheckDto> Checks);

public sealed class KycService(ICustomersDbContext db, IKycProvider provider, IPiiProtector pii, IMessagePublisher publisher, TimeProvider clock)
{
    /// <summary>
    /// Runs automated KYC for a customer. Re-uses a still-valid verification; otherwise checks PAN, Aadhaar,
    /// CKYC, name match and age, and publishes KycVerified / KycRejected / KycManualReviewRequired.
    /// </summary>
    public async Task<KycCaseStatus> VerifyAsync(Guid customerId, Guid? applicationId, KycTrigger trigger, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var customer = await db.Customers.SingleOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null || !customer.KycDetailsSubmitted || customer.DateOfBirth is null)
        {
            var reason = customer is null ? "Customer profile not found." : "KYC details or date of birth not submitted.";
            publisher.Publish(new KycRejected(applicationId, customerId, Guid.Empty, reason), applicationId ?? customerId);
            await db.SaveChangesAsync(ct);
            return KycCaseStatus.Rejected;
        }

        if (customer.IsKycValid(now))
        {
            var lastCase = await db.KycCases.Where(k => k.CustomerId == customerId && k.Status == KycCaseStatus.Verified)
                .OrderByDescending(k => k.CompletedAt).Select(k => k.Id).FirstOrDefaultAsync(ct);
            publisher.Publish(new KycVerified(applicationId, customerId, lastCase), applicationId ?? customerId);
            await db.SaveChangesAsync(ct);
            return KycCaseStatus.Verified;
        }

        var open = await db.KycCases.FirstOrDefaultAsync(k => k.CustomerId == customerId && k.Status == KycCaseStatus.ManualReview, ct);
        if (open is not null)
        {
            publisher.Publish(new KycManualReviewRequired(applicationId, customerId, open.Id, open.DecisionReason ?? "Pending manual review"),
                applicationId ?? customerId);
            await db.SaveChangesAsync(ct);
            return KycCaseStatus.ManualReview;
        }

        var kycCase = KycCase.Start(customerId, applicationId, trigger, now);
        db.KycCases.Add(kycCase);

        var pan = pii.Decrypt(customer.PanEncrypted!);
        var panResult = await Safe(() => provider.VerifyPanAsync(pan, customer.FullName, customer.DateOfBirth.Value, ct));
        kycCase.Record(KycCheckType.Pan, panResult, now);
        kycCase.Record(KycCheckType.NameMatch, panResult.Score switch
        {
            null => new CheckOutcome(CheckStatus.Inconclusive, panResult.Provider, panResult.Reference, null, "Name on PAN unavailable"),
            >= 0.85m => new CheckOutcome(CheckStatus.Passed, panResult.Provider, panResult.Reference, panResult.Score, "Name matches PAN"),
            >= 0.6m => new CheckOutcome(CheckStatus.Inconclusive, panResult.Provider, panResult.Reference, panResult.Score, "Partial name match with PAN"),
            _ => new CheckOutcome(CheckStatus.Failed, panResult.Provider, panResult.Reference, panResult.Score, "Name does not match PAN"),
        }, now);
        kycCase.Record(KycCheckType.Aadhaar, await Safe(() => provider.VerifyAadhaarAsync(customer.AadhaarVaultRef!, customer.FullName, ct)), now);

        var ckyc = await Safe(() => provider.SearchCkycAsync(pan, ct));
        kycCase.Record(KycCheckType.Ckyc, ckyc, now);
        kycCase.Record(KycCheckType.AgeCheck, AgeCheck(customer.DateOfBirth.Value, DateOnly.FromDateTime(now.UtcDateTime)), now);
        kycCase.Conclude(now);

        Apply(customer, kycCase, ckyc.Status == CheckStatus.Passed ? ckyc.Reference : null, now);
        await db.SaveChangesAsync(ct);
        return kycCase.Status;
    }

    public async Task<PagedResult<KycCaseDto>> ListCasesAsync(string? status, int page, int pageSize, CancellationToken ct)
    {
        var q = db.KycCases.AsNoTracking().Include(k => k.Checks).AsQueryable();
        if (Enum.TryParse<KycCaseStatus>(status, true, out var s)) q = q.Where(k => k.Status == s);
        var paged = await q.OrderBy(k => k.StartedAt).ToPagedAsync(page, pageSize, ct);

        var ids = paged.Items.Select(k => k.CustomerId).Distinct().ToList();
        var names = await db.Customers.AsNoTracking().Where(c => ids.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => (c.CustomerNumber, c.FullName), ct);
        return new PagedResult<KycCaseDto>(paged.Items.Select(k => ToDto(k, names.GetValueOrDefault(k.CustomerId))).ToList(),
            paged.Page, paged.PageSize, paged.TotalCount);
    }

    public async Task<Result<KycCaseDto>> GetCaseAsync(Guid caseId, CancellationToken ct)
    {
        var k = await db.KycCases.AsNoTracking().Include(x => x.Checks).SingleOrDefaultAsync(x => x.Id == caseId, ct);
        if (k is null) return Error.NotFound("KYC case");
        var c = await db.Customers.AsNoTracking().SingleAsync(x => x.Id == k.CustomerId, ct);
        return ToDto(k, (c.CustomerNumber, c.FullName));
    }

    /// <summary>
    /// The customer's own latest KYC case (the one for this application if there is one). A still-valid earlier
    /// verification is reused for new applications, so that case is returned when no newer one exists.
    /// </summary>
    public async Task<Result<KycCaseDto>> LatestForCustomerAsync(Guid customerId, Guid? applicationId, CancellationToken ct)
    {
        var cases = db.KycCases.AsNoTracking().Include(x => x.Checks).Where(x => x.CustomerId == customerId);
        var k = (applicationId is { } appId ? await cases.Where(x => x.LoanApplicationId == appId).OrderByDescending(x => x.StartedAt).FirstOrDefaultAsync(ct) : null)
                ?? await cases.OrderByDescending(x => x.StartedAt).FirstOrDefaultAsync(ct);
        if (k is null) return Error.NotFound("KYC case");
        var c = await db.Customers.AsNoTracking().SingleAsync(x => x.Id == customerId, ct);
        return ToDto(k, (c.CustomerNumber, c.FullName));
    }

    /// <summary>Loan Officer decision on a case the automated checks could not settle.</summary>
    public async Task<Result<KycCaseDto>> DecideAsync(Guid caseId, bool approve, string reason, Guid officerId, CancellationToken ct)
    {
        var k = await db.KycCases.Include(x => x.Checks).SingleOrDefaultAsync(x => x.Id == caseId, ct);
        if (k is null) return Error.NotFound("KYC case");
        var customer = await db.Customers.SingleAsync(c => c.Id == k.CustomerId, ct);

        var now = clock.GetUtcNow();
        k.Decide(approve, reason, officerId, now);
        Apply(customer, k, null, now);
        await db.SaveChangesAsync(ct);
        return ToDto(k, (customer.CustomerNumber, customer.FullName));
    }

    private void Apply(Customer customer, KycCase k, string? ckycNumber, DateTimeOffset now)
    {
        var correlation = k.LoanApplicationId ?? customer.Id;
        switch (k.Status)
        {
            case KycCaseStatus.Verified:
                customer.MarkKycVerified(now, ckycNumber);
                publisher.Publish(new KycVerified(k.LoanApplicationId, customer.Id, k.Id), correlation);
                break;
            case KycCaseStatus.Rejected:
                customer.MarkKycRejected();
                publisher.Publish(new KycRejected(k.LoanApplicationId, customer.Id, k.Id, k.DecisionReason ?? "KYC rejected"), correlation);
                break;
            case KycCaseStatus.ManualReview:
                customer.MarkKycInProgress(manualReview: true);
                publisher.Publish(new KycManualReviewRequired(k.LoanApplicationId, customer.Id, k.Id, k.DecisionReason ?? ""), correlation);
                break;
        }
    }

    private static CheckOutcome AgeCheck(DateOnly dob, DateOnly today)
    {
        var age = today.Year - dob.Year - (today < dob.AddYears(today.Year - dob.Year) ? 1 : 0);
        return age is >= 21 and <= 65
            ? new CheckOutcome(CheckStatus.Passed, "internal", "age", age, $"Age {age}")
            : new CheckOutcome(CheckStatus.Failed, "internal", "age", age, $"Age {age} is outside the 21–65 lending policy");
    }

    /// <summary>A provider outage must not fail the whole case: record it as an Error so an officer can review.</summary>
    private static async Task<CheckOutcome> Safe(Func<Task<CheckOutcome>> call)
    {
        try
        {
            return await call();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new CheckOutcome(CheckStatus.Error, "provider", "n/a", null, $"Provider unavailable: {ex.GetType().Name}");
        }
    }

    private static KycCaseDto ToDto(KycCase k, (string Number, string Name) customer) => new(
        k.Id, k.CustomerId, customer.Number ?? "", customer.Name ?? "", k.LoanApplicationId, k.Status.ToString(), k.TriggeredBy.ToString(),
        k.StartedAt, k.CompletedAt, k.ReviewedBy, k.DecisionReason,
        k.Checks.OrderBy(c => c.CheckedAt).Select(c => new KycCheckDto(c.CheckType.ToString(), c.Status.ToString(), c.Provider,
            c.ProviderReference, c.Score, c.Detail, c.CheckedAt)).ToList());
}
