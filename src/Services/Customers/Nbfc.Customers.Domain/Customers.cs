using Nbfc.BuildingBlocks.Domain;

namespace Nbfc.Customers.Domain;

public enum KycStatus { NotStarted, DetailsSubmitted, Pending, ManualReview, Verified, Rejected, Expired }
public enum OccupationType { Salaried, SelfEmployed, Business }
public enum Gender { Male, Female, Other }
public enum AddressType { Current, Permanent, Office }
public enum BankVerificationStatus { Pending, Verified, Failed }
public enum BankAccountType { Savings, Current }
public enum ConsentPurpose { KycVerification, BureauPull, Communication }

/// <summary>Customer profile. Its id is the Identity user id (docs/03 §8).</summary>
public sealed class Customer : AuditableEntity
{
    public static readonly TimeSpan KycValidity = TimeSpan.FromDays(365 * 2);

    private readonly List<Address> _addresses = [];
    private readonly List<BankAccount> _bankAccounts = [];
    private readonly List<Consent> _consents = [];

    private Customer() { }

    public string CustomerNumber { get; private set; } = "";
    public string FirstName { get; private set; } = "";
    public string? MiddleName { get; private set; }
    public string LastName { get; private set; } = "";
    public DateOnly? DateOfBirth { get; private set; }
    public Gender? Gender { get; private set; }
    public string Email { get; private set; } = "";
    public string Mobile { get; private set; } = "";
    public OccupationType? OccupationType { get; private set; }

    public byte[]? PanEncrypted { get; private set; }
    public byte[]? PanHash { get; private set; }
    public string? PanLast4 { get; private set; }
    public string? AadhaarVaultRef { get; private set; }
    public string? AadhaarLast4 { get; private set; }
    public string? CkycNumber { get; private set; }

    public KycStatus KycStatus { get; private set; } = KycStatus.NotStarted;
    public DateTimeOffset? KycVerifiedAt { get; private set; }
    public DateTimeOffset? KycValidUntil { get; private set; }

    public IReadOnlyList<Address> Addresses => _addresses;
    public IReadOnlyList<BankAccount> BankAccounts => _bankAccounts;
    public IReadOnlyList<Consent> Consents => _consents;

    public string FullName => string.Join(' ', new[] { FirstName, MiddleName, LastName }.Where(s => !string.IsNullOrWhiteSpace(s)));

    public bool KycDetailsSubmitted => PanHash is not null && AadhaarVaultRef is not null;

    public bool ProfileComplete =>
        DateOfBirth is not null && OccupationType is not null && _addresses.Any(a => a.Type == AddressType.Current);

    public bool IsKycValid(DateTimeOffset now) => KycStatus == KycStatus.Verified && KycValidUntil > now;

    public BankAccount? PrimaryVerifiedAccount =>
        _bankAccounts.FirstOrDefault(a => a.IsPrimary && a.VerificationStatus == BankVerificationStatus.Verified);

    public static Customer Register(Guid userId, string customerNumber, string fullName, string email, string mobile)
    {
        var parts = fullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return new Customer
        {
            Id = userId,
            CustomerNumber = customerNumber,
            FirstName = parts[0],
            MiddleName = parts.Length > 2 ? string.Join(' ', parts[1..^1]) : null,
            LastName = parts.Length > 1 ? parts[^1] : "",
            Email = email,
            Mobile = mobile,
        };
    }

    public void UpdateProfile(string firstName, string? middleName, string lastName, DateOnly dateOfBirth, Gender gender,
        OccupationType occupation, Address currentAddress, DateOnly today)
    {
        if (KycStatus is KycStatus.Verified or KycStatus.Pending or KycStatus.ManualReview &&
            (dateOfBirth != DateOfBirth || !string.Equals(FullNameOf(firstName, middleName, lastName), FullName, StringComparison.OrdinalIgnoreCase)))
            throw new DomainException("profile.kyc_locked", "Name and date of birth cannot change after KYC has started.");

        var age = today.Year - dateOfBirth.Year - (today < dateOfBirth.AddYears(today.Year - dateOfBirth.Year) ? 1 : 0);
        if (age is < 18 or > 100) throw new DomainException("profile.dob_invalid", "Date of birth is not valid.");

        FirstName = firstName.Trim();
        MiddleName = string.IsNullOrWhiteSpace(middleName) ? null : middleName.Trim();
        LastName = lastName.Trim();
        DateOfBirth = dateOfBirth;
        Gender = gender;
        OccupationType = occupation;

        _addresses.RemoveAll(a => a.Type == AddressType.Current);
        _addresses.Add(currentAddress);
    }

    public void SubmitKycDetails(byte[] panEncrypted, byte[] panHash, string panLast4, string aadhaarVaultRef, string aadhaarLast4,
        IEnumerable<ConsentPurpose> consents, DateTimeOffset now, string? ip)
    {
        if (KycStatus is KycStatus.Verified or KycStatus.Pending or KycStatus.ManualReview)
            throw new DomainException("kyc.locked", "KYC details cannot be changed while KYC is in progress or verified.");

        PanEncrypted = panEncrypted;
        PanHash = panHash;
        PanLast4 = panLast4;
        AadhaarVaultRef = aadhaarVaultRef;
        AadhaarLast4 = aadhaarLast4;
        KycStatus = KycStatus.DetailsSubmitted;

        foreach (var purpose in consents.Distinct())
        {
            _consents.Add(Consent.Grant(Id, purpose, "v1", now, ip));
        }
    }

    public void MarkKycInProgress(bool manualReview) => KycStatus = manualReview ? KycStatus.ManualReview : KycStatus.Pending;

