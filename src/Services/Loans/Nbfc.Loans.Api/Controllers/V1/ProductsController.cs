using System.ComponentModel.DataAnnotations;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Domain.Finance;
using Nbfc.BuildingBlocks.Web;
using Nbfc.Loans.Application;
using Nbfc.Loans.Application.Applications;
using Nbfc.Loans.Application.Products;
using Nbfc.Loans.Domain;

namespace Nbfc.Loans.Api.Controllers.V1;

public sealed record SaveProductRequest(
    [Required, StringLength(10)] string Code,
    [Required, StringLength(100)] string Name,
    ProductType ProductType,
    decimal MinAmount, decimal MaxAmount, int MinTenureMonths, int MaxTenureMonths,
    decimal MinRateAnnual, decimal MaxRateAnnual, decimal ProcessingFeePct, decimal ProcessingFeeMin,
    decimal? MaxFoirPct, decimal? MaxLtvPct,
    [Required, MinLength(1)] RepaymentType[] RepaymentTypes,
    bool IsActive = true)
{
    public SaveProductCommand ToCommand() => new(Code, Name, ProductType, MinAmount, MaxAmount, MinTenureMonths, MaxTenureMonths,
        MinRateAnnual, MaxRateAnnual, ProcessingFeePct, ProcessingFeeMin, MaxFoirPct, MaxLtvPct, RepaymentTypes, IsActive);
}

[ApiVersion(1)]
[Route("api/v{version:apiVersion}/loans")]
public sealed class ProductsController(ProductService products, ApplicationService applications) : ApiControllerBase
{
    [AllowAnonymous]
    [HttpGet("products")]
    public Task<IReadOnlyList<ProductDto>> List(CancellationToken ct) => products.ListAsync(includeInactive: false, ct);

    [HttpGet("products/all")]
    [Authorize(Policy = Policies.Admin)]
    public Task<IReadOnlyList<ProductDto>> ListAll(CancellationToken ct) => products.ListAsync(includeInactive: true, ct);

    [AllowAnonymous]
    [HttpGet("emi-quote")]
    public IActionResult Quote(decimal amount, decimal rate, int tenureMonths) => FromResult(ProductService.Quote(amount, rate, tenureMonths));

    [HttpPost("products")]
    [Authorize(Policy = Policies.Admin)]
    public async Task<IActionResult> Create(SaveProductRequest r, CancellationToken ct) => FromResult(await products.CreateAsync(r.ToCommand(), ct));

    [HttpPut("products/{code}")]
    [Authorize(Policy = Policies.Admin)]
    public async Task<IActionResult> Update(string code, SaveProductRequest r, CancellationToken ct) =>
        FromResult(await products.UpdateAsync(code, r.ToCommand(), ct));

    [HttpGet("dashboard")]
    [Authorize(Roles = $"{Roles.Admin},{Roles.CreditManager}")]
    public Task<DashboardDto> Dashboard(CancellationToken ct) => applications.DashboardAsync(ct);
}
