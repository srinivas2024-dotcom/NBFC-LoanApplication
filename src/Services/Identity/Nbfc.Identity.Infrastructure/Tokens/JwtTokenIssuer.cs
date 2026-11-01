using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Nbfc.BuildingBlocks.Application;
using Nbfc.Identity.Application;
using Nbfc.Identity.Domain;

namespace Nbfc.Identity.Infrastructure.Tokens;

internal sealed class JwtTokenIssuer(
    SigningKeyStore keys,
    IConfiguration configuration,
    IOptions<TokenLifetimeOptions> lifetimes,
    TimeProvider clock) : ITokenIssuer
{
    private readonly JsonWebTokenHandler _handler = new();

    public Task<IssuedToken> IssueUserTokenAsync(User user, IReadOnlyCollection<string> roles, CancellationToken ct) =>
        IssueAsync(new Dictionary<string, object>
        {
            ["sub"] = user.Id.ToString(),
            ["name"] = user.FullName,
            ["email"] = user.Email!,
            ["user_type"] = user.UserType.ToString(),
            ["role"] = roles.ToArray(),
        }, TimeSpan.FromMinutes(lifetimes.Value.AccessTokenMinutes), ct);

    public Task<IssuedToken> IssueServiceTokenAsync(ServiceClient client, CancellationToken ct) =>
        IssueAsync(new Dictionary<string, object>
        {
            ["sub"] = client.ClientId,
            ["name"] = client.ClientId,
            ["role"] = Roles.Service,
            ["scope"] = client.AllowedScopes,
        }, TimeSpan.FromMinutes(lifetimes.Value.ServiceTokenMinutes), ct);

    private async Task<IssuedToken> IssueAsync(Dictionary<string, object> claims, TimeSpan lifetime, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var expires = now + lifetime;
        claims["jti"] = Guid.NewGuid().ToString("N");

        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = configuration["Jwt:Issuer"],
            Audience = configuration["Jwt:Audience"],
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            Claims = claims,
            SigningCredentials = await keys.GetSigningCredentialsAsync(ct),
        });

        return new IssuedToken(token, expires);
    }
}
