using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Domain;
using Nbfc.Identity.Application.Auth;
using Nbfc.Identity.Domain;

namespace Nbfc.Identity.Application.Users;

public sealed record CreateStaffCommand(string FullName, string Email, string Mobile, string Password, string Role);

/// <summary>Admin-only user management. Customers self-register; staff accounts are created here.</summary>
public sealed class UserAdminService(UserManager<User> users, IIdentityDbContext db, TimeProvider clock)
{
    private static readonly string[] StaffRoles = [Roles.LoanOfficer, Roles.CreditManager, Roles.Admin];

    public async Task<PagedResult<UserDto>> ListAsync(string? search, string? role, int page, int pageSize, CancellationToken ct)
    {
        var query = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToUpperInvariant();
            query = query.Where(u => u.NormalizedEmail!.Contains(s) || u.FullName.ToUpper().Contains(s) || u.PhoneNumber!.Contains(s));
        }

        if (!string.IsNullOrWhiteSpace(role))
        {
            var inRole = await users.GetUsersInRoleAsync(role);
            var ids = inRole.Select(u => u.Id).ToList();
            query = query.Where(u => ids.Contains(u.Id));
        }

        var paged = await query.OrderByDescending(u => u.CreatedAt).ToPagedAsync(page, pageSize, ct);
        var items = new List<UserDto>(paged.Items.Count);
        foreach (var u in paged.Items) items.Add(AuthService.ToDto(u, (await users.GetRolesAsync(u)).ToArray()));
        return new PagedResult<UserDto>(items, paged.Page, paged.PageSize, paged.TotalCount);
    }

    public async Task<Result<UserDto>> CreateStaffAsync(CreateStaffCommand cmd, CancellationToken ct)
    {
        if (!StaffRoles.Contains(cmd.Role)) return Error.Validation("role.invalid", $"Role must be one of: {string.Join(", ", StaffRoles)}.");
        if (!IndianMobile.IsValid(cmd.Mobile)) return Error.Validation("mobile.invalid", "Enter a valid 10-digit Indian mobile number.");

        var user = new User
        {
            UserName = cmd.Email,
            Email = cmd.Email,
            EmailConfirmed = true,
            PhoneNumber = cmd.Mobile,
            FullName = cmd.FullName.Trim(),
            UserType = UserType.Staff,
            CreatedAt = clock.GetUtcNow(),
        };

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var created = await users.CreateAsync(user, cmd.Password);
        if (!created.Succeeded) return AuthService.ToError(created);
        await users.AddToRoleAsync(user, cmd.Role);
        await tx.CommitAsync(ct);
        return AuthService.ToDto(user, [cmd.Role]);
    }

    public async Task<Result<UserDto>> SetRolesAsync(Guid userId, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return Error.NotFound("User");
        if (user.UserType != UserType.Staff) return Error.Validation("user.not_staff", "Roles can only be changed for staff accounts.");
        if (roles.Count == 0 || roles.Any(r => !StaffRoles.Contains(r)))
            return Error.Validation("role.invalid", $"Roles must be from: {string.Join(", ", StaffRoles)}.");

        var current = await users.GetRolesAsync(user);
        await users.RemoveFromRolesAsync(user, current.Except(roles));
        await users.AddToRolesAsync(user, roles.Except(current));
        await RevokeSessionsAsync(user.Id, ct); // new roles take effect at next sign-in
        return AuthService.ToDto(user, roles);
    }

    public async Task<Result> SetActiveAsync(Guid userId, bool active, Guid actingUserId, CancellationToken ct)
    {
        if (userId == actingUserId && !active) return Error.Validation("user.self_deactivate", "You cannot deactivate your own account.");
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return Error.NotFound("User");

        user.IsActive = active;
        await users.UpdateAsync(user);
        if (!active) await RevokeSessionsAsync(user.Id, ct);
        return Result.Success();
    }

    private async Task RevokeSessionsAsync(Guid userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var tokens = await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null).ToListAsync(ct);
        foreach (var t in tokens) t.Revoke(RevocationReason.Deactivated, now);
        await db.SaveChangesAsync(ct);
    }
}
