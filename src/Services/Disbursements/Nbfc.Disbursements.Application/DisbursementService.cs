using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Domain;
using Nbfc.BuildingBlocks.Domain.Finance;
using Nbfc.BuildingBlocks.Messaging;
using Nbfc.Contracts.Disbursements;
using Nbfc.Contracts.Loans;
using Nbfc.Disbursements.Domain;

namespace Nbfc.Disbursements.Application;

public interface IDisbursementsDbContext
{
    DbSet<LoanAccount> LoanAccounts { get; }
    DbSet<Disbursement> Disbursements { get; }
    DbSet<RepaymentSchedule> Schedules { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

public sealed record Beneficiary(string AccountHolderName, string AccountNumber, string Ifsc, string BankName);

/// <summary>Port for the synchronous Customers call that returns the verified primary bank account.</summary>
public interface IBeneficiaryDirectory
{
    Task<Beneficiary?> GetAsync(Guid customerId, CancellationToken ct);
}

public sealed record PayoutRequest(string IdempotencyKey, decimal Amount, string AccountNumber, string Ifsc, string BeneficiaryName, PayoutMode Mode, string Narration);

/// <summary>Success or a permanent failure. Transient problems (timeouts, 5xx) are thrown so the message is retried.</summary>
public sealed record PayoutResult(bool Success, string? Utr, string? FailureCode, string? FailureReason, string ProviderReference);

public interface IPayoutGateway
{
    Task<PayoutResult> PayAsync(PayoutRequest request, CancellationToken ct);
}

public sealed record LoanAccountDto(
    Guid Id, string LoanAccountNumber, Guid ApplicationId, string ApplicationNumber, Guid CustomerId, string ProductCode, decimal Principal,
    decimal InterestRateAnnual, int TenureMonths, string RepaymentType, decimal InstallmentAmount, decimal ProcessingFeeDeducted,
    decimal NetDisbursedAmount, string Status, DateTimeOffset? DisbursedAt, DateOnly? FirstDueDate, DateOnly? MaturityDate,
    DisbursementDto? Disbursement);

public sealed record DisbursementDto(
    Guid Id, decimal Amount, string Mode, string Status, string? BeneficiaryName, string? BeneficiaryAccountMasked, string? Ifsc,
    string? Utr, string? FailureReason, DateTimeOffset RequestedAt, DateTimeOffset? CompletedAt, int Attempts);

public sealed record InstallmentDto(int InstallmentNo, DateOnly DueDate, decimal OpeningBalance, decimal Principal, decimal Interest,
    decimal Amount, decimal ClosingBalance, string Status);

public sealed record ScheduleDto(Guid LoanAccountId, int Version, string Method, decimal TotalPrincipal, decimal TotalInterest,
    decimal TotalAmount, DateTimeOffset GeneratedAt, IReadOnlyList<InstallmentDto> Installments);

/// <summary>
/// Handles InitiateDisbursement: opens the loan account, pays the borrower's verified account, and on success
/// activates the account with its EMI schedule — all in the consumer's transaction with the outgoing event.
/// </summary>
public sealed class DisbursementService(
    IDisbursementsDbContext db,
    IBeneficiaryDirectory beneficiaries,
    IPayoutGateway gateway,
    IPiiProtector pii,
    IBusinessNumberGenerator numbers,
    IMessagePublisher bus,
    ICurrentUser user,
    TimeProvider clock) : IMessageHandler<InitiateDisbursement>
{
    public async Task HandleAsync(InitiateDisbursement m, MessageContext context, CancellationToken ct)
    {
        if (await db.Disbursements.AnyAsync(d => d.ApplicationId == m.ApplicationId && d.Status != DisbursementStatus.Pending, ct)) return;

        var now = clock.GetUtcNow();
        var number = await numbers.NextAsync("LAN", "loan_account_number_seq", ct);
        var account = LoanAccount.Open(number, m.ApplicationId, m.ApplicationNumber, m.CustomerId, m.ProductCode, m.SanctionedAmount,
            m.InterestRate, m.TenureMonths, Enum.Parse<RepaymentType>(m.RepaymentType), m.ProcessingFee, m.NetDisbursalAmount);
        var disbursement = Disbursement.Request(account, now);
        db.LoanAccounts.Add(account);
        db.Disbursements.Add(disbursement);

        var beneficiary = await beneficiaries.GetAsync(m.CustomerId, ct);
        if (beneficiary is null)
        {
            Fail(account, disbursement, m, "NO_BENEFICIARY", "Customer has no verified primary bank account.", now);
            return;
        }

        disbursement.SetBeneficiary(beneficiary.AccountHolderName, pii.Encrypt(beneficiary.AccountNumber), Mask.Last4(beneficiary.AccountNumber), beneficiary.Ifsc);
        var attempt = disbursement.StartAttempt(now);
        var result = await gateway.PayAsync(new PayoutRequest(disbursement.IdempotencyKey, disbursement.Amount, beneficiary.AccountNumber,
            beneficiary.Ifsc, beneficiary.AccountHolderName, disbursement.Mode, $"Loan {m.ApplicationNumber}"), ct);

        if (!result.Success)
        {
            attempt.Complete("Failed", result.ProviderReference, result.FailureCode, result.FailureReason, now);
            Fail(account, disbursement, m, result.FailureCode ?? "FAILED", result.FailureReason ?? "Payout rejected by bank", now);
            return;
        }

        attempt.Complete("Succeeded", result.ProviderReference, "00", "Credited", now);
        disbursement.Succeed(result.Utr!, now);
        account.Activate(now);

        bus.Publish(new DisbursementCompleted(m.ApplicationId, m.CustomerId, account.Id, account.LoanAccountNumber, disbursement.Amount,
            result.Utr!, account.InstallmentAmount, account.FirstDueDate!.Value, account.TenureMonths), m.ApplicationId);
    }

    private void Fail(LoanAccount account, Disbursement disbursement, InitiateDisbursement m, string code, string reason, DateTimeOffset now)
    {
        disbursement.Fail(code, reason, now);
        account.Cancel();
        bus.Publish(new DisbursementFailed(m.ApplicationId, m.CustomerId, reason), m.ApplicationId);
    }

    // ---- Queries ------------------------------------------------------------------------

    public async Task<IReadOnlyList<LoanAccountDto>> MineAsync(Guid customerId, CancellationToken ct) =>
        await ProjectAsync(await db.LoanAccounts.AsNoTracking().Where(a => a.CustomerId == customerId)
            .OrderByDescending(a => a.CreatedAt).ToListAsync(ct), ct);

    public async Task<PagedResult<LoanAccountDto>> ListAsync(string? status, int page, int pageSize, CancellationToken ct)
    {
        var q = db.LoanAccounts.AsNoTracking();
        if (Enum.TryParse<LoanAccountStatus>(status, true, out var s)) q = q.Where(a => a.Status == s);
        var paged = await q.OrderByDescending(a => a.CreatedAt).ToPagedAsync(page, pageSize, ct);
        var dtos = await ProjectAsync(paged.Items, ct);
        return new PagedResult<LoanAccountDto>(dtos, paged.Page, paged.PageSize, paged.TotalCount);
    }

    public async Task<Result<LoanAccountDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var account = await db.LoanAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct);
        if (account is null || !CanSee(account)) return Error.NotFound("Loan account");
        return (await ProjectAsync([account], ct))[0];
    }

