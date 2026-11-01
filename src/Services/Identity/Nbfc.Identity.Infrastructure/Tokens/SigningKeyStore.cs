using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Nbfc.BuildingBlocks.Application;
using Nbfc.Identity.Domain;
using Nbfc.Identity.Infrastructure.Persistence;

namespace Nbfc.Identity.Infrastructure.Tokens;

/// <summary>
/// RSA signing keys stored encrypted in identity_db. A key signs for 90 days, then stays in the JWKS for one
/// more day so tokens issued just before rotation still validate. A new key is created automatically.
/// </summary>
public sealed class SigningKeyStore(IServiceScopeFactory scopes, IPiiProtector protector, TimeProvider clock)
{
    private static readonly TimeSpan SigningPeriod = TimeSpan.FromDays(90);
    private static readonly TimeSpan VerificationGrace = TimeSpan.FromDays(1);
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private Snapshot? _snapshot;

    private sealed record Snapshot(RsaSecurityKey Current, string JwksJson, DateTimeOffset LoadedAt);

    public async Task<SigningCredentials> GetSigningCredentialsAsync(CancellationToken ct) =>
        new((await GetAsync(ct)).Current, SecurityAlgorithms.RsaSha256);

    public async Task<string> GetJwksJsonAsync(CancellationToken ct) => (await GetAsync(ct)).JwksJson;

    private async Task<Snapshot> GetAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (_snapshot is { } s && now - s.LoadedAt < CacheFor) return s;

        await _lock.WaitAsync(ct);
        try
        {
            if (_snapshot is { } s2 && now - s2.LoadedAt < CacheFor) return s2;

            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<NbfcIdentityDbContext>();
            var keys = await db.SigningKeys.Where(k => k.ExpiresAt > now).OrderByDescending(k => k.CreatedAt).ToListAsync(ct);
            var current = keys.FirstOrDefault(k => k.ActivatesAt <= now && k.RetiresAt > now);
            if (current is null)
            {
                current = CreateKey(now);
                db.SigningKeys.Add(current);
                await db.SaveChangesAsync(ct);
                keys.Insert(0, current);
            }

            var rsa = RSA.Create();
            rsa.ImportPkcs8PrivateKey(Convert.FromBase64String(protector.Decrypt(current.PrivateKeyProtected)), out _);
            var jwks = $"{{\"keys\":[{string.Join(',', keys.Select(k => k.PublicKeyJwk))}]}}";

            _snapshot = new Snapshot(new RsaSecurityKey(rsa) { KeyId = current.Kid }, jwks, now);
            return _snapshot;
        }
        finally
        {
            _lock.Release();
        }
    }

    private SigningKey CreateKey(DateTimeOffset now)
    {
        using var rsa = RSA.Create(2048);
        var kid = $"{now:yyyyMMdd}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}";
        var parameters = rsa.ExportParameters(includePrivateParameters: false);
        var jwk = JsonSerializer.Serialize(new
        {
            kty = "RSA",
            use = "sig",
            alg = "RS256",
            kid,
            n = Base64UrlEncoder.Encode(parameters.Modulus),
            e = Base64UrlEncoder.Encode(parameters.Exponent),
        });

        return new SigningKey
        {
            Kid = kid,
            PrivateKeyProtected = protector.Encrypt(Convert.ToBase64String(rsa.ExportPkcs8PrivateKey())),
            PublicKeyJwk = jwk,
            CreatedAt = now,
            ActivatesAt = now,
            RetiresAt = now + SigningPeriod,
            ExpiresAt = now + SigningPeriod + VerificationGrace,
        };
    }
}
