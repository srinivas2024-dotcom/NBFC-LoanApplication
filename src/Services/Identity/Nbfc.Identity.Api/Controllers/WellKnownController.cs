using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nbfc.Identity.Infrastructure.Tokens;

namespace Nbfc.Identity.Api.Controllers;

/// <summary>
/// Minimal discovery document (issuer + jwks_uri only) so the standard JwtBearer handler in the gateway and
/// services can fetch signing keys and pick up rotations automatically. This is not a full OIDC provider.
/// </summary>
[ApiController]
[ApiVersionNeutral]
[AllowAnonymous]
[Route(".well-known")]
public sealed class WellKnownController(SigningKeyStore keys, IConfiguration configuration) : ControllerBase
{
    [HttpGet("openid-configuration")]
    public IActionResult Discovery() => Ok(new Dictionary<string, object>
    {
        ["issuer"] = configuration["Jwt:Issuer"]!,
        ["jwks_uri"] = $"{Request.Scheme}://{Request.Host}/.well-known/jwks.json",
        ["id_token_signing_alg_values_supported"] = new[] { "RS256" },
    });

    [HttpGet("jwks.json")]
    public async Task<IActionResult> Jwks(CancellationToken ct) =>
        Content(await keys.GetJwksJsonAsync(ct), "application/json");
}