    public async Task<Result<LoanAccountDto>> GetByApplicationAsync(Guid applicationId, CancellationToken ct)
    {
        var account = await db.LoanAccounts.AsNoTracking().Where(a => a.ApplicationId == applicationId)
            .OrderByDescending(a => a.CreatedAt).FirstOrDefaultAsync(ct);
        if (account is null || !CanSee(account)) return Error.NotFound("Loan account");
        return (await ProjectAsync([account], ct))[0];
    }

    public async Task<Result<ScheduleDto>> ScheduleAsync(Guid loanAccountId, CancellationToken ct)
    {
        var account = await db.LoanAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == loanAccountId, ct);
        if (account is null || !CanSee(account)) return Error.NotFound("Loan account");
        var s = await db.Schedules.AsNoTracking().Include(x => x.Installments)
            .SingleOrDefaultAsync(x => x.LoanAccountId == loanAccountId && x.IsCurrent, ct);
        if (s is null) return Error.NotFound("Repayment schedule");
        return new ScheduleDto(s.LoanAccountId, s.Version, s.Method.ToString(), s.TotalPrincipal, s.TotalInterest, s.TotalAmount, s.GeneratedAt,
            s.Installments.OrderBy(i => i.InstallmentNo).Select(i => new InstallmentDto(i.InstallmentNo, i.DueDate, i.OpeningBalance,
                i.PrincipalComponent, i.InterestComponent, i.InstallmentAmount, i.ClosingBalance, i.Status.ToString())).ToList());
    }

    private bool CanSee(LoanAccount a) => user.IsStaff || a.CustomerId == user.UserId;

    private async Task<IReadOnlyList<LoanAccountDto>> ProjectAsync(IReadOnlyList<LoanAccount> accounts, CancellationToken ct)
    {
        var ids = accounts.Select(a => a.Id).ToList();
        var disbursements = await db.Disbursements.AsNoTracking().Include(d => d.Attempts).Where(d => ids.Contains(d.LoanAccountId)).ToListAsync(ct);
        return accounts.Select(a =>
        {
            var d = disbursements.FirstOrDefault(x => x.LoanAccountId == a.Id);
            return new LoanAccountDto(a.Id, a.LoanAccountNumber, a.ApplicationId, a.ApplicationNumber, a.CustomerId, a.ProductCode, a.Principal,
                a.InterestRateAnnual, a.TenureMonths, a.RepaymentType.ToString(), a.InstallmentAmount, a.ProcessingFeeDeducted,
                a.NetDisbursedAmount, a.Status.ToString(), a.DisbursedAt, a.FirstDueDate, a.MaturityDate,
                d is null ? null : new DisbursementDto(d.Id, d.Amount, d.Mode.ToString().ToUpperInvariant(), d.Status.ToString(), d.BeneficiaryName,
                    d.BeneficiaryAccountLast4 is null ? null : Mask.Account(d.BeneficiaryAccountLast4), d.Ifsc, d.Utr, d.FailureReason,
                    d.RequestedAt, d.CompletedAt, d.Attempts.Count));
        }).ToList();
    }
}

public static class DependencyInjection
{
    public static IServiceCollection AddDisbursementsApplication(this IServiceCollection services)
    {
        services.AddScoped<DisbursementService>();
        return services;
    }
}
