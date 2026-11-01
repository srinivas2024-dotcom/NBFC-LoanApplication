using Microsoft.EntityFrameworkCore;

namespace Nbfc.BuildingBlocks.Application;

public static class Roles
{
    public const string Customer = "Customer";
    public const string LoanOfficer = "LoanOfficer";
    public const string CreditManager = "CreditManager";
    public const string Admin = "Admin";
    public const string Service = "Service";

    public static readonly string[] Staff = [LoanOfficer, CreditManager, Admin];
    public static readonly string[] All = [Customer, LoanOfficer, CreditManager, Admin];
}

public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    Guid UserId { get; }
    string? Name { get; }
    string? IpAddress { get; }
    bool IsInRole(string role);
    bool IsStaff => Roles.Staff.Any(IsInRole);
}

/// <summary>Human-readable numbers backed by PostgreSQL sequences, e.g. LA-2026-000045.</summary>
public interface IBusinessNumberGenerator
{
    Task<string> NextAsync(string prefix, string sequenceName, CancellationToken ct);
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public static class PagingExtensions
{
    public static async Task<PagedResult<T>> ToPagedAsync<T>(this IQueryable<T> query, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var total = await query.CountAsync(ct);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<T>(items, page, pageSize, total);
    }
}
