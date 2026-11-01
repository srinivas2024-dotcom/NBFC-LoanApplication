using System.ComponentModel.DataAnnotations;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Domain.Finance;
using Nbfc.BuildingBlocks.Web;
using Nbfc.Loans.Application;
using Nbfc.Loans.Application.Applications;
using Nbfc.Loans.Domain;

namespace Nbfc.Loans.Api.Controllers.V1;

public sealed record ApplicantRequest(
    [Required] EmploymentType EmploymentType,
    [StringLength(150)] string? EmployerName,
    [StringLength(150)] string? BusinessName,
    [Range(0, 1200)] int? BusinessVintageMonths,
    [RegularExpression(@"^\d{2}[A-Z]{5}\d{4}[A-Z][1-9A-Z]Z[0-9A-Z]$", ErrorMessage = "Invalid GSTIN.")] string? Gstin,
    [Range(0, 100_000_000)] decimal MonthlyIncome,
    [Range(0, 100_000_000)] decimal MonthlyObligations,
    [Range(0, 10_000_000_000)] decimal? AnnualTurnover,
    [Required] ResidenceType ResidenceType,
    [Range(0, 100)] int YearsAtResidence);

public sealed record CreateApplicationRequest(
    [Required, StringLength(10)] string ProductCode,
    [Range(1, 100_000_000)] decimal Amount,
    [Range(1, 360)] int TenureMonths,
    RepaymentType RepaymentType,
    [Required, StringLength(300, MinimumLength = 3)] string Purpose,
    [Required] ApplicantRequest Applicant);

public sealed record GoldItemRequest(
    GoldItemType ItemType, [Range(1, 100)] int Quantity, [Range(0.001, 10000)] decimal GrossWeightGrams,
    [Range(0.001, 10000)] decimal NetWeightGrams, [Range(18, 24)] decimal PurityKarat);

public sealed record GoldValuationRequest(
    [Required, MinLength(1)] GoldItemRequest[] Items, [Range(1, 100000)] decimal RatePerGram22K, [Required, StringLength(10)] string BranchCode);

public sealed record DeclineSanctionRequest([Required, StringLength(300, MinimumLength = 3)] string Reason);

[ApiVersion(1)]
[Route("api/v{version:apiVersion}/loans/applications")]
public sealed class ApplicationsController(ApplicationService applications, ICurrentUser currentUser) : ApiControllerBase
{
    [HttpPost]
    [Authorize(Policy = Policies.Customer)]
    public async Task<IActionResult> Create(CreateApplicationRequest r, CancellationToken ct)
    {
        var a = r.Applicant;
        var result = await applications.CreateAsync(currentUser.UserId, new CreateApplicationCommand(
            r.ProductCode, r.Amount, r.TenureMonths, r.RepaymentType, r.Purpose,
            new ApplicantDetails
            {
                EmploymentType = a.EmploymentType,
                EmployerName = a.EmployerName,
                BusinessName = a.BusinessName,
                BusinessVintageMonths = a.BusinessVintageMonths,
                Gstin = a.Gstin,
                MonthlyIncome = a.MonthlyIncome,
                MonthlyObligations = a.MonthlyObligations,
                AnnualTurnover = a.AnnualTurnover,
                ResidenceType = a.ResidenceType,
                YearsAtResidence = a.YearsAtResidence,
            }), ct);
        return result.IsSuccess
            ? CreatedAtAction(nameof(Get), new { id = result.Value.Summary.Id, version = "1" }, result.Value)
            : Failure(result.Error!);
    }

    [HttpPost("{id:guid}/submit")]
    [Authorize(Policy = Policies.Customer)]
    public async Task<IActionResult> Submit(Guid id, CancellationToken ct) => FromResult(await applications.SubmitAsync(id, currentUser.UserId, ct));

    [HttpPost("{id:guid}/withdraw")]
    [Authorize(Policy = Policies.Customer)]
    public async Task<IActionResult> Withdraw(Guid id, CancellationToken ct) => FromResult(await applications.WithdrawAsync(id, currentUser.UserId, ct));

    [HttpGet("mine")]
    [Authorize(Policy = Policies.Customer)]
    public Task<IReadOnlyList<ApplicationSummaryDto>> Mine(CancellationToken ct) => applications.ListMineAsync(currentUser.UserId, ct);

    [HttpGet]
    [Authorize(Policy = Policies.Staff)]
    public Task<PagedResult<ApplicationSummaryDto>> List(string? status, string? productCode, string? search, int page = 1, int pageSize = 20,
        CancellationToken ct = default) => applications.ListAsync(status, productCode, search, page, pageSize, ct);

    /// <summary>Customers see only their own applications; staff see all.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => FromResult(await applications.GetAsync(id, ct));

    [HttpPost("{id:guid}/gold-valuation")]
    [Authorize(Policy = Policies.LoanOfficer)]
    public async Task<IActionResult> GoldValuation(Guid id, GoldValuationRequest r, CancellationToken ct) =>
        FromResult(await applications.RecordGoldValuationAsync(id, new GoldValuationCommand(
            r.Items.Select(i => new GoldItemInput(i.ItemType, i.Quantity, i.GrossWeightGrams, i.NetWeightGrams, i.PurityKarat)).ToList(),
            r.RatePerGram22K, r.BranchCode), ct));

    /// <summary>Customer accepts the sanction after reviewing the Key Fact Statement (APR, fees, total cost).</summary>
    [HttpPost("{id:guid}/sanction/accept")]
    [Authorize(Policy = Policies.Customer)]
    public async Task<IActionResult> AcceptSanction(Guid id, CancellationToken ct) =>
        FromResult(await applications.AcceptSanctionAsync(id, currentUser.UserId, ct));

    [HttpPost("{id:guid}/sanction/decline")]
    [Authorize(Policy = Policies.Customer)]
    public async Task<IActionResult> DeclineSanction(Guid id, DeclineSanctionRequest r, CancellationToken ct) =>
        FromResult(await applications.DeclineSanctionAsync(id, currentUser.UserId, r.Reason, ct));
}
