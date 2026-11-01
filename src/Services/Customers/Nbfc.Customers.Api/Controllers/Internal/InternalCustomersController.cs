using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nbfc.BuildingBlocks.Web;
using Nbfc.Customers.Application.Profiles;

namespace Nbfc.Customers.Api.Controllers.Internal;

/// <summary>
/// Service-to-service endpoints. Not routed by the gateway; callers need a client-credentials token with
/// scope customers.read. Full account numbers are only ever returned here.
/// </summary>
[ApiVersion(1)]
[Route("internal/v{version:apiVersion}/customers")]
[Authorize(Policy = Policies.InternalCustomersRead)]
public sealed class InternalCustomersController(CustomerService customers) : ApiControllerBase
{
    [HttpGet("{id:guid}/summary")]
    public async Task<IActionResult> Summary(Guid id, CancellationToken ct) => FromResult(await customers.GetSummaryAsync(id, ct));

    [HttpGet("{id:guid}/beneficiary")]
    public async Task<IActionResult> Beneficiary(Guid id, CancellationToken ct) => FromResult(await customers.GetBeneficiaryAsync(id, ct));
}
