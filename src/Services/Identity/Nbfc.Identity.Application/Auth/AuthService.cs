using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Domain;
using Nbfc.BuildingBlocks.Messaging;
using Nbfc.Contracts.Identity;
using Nbfc.Identity.Domain;

namespace Nbfc.Identity.Application.Auth;

public sealed record RegisterCommand(string FullName, string Email, string Mobile, string Password);
public sealed record UserDto(Guid Id, string FullName, string Email, string? Mobile, string UserType, IReadOnlyCollection<string> Roles, bool IsActive);
public sealed record AuthResult(string AccessToken, int ExpiresIn, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt, UserDto User);
public sealed record ServiceTokenResult(string AccessToken, int ExpiresIn);
public sealed record ClientInfo(string? IpAddress, string? UserAgent);

public sealed class AuthService(
    UserManager<User> users,
    IIdentityDbContext db,
    ITokenIssuer tokens,
    IMessagePublisher publisher,
    IPasswordHasher<ServiceClient> clientSecretHasher,
    IOptions<TokenLifetimeOptions> lifetimes,
    TimeProvider clock)
{
    private static readonly Error InvalidCredentials = Error.Unauthorized("Invalid email or password.");
    private static readonly Error InvalidRefresh = Error.Unauthorized("Session expired. Please sign in again.");

    public async Task<Result<UserDto>> RegisterAsync(RegisterCommand cmd, CancellationToken ct)
    {
        if (!IndianMobile.IsValid(cmd.Mobile))
            return Error.Validation("mobile.invalid", "Enter a valid 10-digit Indian mobile number.");
        if (await db.Users.AnyAsync(u => u.PhoneNumber == cmd.Mobile, ct))
            return Error.Conflict("mobile.taken", "This mobile number is already registered.");

        var user = new User
        {
            UserName = cmd.Email,
            Email = cmd.Email,
            PhoneNumber = cmd.Mobile,
            FullName = cmd.FullName.Trim(),
            UserType = UserType.Customer,
            CreatedAt = clock.GetUtcNow(),
        };

        // UserManager saves on every call, so one explicit transaction covers user, role and outbox row.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var created = await users.CreateAsync(user, cmd.Password);
        if (!created.Succeeded) return ToError(created);
        await users.AddToRoleAsync(user, Roles.Customer);

        publisher.Publish(new UserRegistered(user.Id, user.FullName, user.Email!, user.PhoneNumber!, nameof(UserType.Customer)), user.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ToDto(user, [Roles.Customer]);
    }

    public async Task<Result<AuthResult>> LoginAsync(string email, string password, ClientInfo client, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            await AuditAsync(null, email, false, "unknown_user", client, ct);
            return InvalidCredentials;
        }

        if (!user.IsActive)
        {
            await AuditAsync(user.Id, email, false, "inactive", client, ct);
            return Error.Unauthorized("This account has been deactivated.");
        }

        if (await users.IsLockedOutAsync(user))
        {
            await AuditAsync(user.Id, email, false, "locked_out", client, ct);
            return Error.Unauthorized("Too many failed attempts. Try again in 15 minutes.");
        }

        if (!await users.CheckPasswordAsync(user, password))
        {
            await users.AccessFailedAsync(user);
            await AuditAsync(user.Id, email, false, "bad_password", client, ct);
            return InvalidCredentials;
        }

        await users.ResetAccessFailedCountAsync(user);
        user.LastLoginAt = clock.GetUtcNow();
        await AuditAsync(user.Id, email, true, null, client, ct, save: false);
        return await IssueAsync(user, familyId: Guid.CreateVersion7(), client, ct);
    }

    /// <summary>Rotates the refresh token. Presenting an already-rotated token revokes the whole family (theft detection).</summary>
    public async Task<Result<AuthResult>> RefreshAsync(string rawToken, ClientInfo client, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var hash = HashToken(rawToken);
        var token = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is null) return InvalidRefresh;

        if (token.RevokedReason == RevocationReason.Rotated)
        {
            await RevokeFamilyAsync(token.FamilyId, RevocationReason.Reuse, ct);
            return InvalidRefresh;
        }

        if (!token.IsActive(now)) return InvalidRefresh;

        var user = await users.FindByIdAsync(token.UserId.ToString());
        if (user is not { IsActive: true }) return InvalidRefresh;

        var result = await IssueAsync(user, token.FamilyId, client, ct, previous: token);
        return result;
    }

    public async Task LogoutAsync(string? rawToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(rawToken)) return;
        var hash = HashToken(rawToken);
        var token = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is not null) await RevokeFamilyAsync(token.FamilyId, RevocationReason.Logout, ct);
    }

    public async Task<Result<ServiceTokenResult>> IssueServiceTokenAsync(string clientId, string clientSecret, CancellationToken ct)
    {
        var client = await db.ServiceClients.SingleOrDefaultAsync(c => c.ClientId == clientId && c.IsActive, ct);
        if (client is null || clientSecretHasher.VerifyHashedPassword(client, client.SecretHash, clientSecret) == PasswordVerificationResult.Failed)
            return Error.Unauthorized("Invalid client credentials.");

        var issued = await tokens.IssueServiceTokenAsync(client, ct);
        return new ServiceTokenResult(issued.Token, (int)(issued.ExpiresAt - clock.GetUtcNow()).TotalSeconds);
    }

    public async Task<Result<UserDto>> GetUserAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return Error.NotFound("User");
        return ToDto(user, (await users.GetRolesAsync(user)).ToArray());
    }

    private async Task<Result<AuthResult>> IssueAsync(User user, Guid familyId, ClientInfo client, CancellationToken ct, RefreshToken? previous = null)
    {
        var now = clock.GetUtcNow();
        var roles = (await users.GetRolesAsync(user)).ToArray();
        var access = await tokens.IssueUserTokenAsync(user, roles, ct);

        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var lifetime = user.UserType == UserType.Staff
            ? TimeSpan.FromHours(lifetimes.Value.StaffRefreshTokenHours)
            : TimeSpan.FromDays(lifetimes.Value.CustomerRefreshTokenDays);
        var refresh = RefreshToken.Create(user.Id, HashToken(raw), familyId, now, lifetime, client.IpAddress, client.UserAgent);
        db.RefreshTokens.Add(refresh);
        previous?.Revoke(RevocationReason.Rotated, now, refresh.Id);

        await db.SaveChangesAsync(ct);
        return new AuthResult(access.Token, (int)(access.ExpiresAt - now).TotalSeconds, raw, refresh.ExpiresAt, ToDto(user, roles));
    }

    private async Task RevokeFamilyAsync(Guid familyId, RevocationReason reason, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var family = await db.RefreshTokens.Where(t => t.FamilyId == familyId && t.RevokedAt == null).ToListAsync(ct);
        foreach (var t in family) t.Revoke(reason, now);
        await db.SaveChangesAsync(ct);
    }

    private async Task AuditAsync(Guid? userId, string userName, bool ok, string? reason, ClientInfo client, CancellationToken ct, bool save = true)
    {
        db.LoginAudits.Add(new LoginAudit
        {
            UserId = userId,
            UserName = userName.Length > 256 ? userName[..256] : userName,
            Succeeded = ok,
            FailureReason = reason,
            IpAddress = client.IpAddress,
            UserAgent = client.UserAgent?.Length > 300 ? client.UserAgent[..300] : client.UserAgent,
            OccurredAt = clock.GetUtcNow(),
        });
        if (save) await db.SaveChangesAsync(ct);
    }

    internal static byte[] HashToken(string raw) => SHA256.HashData(Encoding.UTF8.GetBytes(raw));

    internal static UserDto ToDto(User u, IReadOnlyCollection<string> roles) =>
        new(u.Id, u.FullName, u.Email!, u.PhoneNumber, u.UserType.ToString(), roles, u.IsActive);

    internal static Error ToError(IdentityResult result)
    {
        var first = result.Errors.First();
        return first.Code is "DuplicateUserName" or "DuplicateEmail"
            ? Error.Conflict("email.taken", "This email is already registered.")
            : Error.Validation($"identity.{first.Code}", string.Join(" ", result.Errors.Select(e => e.Description)));
    }
}

public static class IndianMobile
{
    public static bool IsValid(string mobile) =>
        mobile.Length == 10 && mobile[0] is >= '6' and <= '9' && mobile.All(char.IsAsciiDigit);
}
