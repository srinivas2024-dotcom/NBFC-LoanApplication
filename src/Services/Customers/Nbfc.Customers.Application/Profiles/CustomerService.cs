using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Domain;
using Nbfc.BuildingBlocks.Messaging;
using Nbfc.Contracts.Customers;
using Nbfc.Customers.Domain;

namespace Nbfc.Customers.Application.Profiles;

public sealed record AddressDto(string Type, string Line1, string? Line2, string City, string? District, string StateCode, string Pincode);

public sealed record CustomerDto(
    Guid Id, string CustomerNumber, string FirstName, string? MiddleName, string LastName, string FullName,
    DateOnly? DateOfBirth, string? Gender, string Email, string Mobile, string? OccupationType,
    string? PanMasked, string? AadhaarMasked, string KycStatus, DateTimeOffset? KycVerifiedAt, DateTimeOffset? KycValidUntil,
    bool KycDetailsSubmitted, bool ProfileComplete, IReadOnlyList<AddressDto> Addresses);

public sealed record BankAccountDto(
    Guid Id, string AccountHolderName, string AccountNumberMasked, string Ifsc, string BankName, string AccountType,
    string VerificationStatus, string? FailureReason, bool IsPrimary);

public sealed record UpdateProfileCommand(
    string FirstName, string? MiddleName, string LastName, DateOnly DateOfBirth, Gender Gender, OccupationType OccupationType,
    string Line1, string? Line2, string City, string? District, string StateCode, string Pincode);

public sealed record SubmitKycDetailsCommand(string Pan, string AadhaarNumber, bool ConsentKyc, bool ConsentBureau, bool ConsentCommunication);

public sealed record AddBankAccountCommand(string AccountHolderName, string AccountNumber, string Ifsc, string BankName, BankAccountType AccountType);

/// <summary>Summary used by the Loans service before accepting an application (internal API).</summary>
public sealed record CustomerSummaryDto(
    Guid CustomerId, string CustomerNumber, string FullName, string KycStatus, bool KycValid, bool KycDetailsSubmitted,
    bool ProfileComplete, bool HasVerifiedBankAccount, string? OccupationType);

/// <summary>Full beneficiary details for the Disbursement service only (internal API, service token required).</summary>
public sealed record BeneficiaryDto(Guid BankAccountId, string AccountHolderName, string AccountNumber, string Ifsc, string BankName);

