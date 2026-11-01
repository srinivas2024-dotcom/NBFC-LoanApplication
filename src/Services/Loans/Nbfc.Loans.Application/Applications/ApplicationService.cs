using Microsoft.EntityFrameworkCore;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Domain;
using Nbfc.BuildingBlocks.Domain.Finance;
using Nbfc.Loans.Application.Documents;
using Nbfc.Loans.Application.Saga;
using Nbfc.Loans.Domain;

namespace Nbfc.Loans.Application.Applications;

public sealed record CreateApplicationCommand(
    string ProductCode, decimal Amount, int TenureMonths, RepaymentType RepaymentType, string Purpose, ApplicantDetails Applicant);

public sealed record GoldItemInput(GoldItemType ItemType, int Quantity, decimal GrossWeightGrams, decimal NetWeightGrams, decimal PurityKarat);

public sealed record GoldValuationCommand(IReadOnlyList<GoldItemInput> Items, decimal RatePerGram22K, string BranchCode);

public sealed class ApplicationService(
    ILoansDbContext db,
    LoanSaga saga,
    DocumentService documents,
    ICustomerDirectory customers,
    IBusinessNumberGenerator numbers,
    ICurrentUser currentUser,
    TimeProvider clock)
{
    private static readonly ApplicationStatus[] InProgress =
    [
        ApplicationStatus.Submitted, ApplicationStatus.KycPending, ApplicationStatus.KycManualReview, ApplicationStatus.CreditCheckPending,
        ApplicationStatus.UnderReview, ApplicationStatus.Sanctioned, ApplicationStatus.DisbursementPending,
    ];

    private string Actor => currentUser.UserId.ToString();

    public async Task<Result<ApplicationDetailDto>> CreateAsync(Guid customerId, CreateApplicationCommand cmd, CancellationToken ct)
    {
        var product = await db.Products.SingleOrDefaultAsync(p => p.Code == cmd.ProductCode.ToUpperInvariant(), ct);
        if (product is null) return Error.Validation("product.unknown", $"Unknown product '{cmd.ProductCode}'.");

        var number = await numbers.NextAsync("LA", "application_number_seq", ct);
        var app = LoanApplication.Create(number, customerId, product, cmd.Amount, cmd.TenureMonths, cmd.RepaymentType, cmd.Purpose,
            cmd.Applicant, clock.GetUtcNow(), Actor);
        db.Applications.Add(app);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(app.Id, ct);
    }

    /// <summary>
    /// Checks the customer is ready (synchronous call to Customers, behind Polly) and starts the saga.
    /// Application status, saga state and the first commands are committed together via the outbox.
    /// </summary>
    public async Task<Result<ApplicationDetailDto>> SubmitAsync(Guid applicationId, Guid customerId, CancellationToken ct)
    {
        var app = await LoadOwnedAsync(applicationId, customerId, ct);
        if (app is null) return Error.NotFound("Application");

        var customer = await customers.GetSummaryAsync(customerId, ct);
        if (customer is null) return Error.Validation("customer.missing", "Customer profile not found.");
        if (!customer.ProfileComplete) return Error.Validation("customer.profile_incomplete", "Complete your profile (date of birth, occupation, address) first.");
        if (!customer.KycDetailsSubmitted) return Error.Validation("customer.kyc_missing", "Submit your PAN and Aadhaar details first.");
        if (!customer.HasVerifiedBankAccount) return Error.Validation("customer.bank_missing", "Add and verify a bank account for disbursal first.");

        var missingDocuments = await documents.MissingAsync(app, ct);
        if (missingDocuments.Count > 0)
            return Error.Validation("documents.missing", $"Upload the required documents first: {string.Join(", ", missingDocuments)}.");

        var duplicate = await db.Applications.AnyAsync(a => a.CustomerId == customerId && a.Id != app.Id
                                                            && a.ProductId == app.ProductId && InProgress.Contains(a.Status), ct);
        if (duplicate) return Error.Conflict("application.duplicate", "You already have an application in progress for this product.");

        app.Submit(clock.GetUtcNow(), Actor);
        saga.Start(app);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(app.Id, ct);
    }

    public async Task<Result<ApplicationDetailDto>> WithdrawAsync(Guid applicationId, Guid customerId, CancellationToken ct)
    {
        var app = await LoadOwnedAsync(applicationId, customerId, ct);
        if (app is null) return Error.NotFound("Application");
        app.Withdraw(clock.GetUtcNow(), Actor);
        await saga.OnWithdrawnAsync(app.Id, ct);
        await db.SaveChangesAsync(ct);
        return await DetailAsync(app.Id, ct);
    }

    public async Task<Result<ApplicationDetailDto>> RecordGoldValuationAsync(Guid applicationId, GoldValuationCommand cmd, CancellationToken ct)
    {
        var app = await db.Applications.Include(a => a.GoldPledge).ThenInclude(g => g!.Items).SingleOrDefaultAsync(a => a.Id == applicationId, ct);
        if (app is null) return Error.NotFound("Application");

        var items = cmd.Items.Select(i => GoldItem.Create(i.ItemType, i.Quantity, i.GrossWeightGrams, i.NetWeightGrams, i.PurityKarat));
        var packet = app.GoldPledge?.PacketNumber ?? await numbers.NextAsync("GP", "gold_packet_seq", ct);
        app.RecordGoldValuation(items, cmd.RatePerGram22K, packet, cmd.BranchCode, currentUser.UserId, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return await DetailAsync(app.Id, ct);
    }

    public async Task<Result<SanctionDto>> AcceptSanctionAsync(Guid applicationId, Guid customerId, CancellationToken ct)
    {
        var app = await LoadOwnedAsync(applicationId, customerId, ct);
        if (app is null) return Error.NotFound("Application");
        var sanction = await OpenSanctionAsync(app.Id, ct);
        if (sanction is null || app.Status != ApplicationStatus.Sanctioned) return Error.Conflict("sanction.none_open", "There is no sanction awaiting acceptance.");

        sanction.Accept(clock.GetUtcNow(), currentUser.IpAddress);
        await saga.OnSanctionAcceptedAsync(app, sanction, ct);
        await db.SaveChangesAsync(ct);
        return SanctionDto.From(sanction);
    }

    public async Task<Result<SanctionDto>> DeclineSanctionAsync(Guid applicationId, Guid customerId, string reason, CancellationToken ct)
    {
        var app = await LoadOwnedAsync(applicationId, customerId, ct);
        if (app is null) return Error.NotFound("Application");
        var sanction = await OpenSanctionAsync(app.Id, ct);
        if (sanction is null) return Error.Conflict("sanction.none_open", "There is no sanction awaiting acceptance.");

        sanction.Decline(reason);
        await saga.OnSanctionDeclinedAsync(app, reason, ct);
        await db.SaveChangesAsync(ct);
        return SanctionDto.From(sanction);
    }

    public async Task<Result<ApplicationDetailDto>> GetAsync(Guid applicationId, CancellationToken ct)
    {
        var detail = await DetailAsync(applicationId, ct);
        if (!detail.IsSuccess) return detail;
        var isOwner = currentUser.IsInRole(Roles.Customer) && detail.Value.Summary.CustomerId == currentUser.UserId;
        return isOwner || currentUser.IsStaff ? detail : Error.NotFound("Application");
    }

    public async Task<IReadOnlyList<ApplicationSummaryDto>> ListMineAsync(Guid customerId, CancellationToken ct) =>
        (await db.Applications.AsNoTracking().Where(a => a.CustomerId == customerId).OrderByDescending(a => a.CreatedAt).ToListAsync(ct))
        .Select(Map.Summary).ToList();

    public async Task<PagedResult<ApplicationSummaryDto>> ListAsync(string? status, string? productCode, string? search, int page, int pageSize, CancellationToken ct)
    {
        var q = db.Applications.AsNoTracking();
        if (Enum.TryParse<ApplicationStatus>(status, true, out var s)) q = q.Where(a => a.Status == s);
        if (!string.IsNullOrWhiteSpace(productCode)) q = q.Where(a => a.ProductCode == productCode.ToUpperInvariant());
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(a => a.ApplicationNumber.Contains(search.Trim().ToUpperInvariant()));
        var paged = await q.OrderByDescending(a => a.CreatedAt).ToPagedAsync(page, pageSize, ct);
        return new PagedResult<ApplicationSummaryDto>(paged.Items.Select(Map.Summary).ToList(), paged.Page, paged.PageSize, paged.TotalCount);
    }

    public async Task<DashboardDto> DashboardAsync(CancellationToken ct)
    {
        var byStatus = await db.Applications.GroupBy(a => a.Status).Select(g => new { g.Key, Count = g.Count(), Amount = g.Sum(a => a.RequestedAmount) }).ToListAsync(ct);
        var byProduct = await db.Applications.GroupBy(a => a.ProductCode).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var sanctioned = await db.Sanctions.Where(s => s.Status == SanctionStatus.Accepted || s.Status == SanctionStatus.Issued)
            .SumAsync(s => (decimal?)s.SanctionedAmount, ct) ?? 0;
        var disbursed = await db.Sanctions.Where(s => s.Status == SanctionStatus.Accepted)
            .Join(db.Applications.Where(a => a.Status == ApplicationStatus.Disbursed), s => s.ApplicationId, a => a.Id, (s, a) => s.NetDisbursalAmount)
            .SumAsync(x => (decimal?)x, ct) ?? 0;

        int Count(params ApplicationStatus[] statuses) => byStatus.Where(x => statuses.Contains(x.Key)).Sum(x => x.Count);
        var decided = Count(ApplicationStatus.Sanctioned, ApplicationStatus.DisbursementPending, ApplicationStatus.Disbursed, ApplicationStatus.Rejected);
        var approved = Count(ApplicationStatus.Sanctioned, ApplicationStatus.DisbursementPending, ApplicationStatus.Disbursed);

        return new DashboardDto(
            byStatus.Sum(x => x.Count),
            byStatus.ToDictionary(x => x.Key.ToString(), x => x.Count),
            byProduct.ToDictionary(x => x.Key, x => x.Count),
            byStatus.Where(x => x.Key != ApplicationStatus.Draft).Sum(x => x.Amount),
            sanctioned,
            disbursed,
            decided == 0 ? 0 : Math.Round(approved * 100m / decided, 1));
    }

    private Task<LoanApplication?> LoadOwnedAsync(Guid applicationId, Guid customerId, CancellationToken ct) =>
        db.Applications.Include(a => a.GoldPledge).ThenInclude(g => g!.Items)
            .SingleOrDefaultAsync(a => a.Id == applicationId && a.CustomerId == customerId, ct);

    private Task<Sanction?> OpenSanctionAsync(Guid applicationId, CancellationToken ct) =>
        db.Sanctions.Where(s => s.ApplicationId == applicationId && s.Status == SanctionStatus.Issued).SingleOrDefaultAsync(ct);

    private async Task<Result<ApplicationDetailDto>> DetailAsync(Guid applicationId, CancellationToken ct)
    {
        var app = await db.Applications.AsNoTracking()
            .Include(a => a.GoldPledge).ThenInclude(g => g!.Items)
            .Include(a => a.History)
            .SingleOrDefaultAsync(a => a.Id == applicationId, ct);
        if (app is null) return Error.NotFound("Application");

        var sanction = await db.Sanctions.AsNoTracking().Where(s => s.ApplicationId == applicationId)
            .OrderByDescending(s => s.IssuedAt).FirstOrDefaultAsync(ct);
        var state = await db.SagaStates.AsNoTracking().Where(s => s.CorrelationId == applicationId)
            .Select(s => s.CurrentState.ToString()).FirstOrDefaultAsync(ct);

        return new ApplicationDetailDto(
            Map.Summary(app), app.Purpose, app.EligibleAmount, Map.Applicant(app.Applicant),
            app.GoldPledge is null ? null : Map.Gold(app.GoldPledge),
            sanction is null ? null : SanctionDto.From(sanction),
            state,
            app.History.OrderBy(h => h.ChangedAt).ThenBy(h => h.Id)
                .Select(h => new StatusHistoryDto(h.FromStatus?.ToString(), h.ToStatus.ToString(), h.Reason, h.ChangedBy, h.ChangedAt)).ToList());
    }
}
