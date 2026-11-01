using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Nbfc.Identity.Domain;

namespace Nbfc.Identity.Application;

public interface IIdentityDbContext
{
    DbSet<User> Users { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<LoginAudit> LoginAudits { get; }
    DbSet<ServiceClient> ServiceClients { get; }
    DatabaseFacade Database { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

public sealed record IssuedToken(string Token, DateTimeOffset ExpiresAt);

public interface ITokenIssuer
{
    Task<IssuedToken> IssueUserTokenAsync(User user, IReadOnlyCollection<string> roles, CancellationToken ct);
    Task<IssuedToken> IssueServiceTokenAsync(ServiceClient client, CancellationToken ct);
}

public sealed class TokenLifetimeOptions
{
    public int AccessTokenMinutes { get; set; } = 15;
    public int CustomerRefreshTokenDays { get; set; } = 7;
    public int StaffRefreshTokenHours { get; set; } = 12;
    public int ServiceTokenMinutes { get; set; } = 30;
}
