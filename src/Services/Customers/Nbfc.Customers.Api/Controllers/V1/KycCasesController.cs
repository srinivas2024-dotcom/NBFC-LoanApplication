using System.ComponentModel.DataAnnotations;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Web;
using Nbfc.Customers.Application.Kyc;

namespace Nbfc.Customers.Api.Controllers.V1;

public sealed record KycDecisionRequest(bool Approve, [Required, StringLength(500, MinimumLength = 5)] string Reason);

/// <summary>Manual KYC queue: cases the automated checks could not settle.</summary>
[ApiVersion(1)]
[Route("api/v{version:apiVersion}/kyc/cases")]
[Authorize(Policy = Policies.Staff)]
public sealed class KycCasesController(KycService kyc, ICurrentUser currentUser) : ApiControllerBase
{
    [HttpGet]
    public Task<PagedResult<KycCaseDto>> List(string? status = "ManualReview", int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        kyc.ListCasesAsync(status, page, pageSize, ct);

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => FromResult(await kyc.GetCaseAsync(id, ct));

    [HttpPost("{id:guid}/decision")]
    [Authorize(Policy = Policies.LoanOfficer)]
    public async Task<IActionResult> Decide(Guid id, KycDecisionRequest request, CancellationToken ct) =>
        FromResult(await kyc.DecideAsync(id, request.Approve, request.Reason, currentUser.UserId, ct));
}