public sealed partial class CustomerService(
    ICustomersDbContext db,
    IPiiProtector pii,
    IAadhaarVault aadhaarVault,
    IPennyDropProvider pennyDrop,
    IMessagePublisher publisher,
    ICurrentUser currentUser,
    TimeProvider clock)
{
    public async Task<Result<CustomerDto>> GetAsync(Guid customerId, CancellationToken ct)
    {
        var c = await LoadAsync(customerId, ct);
        return c is null ? Error.NotFound("Customer") : ToDto(c);
    }

    public async Task<PagedResult<CustomerDto>> SearchAsync(string? search, string? kycStatus, int page, int pageSize, CancellationToken ct)
    {
        var q = db.Customers.AsNoTracking().Include(c => c.Addresses).AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToUpperInvariant();
            q = q.Where(c => c.CustomerNumber.Contains(s) || c.Mobile.Contains(s) || c.Email.ToUpper().Contains(s)
                             || (c.FirstName + " " + c.LastName).ToUpper().Contains(s));
        }
        if (Enum.TryParse<KycStatus>(kycStatus, true, out var status)) q = q.Where(c => c.KycStatus == status);

        var paged = await q.OrderByDescending(c => c.CreatedAt).ToPagedAsync(page, pageSize, ct);
        return new PagedResult<CustomerDto>(paged.Items.Select(ToDto).ToList(), paged.Page, paged.PageSize, paged.TotalCount);
    }

    public async Task<Result<CustomerDto>> UpdateProfileAsync(Guid customerId, UpdateProfileCommand cmd, CancellationToken ct)
    {
        var c = await LoadAsync(customerId, ct);
        if (c is null) return Error.NotFound("Customer");

        var nameBefore = c.FullName;
        var address = Address.Create(c.Id, AddressType.Current, cmd.Line1, cmd.Line2, cmd.City, cmd.District, cmd.StateCode, cmd.Pincode);
        c.UpdateProfile(cmd.FirstName, cmd.MiddleName, cmd.LastName, cmd.DateOfBirth, cmd.Gender, cmd.OccupationType, address,
            DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));

        if (c.FullName != nameBefore) publisher.Publish(new CustomerContactUpdated(c.Id, c.FullName, c.Email, c.Mobile), c.Id);
        await db.SaveChangesAsync(ct);
        return ToDto(c);
    }

    public async Task<Result<CustomerDto>> SubmitKycDetailsAsync(Guid customerId, SubmitKycDetailsCommand cmd, CancellationToken ct)
    {
        var pan = cmd.Pan.Trim().ToUpperInvariant();
        if (!PanRegex().IsMatch(pan)) return Error.Validation("pan.invalid", "PAN must look like ABCDE1234F.");
        if (pan[3] != 'P') return Error.Validation("pan.not_individual", "Only individual PANs (4th character 'P') are accepted.");
        var aadhaar = cmd.AadhaarNumber.Replace(" ", "", StringComparison.Ordinal);
        if (aadhaar.Length != 12 || !aadhaar.All(char.IsAsciiDigit) || aadhaar[0] is '0' or '1')
            return Error.Validation("aadhaar.invalid", "Aadhaar must be 12 digits.");
        if (!cmd.ConsentKyc || !cmd.ConsentBureau)
            return Error.Validation("consent.required", "Consent for KYC verification and credit bureau check is required.");

        var c = await LoadAsync(customerId, ct);
        if (c is null) return Error.NotFound("Customer");

        var panHash = pii.Hash(pan);
        if (await db.Customers.AnyAsync(x => x.PanHash == panHash && x.Id != customerId, ct))
            return Error.Conflict("pan.taken", "This PAN is already linked to another customer.");

        var vaultRef = await aadhaarVault.StoreAsync(aadhaar, ct);
        var consents = new List<ConsentPurpose> { ConsentPurpose.KycVerification, ConsentPurpose.BureauPull };
        if (cmd.ConsentCommunication) consents.Add(ConsentPurpose.Communication);

        c.SubmitKycDetails(pii.Encrypt(pan), panHash, Mask.Last4(pan), vaultRef, Mask.Last4(aadhaar), consents, clock.GetUtcNow(),
            currentUser.IpAddress);
        await db.SaveChangesAsync(ct);
        return ToDto(c);
    }

    public async Task<IReadOnlyList<BankAccountDto>> ListBankAccountsAsync(Guid customerId, CancellationToken ct) =>
        (await db.BankAccounts.AsNoTracking().Where(a => a.CustomerId == customerId).OrderBy(a => a.CreatedAt).ToListAsync(ct))
        .Select(ToDto).ToList();

    /// <summary>Adds an account and validates it immediately with a ₹1 penny drop.</summary>
    public async Task<Result<BankAccountDto>> AddBankAccountAsync(Guid customerId, AddBankAccountCommand cmd, CancellationToken ct)
    {
        var number = cmd.AccountNumber.Trim();
        if (number.Length is < 9 or > 18 || !number.All(char.IsAsciiDigit))
            return Error.Validation("bank_account.number_invalid", "Account number must be 9–18 digits.");

        var c = await LoadAsync(customerId, ct);
        if (c is null) return Error.NotFound("Customer");

        var account = c.AddBankAccount(cmd.AccountHolderName, pii.Encrypt(number), pii.Hash(number), Mask.Last4(number),
            cmd.Ifsc.Trim(), cmd.BankName.Trim(), cmd.AccountType);

        var drop = await pennyDrop.VerifyAsync(number, account.Ifsc, account.AccountHolderName, ct);
        var score = drop.NameAtBank is null ? (decimal?)null : NameMatch.Score(drop.NameAtBank, c.FullName);
        account.RecordPennyDrop(drop.Success, drop.NameAtBank, score, drop.Reference, drop.FailureReason, clock.GetUtcNow());
        if (account.VerificationStatus == BankVerificationStatus.Verified) c.OnBankAccountVerified(account);

        await db.SaveChangesAsync(ct);
        return ToDto(account);
    }

    public async Task<Result> SetPrimaryAccountAsync(Guid customerId, Guid accountId, CancellationToken ct)
    {
        var c = await LoadAsync(customerId, ct);
        if (c is null) return Error.NotFound("Customer");
        c.SetPrimaryAccount(accountId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result<CustomerSummaryDto>> GetSummaryAsync(Guid customerId, CancellationToken ct)
    {
        var c = await LoadAsync(customerId, ct);
        if (c is null) return Error.NotFound("Customer");
        return new CustomerSummaryDto(c.Id, c.CustomerNumber, c.FullName, c.KycStatus.ToString(), c.IsKycValid(clock.GetUtcNow()),
            c.KycDetailsSubmitted, c.ProfileComplete, c.PrimaryVerifiedAccount is not null, c.OccupationType?.ToString());
    }

    public async Task<Result<BeneficiaryDto>> GetBeneficiaryAsync(Guid customerId, CancellationToken ct)
    {
        var c = await LoadAsync(customerId, ct);
        var account = c?.PrimaryVerifiedAccount;
        if (account is null) return Error.NotFound("Verified primary bank account");
        return new BeneficiaryDto(account.Id, account.AccountHolderName, pii.Decrypt(account.AccountNumberEncrypted), account.Ifsc, account.BankName);
    }

    internal Task<Customer?> LoadAsync(Guid customerId, CancellationToken ct) =>
        db.Customers.Include(c => c.Addresses).Include(c => c.BankAccounts).Include(c => c.Consents)
            .SingleOrDefaultAsync(c => c.Id == customerId, ct);

    private static CustomerDto ToDto(Customer c) => new(
        c.Id, c.CustomerNumber, c.FirstName, c.MiddleName, c.LastName, c.FullName, c.DateOfBirth, c.Gender?.ToString(),
        c.Email, c.Mobile, c.OccupationType?.ToString(),
        c.PanLast4 is null ? null : $"XXXXXX{c.PanLast4}",
        c.AadhaarLast4 is null ? null : $"XXXX XXXX {c.AadhaarLast4}",
        c.KycStatus.ToString(), c.KycVerifiedAt, c.KycValidUntil, c.KycDetailsSubmitted, c.ProfileComplete,
        c.Addresses.Select(a => new AddressDto(a.Type.ToString(), a.Line1, a.Line2, a.City, a.District, a.StateCode, a.Pincode)).ToList());

    private static BankAccountDto ToDto(BankAccount a) => new(
        a.Id, a.AccountHolderName, Mask.Account(a.AccountLast4), a.Ifsc, a.BankName, a.AccountType.ToString(),
        a.VerificationStatus.ToString(), a.FailureReason, a.IsPrimary);

    [GeneratedRegex("^[A-Z]{5}[0-9]{4}[A-Z]$")]
    private static partial Regex PanRegex();
}

/// <summary>Token-overlap name match (0–1), tolerant of order, initials and case.</summary>
public static class NameMatch
{
    public static decimal Score(string a, string b)
    {
        static string[] Tokens(string s) => s.ToUpperInvariant().Split([' ', '.'], StringSplitOptions.RemoveEmptyEntries);
        var ta = Tokens(a);
        var tb = Tokens(b);
        if (ta.Length == 0 || tb.Length == 0) return 0;
        var matched = ta.Count(x => tb.Any(y => x == y || (x.Length == 1 && y.StartsWith(x, StringComparison.Ordinal))
                                               || (y.Length == 1 && x.StartsWith(y, StringComparison.Ordinal))));
        return Math.Round((decimal)matched / Math.Max(ta.Length, tb.Length), 2);
    }
}
