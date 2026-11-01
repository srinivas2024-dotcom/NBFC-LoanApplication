using Microsoft.AspNetCore.Identity;
using Nbfc.BuildingBlocks.Domain;

namespace Nbfc.Identity.Domain;

public enum UserType { Customer, Staff }

public sealed class User : IdentityUser<Guid>
{
    public User() => Id = Guid.CreateVersion7();

    public string FullName { get; set; } = "";
    public UserType UserType { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
}

public sealed class Role : IdentityRole<Guid>
{
    public Role() => Id = Guid.CreateVersion7();
    public Role(string name) : this() => Name = name;
}

public enum RevocationReason { Rotated, Reuse, Logout, Deactivated }

public sealed class RefreshToken : Entity
{
    private RefreshToken() { }

    public Guid UserId { get; private init; }
    public byte[] TokenHash { get; private init; } = [];
    public Guid FamilyId { get; private init; }
    public DateTimeOffset CreatedAt { get; private init; }
    public DateTimeOffset ExpiresAt { get; private init; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public RevocationReason? RevokedReason { get; private set; }
    public Guid? ReplacedById { get; private set; }
    public string? CreatedByIp { get; private init; }
    public string? UserAgent { get; private init; }

    public static RefreshToken Create(Guid userId, byte[] tokenHash, Guid familyId, DateTimeOffset now, TimeSpan lifetime, string? ip, string? userAgent) =>
        new()
        {
            UserId = userId,
            TokenHash = tokenHash,
            FamilyId = familyId,
            CreatedAt = now,
            ExpiresAt = now + lifetime,
            CreatedByIp = ip,
            UserAgent = userAgent?.Length > 300 ? userAgent[..300] : userAgent,
        };

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && now < ExpiresAt;

    public void Revoke(RevocationReason reason, DateTimeOffset now, Guid? replacedBy = null)
    {
        if (RevokedAt is not null) return;
        RevokedAt = now;
        RevokedReason = reason;
        ReplacedById = replacedBy;
    }
}

public sealed class LoginAudit
{
    public long Id { get; init; }
    public Guid? UserId { get; init; }
    public required string UserName { get; init; }
    public bool Succeeded { get; init; }
    public string? FailureReason { get; init; }
    public string? IpAddress { get; init; }
    public string? UserAgent { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
}

public sealed class SigningKey
{
    public required string Kid { get; init; }
    public string Algorithm { get; init; } = "RS256";
    public required byte[] PrivateKeyProtected { get; init; }
    public required string PublicKeyJwk { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ActivatesAt { get; init; }
    public DateTimeOffset RetiresAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
}

/// <summary>Another NBFC service allowed to obtain tokens with the client-credentials flow.</summary>
public sealed class ServiceClient : Entity
{
    public required string ClientId { get; init; }
    public string SecretHash { get; set; } = "";
    public required string AllowedScopes { get; set; }
    public bool IsActive { get; set; } = true;
}
