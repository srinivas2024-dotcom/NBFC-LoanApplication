using System.ComponentModel.DataAnnotations;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Web;
using Nbfc.Customers.Application.Kyc;
using Nbfc.Customers.Application.Profiles;
using Nbfc.Customers.Domain;

namespace Nbfc.Customers.Api.Controllers.V1;

public sealed record UpdateProfileRequest(
    [Required, StringLength(50)] string FirstName,
    [StringLength(50)] string? MiddleName,
    [Required, StringLength(50)] string LastName,
    [Required] DateOnly DateOfBirth,
    [Required] Gender Gender,
    [Required] OccupationType OccupationType,
    [Required, StringLength(200)] string Line1,
    [StringLength(200)] string? Line2,
    [Required, StringLength(100)] string City,
    [StringLength(100)] string? District,
    [Required, StringLength(3, MinimumLength = 2)] string StateCode,
    [Required, RegularExpression(@"^[1-9]\d{5}$")] string Pincode);

public sealed record SubmitKycRequest(
    [Required] string Pan,
    [Required] string AadhaarNumber,
    bool ConsentKyc,
    bool ConsentBureau,
    bool ConsentCommunication);

public sealed record AddBankAccountRequest(
    [Required, StringLength(100)] string AccountHolderName,
    [Required] string AccountNumber,
    [Required, RegularExpression("^[A-Za-z]{4}0[A-Za-z0-9]{6}$", ErrorMessage = "Invalid IFSC.")] string Ifsc,
    [Required, StringLength(100)] string BankName,
    BankAccountType AccountType = BankAccountType.Savings);

[ApiVersion(1)]
[Route("api/v{version:apiVersion}/customers")]
public sealed class CustomersController(CustomerService customers, KycService kyc, ICurrentUser currentUser) : ApiControllerBase
{
    // ---- Customer self-service ------------------------------------------------------------

    [HttpGet("me")]
    [Authorize(Policy = Policies.Customer)]
    public async Task<IActionResult> GetMe(CancellationToken ct) => FromResult(await customers.GetAsync(currentUser.UserId, ct));

    [HttpPut("me/profile")]
    [Authorize(Policy = Policies.Customer)]
    public async Task<IActionResult> UpdateProfile(UpdateProfileRequest r, CancellationToken ct) =>
        FromResult(await customers.UpdateProfileAsync(currentUser.UserId, new UpdateProfileCommand(
            r.FirstName, r.MiddleName, r.LastName, r.DateOfBirth, r.Gender, r.OccupationType,
            r.Line1, r.Line2, r.City, r.District, r.StateCode, r.Pincode), ct));

    /// <summary>Submits PAN + Aadhaar (Aadhaar goes to the vault; only a token and last 4 digits are kept) and consents.</summary>
    [HttpPost("me/kyc")]
    [Authorize(Policy = Policies.Customer)]
    public async Task<IActionResult> SubmitKyc(SubmitKycRequest r, CancellationToken ct) =>
        FromResult(await customers.SubmitKycDetailsAsync(currentUser.UserId,
            new SubmitKycDetailsCommand(r.Pan, r.AadhaarNumber, r.ConsentKyc, r.ConsentBureau, r.ConsentCommunication), ct));

    /// <summary>Runs KYC now (it also runs automatically when a loan application is submitted).</summary>
    [HttpPost("me/kyc/verify")]
    [Authorize(Policy = Policies.Customer)]
    public async Task<IActionResult> VerifyKyc(CancellationToken ct)
    {
        var status = await kyc.VerifyAsync(currentUser.UserId, null, KycTrigger.Customer, ct);
        return Ok(new { status = status.ToString() });
    }

    /// <summary>The caller's latest KYC case with every check result (PAN, Aadhaar, CKYC, name match, age).</summary>
    [HttpGet("me/kyc/latest")]
    [Authorize(Policy = Policies.Customer)]
    public async Task<IActionResult> LatestKyc(Guid? applicationId, CancellationToken ct) =>
        FromResult(await kyc.LatestForCustomerAsync(currentUser.UserId, applicationId, ct));

    [HttpGet("me/bank-accounts")]
    [Authorize(Policy = Policies.Customer)]
    public Task<IReadOnlyList<BankAccountDto>> MyBankAccounts(CancellationToken ct) => customers.ListBankAccountsAsync(currentUser.UserId, ct);

    [HttpPost("me/bank-accounts")]
    [Authorize(Policy = Policies.Customer)]
    public async Task<IActionResult> AddBankAccount(AddBankAccountRequest r, CancellationToken ct) =>
        FromResult(await customers.AddBankAccountAsync(currentUser.UserId,
            new AddBankAccountCommand(r.AccountHolderName, r.AccountNumber, r.Ifsc, r.BankName, r.AccountType), ct));

    [HttpPost("me/bank-accounts/{accountId:guid}/primary")]
    [Authorize(Policy = Policies.Customer)]
    public async Task<IActionResult> SetPrimary(Guid accountId, CancellationToken ct) =>
        FromResult(await customers.SetPrimaryAccountAsync(currentUser.UserId, accountId, ct));

    // ---- Staff ------------------------------------------------------------------------------

    [HttpGet]
    [Authorize(Policy = Policies.Staff)]
    public Task<PagedResult<CustomerDto>> Search(string? search, string? kycStatus, int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        customers.SearchAsync(search, kycStatus, page, pageSize, ct);

    [HttpGet("{id:guid}")]
    [Authorize(Policy = Policies.Staff)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => FromResult(await customers.GetAsync(id, ct));

    [HttpGet("{id:guid}/bank-accounts")]
    [Authorize(Policy = Policies.Staff)]
    public Task<IReadOnlyList<BankAccountDto>> BankAccounts(Guid id, CancellationToken ct) => customers.ListBankAccountsAsync(id, ct);
}
