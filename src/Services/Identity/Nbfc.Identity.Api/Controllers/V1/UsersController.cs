using System.ComponentModel.DataAnnotations;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Web;
using Nbfc.Identity.Application.Auth;
using Nbfc.Identity.Application.Users;

namespace Nbfc.Identity.Api.Controllers.V1;

public sealed record CreateStaffRequest(
    [Required, StringLength(100, MinimumLength = 2)] string FullName,
    [Required, EmailAddress] string Email,
    [Required, RegularExpression(@"^[6-9]\d{9}$")] string Mobile,
    [Required, StringLength(100, MinimumLength = 8)] string Password,
    [Required] string Role);

public sealed record SetRolesRequest([Required, MinLength(1)] string[] Roles);

[ApiVersion(1)]
[Route("api/v{version:apiVersion}/users")]
[Authorize(Policy = Policies.Admin)]
public sealed class UsersController(UserAdminService admin, AuthService auth, ICurrentUser currentUser) : ApiControllerBase
{
    [HttpGet]
    public Task<PagedResult<UserDto>> List(string? search, string? role, int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        admin.ListAsync(search, role, page, pageSize, ct);

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => FromResult(await auth.GetUserAsync(id, ct));

    [HttpPost]
    public async Task<IActionResult> CreateStaff(CreateStaffRequest request, CancellationToken ct)
    {
        var result = await admin.CreateStaffAsync(
            new CreateStaffCommand(request.FullName, request.Email, request.Mobile, request.Password, request.Role), ct);
        return result.IsSuccess ? CreatedAtAction(nameof(Get), new { id = result.Value.Id, version = "1" }, result.Value) : Failure(result.Error!);
    }

    [HttpPut("{id:guid}/roles")]
    public async Task<IActionResult> SetRoles(Guid id, SetRolesRequest request, CancellationToken ct) =>
        FromResult(await admin.SetRolesAsync(id, request.Roles, ct));

    [HttpPost("{id:guid}/activate")]
    public async Task<IActionResult> Activate(Guid id, CancellationToken ct) =>
        FromResult(await admin.SetActiveAsync(id, true, currentUser.UserId, ct));

    [HttpPost("{id:guid}/deactivate")]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken ct) =>
        FromResult(await admin.SetActiveAsync(id, false, currentUser.UserId, ct));
}
