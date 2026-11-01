using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Web;
using Nbfc.Disbursements.Application;

namespace Nbfc.Disbursements.Api.Controllers.V1;

/// <summary>Loan accounts, payouts and EMI schedules. Customers see their own; staff see all.</summary>
[ApiVersion(1)]
[Route("api/v{version:apiVersion}/disbursements/loan-accounts")]
public sealed class LoanAccountsController(DisbursementService disbursements, ICurrentUser currentUser) : ApiControllerBase
{
    [HttpGet("mine")]
    [Authorize(Policy = Policies.Customer)]
    public Task<IReadOnlyList<LoanAccountDto>> Mine(CancellationToken ct) => disbursements.MineAsync(currentUser.UserId, ct);

    [HttpGet]
    [Authorize(Policy = Policies.Staff)]
    public Task<PagedResult<LoanAccountDto>> List(string? status, int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        disbursements.ListAsync(status, page, pageSize, ct);

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => FromResult(await disbursements.GetAsync(id, ct));

    [HttpGet("by-application/{applicationId:guid}")]
    public async Task<IActionResult> ByApplication(Guid applicationId, CancellationToken ct) =>
        FromResult(await disbursements.GetByApplicationAsync(applicationId, ct));

    [HttpGet("{id:guid}/schedule")]
    public async Task<IActionResult> Schedule(Guid id, CancellationToken ct) => FromResult(await disbursements.ScheduleAsync(id, ct));
}