    public void MarkKycVerified(DateTimeOffset now, string? ckycNumber)
    {
        KycStatus = KycStatus.Verified;
        KycVerifiedAt = now;
        KycValidUntil = now + KycValidity;
        CkycNumber ??= ckycNumber;
    }

    public void MarkKycRejected() => KycStatus = KycStatus.Rejected;

    public BankAccount AddBankAccount(string holderName, byte[] numberEncrypted, byte[] numberHash, string last4, string ifsc,
        string bankName, BankAccountType type)
    {
        if (_bankAccounts.Any(a => a.AccountNumberHash.SequenceEqual(numberHash)))
            throw new DomainException("bank_account.duplicate", "This bank account is already added.");

        var account = BankAccount.Create(Id, holderName, numberEncrypted, numberHash, last4, ifsc, bankName, type);
        _bankAccounts.Add(account);
        return account;
    }

    /// <summary>The first verified account becomes primary; disbursal always goes to the primary account.</summary>
    public void OnBankAccountVerified(BankAccount account)
    {
        if (PrimaryVerifiedAccount is null)
        {
            foreach (var a in _bankAccounts) a.IsPrimary = false;
            account.IsPrimary = true;
        }
    }

    public void SetPrimaryAccount(Guid accountId)
    {
        var account = _bankAccounts.SingleOrDefault(a => a.Id == accountId)
                      ?? throw new DomainException("bank_account.not_found", "Bank account not found.");
        if (account.VerificationStatus != BankVerificationStatus.Verified)
            throw new DomainException("bank_account.unverified", "Only a verified account can be primary.");
        foreach (var a in _bankAccounts) a.IsPrimary = a.Id == accountId;
    }

    private static string FullNameOf(string first, string? middle, string last) =>
        string.Join(' ', new[] { first, middle, last }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
}

public sealed class Address : Entity
{
    private Address() { }

    public Guid CustomerId { get; private set; }
    public AddressType Type { get; private set; }
    public string Line1 { get; private set; } = "";
    public string? Line2 { get; private set; }
    public string City { get; private set; } = "";
    public string? District { get; private set; }
    public string StateCode { get; private set; } = "";
    public string Pincode { get; private set; } = "";
    public bool IsVerified { get; private set; }

    public static Address Create(Guid customerId, AddressType type, string line1, string? line2, string city, string? district,
        string stateCode, string pincode)
    {
        if (pincode.Length != 6 || !pincode.All(char.IsAsciiDigit) || pincode[0] == '0')
            throw new DomainException("address.pincode_invalid", "Pincode must be 6 digits.");
        return new Address
        {
            CustomerId = customerId,
            Type = type,
            Line1 = line1.Trim(),
            Line2 = line2?.Trim(),
            City = city.Trim(),
            District = district?.Trim(),
            StateCode = stateCode.Trim().ToUpperInvariant(),
            Pincode = pincode,
        };
    }
}

public sealed class BankAccount : AuditableEntity
{
    private BankAccount() { }

    public Guid CustomerId { get; private set; }
    public string AccountHolderName { get; private set; } = "";
    public byte[] AccountNumberEncrypted { get; private set; } = [];
    public byte[] AccountNumberHash { get; private set; } = [];
    public string AccountLast4 { get; private set; } = "";
    public string Ifsc { get; private set; } = "";
    public string BankName { get; private set; } = "";
    public BankAccountType AccountType { get; private set; }
    public BankVerificationStatus VerificationStatus { get; private set; } = BankVerificationStatus.Pending;
    public string? VerifiedName { get; private set; }
    public decimal? NameMatchScore { get; private set; }
    public string? VerificationReference { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset? VerifiedAt { get; private set; }
    public bool IsPrimary { get; internal set; }

    internal static BankAccount Create(Guid customerId, string holderName, byte[] numberEncrypted, byte[] numberHash, string last4,
        string ifsc, string bankName, BankAccountType type)
    {
        if (ifsc.Length != 11 || ifsc[4] != '0') throw new DomainException("bank_account.ifsc_invalid", "IFSC must be 11 characters with 0 as the 5th character.");
        return new BankAccount
        {
            CustomerId = customerId,
            AccountHolderName = holderName.Trim(),
            AccountNumberEncrypted = numberEncrypted,
            AccountNumberHash = numberHash,
            AccountLast4 = last4,
            Ifsc = ifsc.ToUpperInvariant(),
            BankName = bankName,
            AccountType = type,
        };
    }

    public void RecordPennyDrop(bool success, string? nameAtBank, decimal? nameMatchScore, string reference, string? failureReason, DateTimeOffset now)
    {
        VerificationReference = reference;
        if (success && nameMatchScore >= 0.8m)
        {
            VerificationStatus = BankVerificationStatus.Verified;
            VerifiedName = nameAtBank;
            NameMatchScore = nameMatchScore;
            VerifiedAt = now;
            FailureReason = null;
        }
        else
        {
            VerificationStatus = BankVerificationStatus.Failed;
            VerifiedName = nameAtBank;
            NameMatchScore = nameMatchScore;
            FailureReason = success ? "Account holder name does not match the customer name." : failureReason;
        }
    }
}

public sealed class Consent : Entity
{
    private Consent() { }

    public Guid CustomerId { get; private set; }
    public ConsentPurpose Purpose { get; private set; }
    public string ConsentTextVersion { get; private set; } = "";
    public DateTimeOffset GrantedAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public string? IpAddress { get; private set; }
    public string Channel { get; private set; } = "Web";

    internal static Consent Grant(Guid customerId, ConsentPurpose purpose, string version, DateTimeOffset now, string? ip) =>
        new() { CustomerId = customerId, Purpose = purpose, ConsentTextVersion = version, GrantedAt = now, IpAddress = ip };
}
