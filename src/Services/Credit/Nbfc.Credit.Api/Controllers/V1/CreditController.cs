using System.ComponentModel.DataAnnotations;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Web;
using Nbfc.Credit.Application;

namespace Nbfc.Credit.Api.Controllers.V1;

public sealed record RecommendRequest(bool Recommend, [Required, StringLength(1000, MinimumLength = 5)] string Remarks);

public sealed record DecisionRequest(
    bool Approve,
    [Range(1, 100_000_000)] decimal? Amount,
    [Range(1, 36)] decimal? InterestRate,
    [Range(1, 360)] int? TenureMonths,
    [StringLength(1000)] string? Conditions,
    [Required, StringLength(1000, MinimumLength = 5)] string Remarks);

public sealed record AuthorityLimitRequest([Range(1, 1_000_000_000)] decimal MaxAmount, [Required, RegularExpression("^[A-Ea-e]$")] string MaxRiskGrade, bool IsActive);

/// <summary>Officer review queue and credit approvals.</summary>
[ApiVersion(1)]
[Route("api/v{version:apiVersion}/credit/review-tasks")]
[Authorize(Policy = Policies.Underwriter)]
public sealed class ReviewTasksController(UnderwritingService underwriting) : ApiControllerBase
{
    /// <summary>Open/claimed tasks for the caller's stage (Loan Officer → OfficerReview, Credit Manager → CreditApproval).</summary>
    [HttpGet]
    public Task<PagedResult<ReviewTaskDto>> Queue(string? stage, string? status, bool mine = false, int page = 1, int pageSize = 20,
        CancellationToken ct = default) => underwriting.QueueAsync(stage, status, mine, page, pageSize, ct);

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => FromResult(await underwriting.GetAsync(id, ct));

    [HttpPost("{id:guid}/claim")]
    public async Task<IActionResult> Claim(Guid id, CancellationToken ct) => FromResult(await underwriting.ClaimAsync(id, ct));

    [HttpPost("{id:guid}/recommend")]
    [Authorize(Policy = Policies.LoanOfficer)]
    public async Task<IActionResult> Recommend(Guid id, RecommendRequest r, CancellationToken ct) =>
        FromResult(await underwriting.RecommendAsync(id, new RecommendCommand(r.Recommend, r.Remarks), ct));

    [HttpPost("{id:guid}/decision")]
    [Authorize(Policy = Policies.CreditManager)]
    public async Task<IActionResult> Decide(Guid id, DecisionRequest r, CancellationToken ct) =>
        FromResult(await underwriting.DecideAsync(id, new DecideCommand(r.Approve, r.Amount, r.InterestRate, r.TenureMonths, r.Conditions, r.Remarks), ct));
}

/// <summary>The applicant's view of the credit bureau check on their own application.</summary>
[ApiVersion(1)]
[Route("api/v{version:apiVersion}/credit/my-assessments")]
[Authorize(Policy = Policies.Customer)]
public sealed class MyAssessmentsController(AssessmentService assessments, ICurrentUser currentUser) : ApiControllerBase
{
    [HttpGet("{applicationId:guid}")]
    public async Task<IActionResult> Get(Guid applicationId, CancellationToken ct) =>
        FromResult(await assessments.GetForCustomerAsync(applicationId, currentUser.UserId, ct));
}

[ApiVersion(1)]
[Route("api/v{version:apiVersion}/credit")]
[Authorize(Policy = Policies.Staff)]
public sealed class CreditController(AssessmentService assessments, UnderwritingService underwriting) : ApiControllerBase
{
    [HttpGet("assessments/{applicationId:guid}")]
    public async Task<IActionResult> Assessment(Guid applicationId, CancellationToken ct) =>
        FromResult(await assessments.GetByApplicationAsync(applicationId, ct));

    [HttpGet("exposure/{customerId:guid}")]
    public Task<ExposureDto> Exposure(Guid customerId, CancellationToken ct) => underwriting.ExposureAsync(customerId, ct);

    [HttpGet("authority-limits")]
    public Task<IReadOnlyList<AuthorityLimitDto>> AuthorityLimits(CancellationToken ct) => underwriting.AuthorityLimitsAsync(ct);

    [HttpPut("authority-limits/{id:guid}")]
    [Authorize(Policy = Policies.Admin)]
    public async Task<IActionResult> UpdateAuthorityLimit(Guid id, AuthorityLimitRequest r, CancellationToken ct) =>
        FromResult(await underwriting.UpdateAuthorityLimitAsync(id, r.MaxAmount, r.MaxRiskGrade, r.IsActive, ct));
}
