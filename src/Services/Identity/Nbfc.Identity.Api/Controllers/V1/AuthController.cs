using System.ComponentModel.DataAnnotations;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Web;
using Nbfc.Identity.Application.Auth;

namespace Nbfc.Identity.Api.Controllers.V1;

public sealed record RegisterRequest(
    [Required, StringLength(100, MinimumLength = 2)] string FullName,
    [Required, EmailAddress, StringLength(256)] string Email,
    [Required, RegularExpression(@"^[6-9]\d{9}$", ErrorMessage = "Enter a 10-digit Indian mobile number.")] string Mobile,
    [Required, StringLength(100, MinimumLength = 8)] string Password);

public sealed record LoginRequest([Required, EmailAddress] string Email, [Required] string Password);

public sealed record ClientCredentialsRequest([Required] string ClientId, [Required] string ClientSecret);

public sealed record TokenResponse(string AccessToken, int ExpiresIn, UserDto User);

/// <summary>
/// Sign-in endpoints. The access token is returned in the body (the SPA keeps it in memory);
/// the refresh token only ever travels in an HttpOnly, SameSite=Strict cookie scoped to /api/v1/auth.
/// </summary>
[ApiVersion(1)]
[Route("api/v{version:apiVersion}/auth")]
public sealed class AuthController(AuthService auth, ICurrentUser currentUser, IConfiguration configuration) : ApiControllerBase
{
    private const string RefreshCookie = "nbfc_rt";

    [AllowAnonymous]
    [HttpPost("register")]
    [ProducesResponseType<UserDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken ct)
    {
        var result = await auth.RegisterAsync(new RegisterCommand(request.FullName, request.Email, request.Mobile, request.Password), ct);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : Failure(result.Error!);
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct)
    {
        var result = await auth.LoginAsync(request.Email, request.Password, Client(), ct);
        return Issue(result);
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Refresh(CancellationToken ct)
    {
        var raw = Request.Cookies[RefreshCookie];
        if (string.IsNullOrEmpty(raw)) return Failure(BuildingBlocks.Domain.Error.Unauthorized("No active session."));
        var result = await auth.RefreshAsync(raw, Client(), ct);
        if (!result.IsSuccess) Response.Cookies.Delete(RefreshCookie, CookieOptions(DateTimeOffset.UnixEpoch));
        return Issue(result);
    }

    [AllowAnonymous]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await auth.LogoutAsync(Request.Cookies[RefreshCookie], ct);
        Response.Cookies.Delete(RefreshCookie, CookieOptions(DateTimeOffset.UnixEpoch));
        return NoContent();
    }

    /// <summary>Client-credentials token for service-to-service calls (not routed by the gateway).</summary>
    [AllowAnonymous]
    [HttpPost("token")]
    public async Task<IActionResult> ServiceToken(ClientCredentialsRequest request, CancellationToken ct) =>
        FromResult(await auth.IssueServiceTokenAsync(request.ClientId, request.ClientSecret, ct));

    [HttpGet("me")]
    public async Task<IActionResult> Me(CancellationToken ct) => FromResult(await auth.GetUserAsync(currentUser.UserId, ct));

    private IActionResult Issue(BuildingBlocks.Domain.Result<AuthResult> result)
    {
        if (!result.IsSuccess) return Failure(result.Error!);
        var r = result.Value;
        Response.Cookies.Append(RefreshCookie, r.RefreshToken, CookieOptions(r.RefreshTokenExpiresAt));
        return Ok(new TokenResponse(r.AccessToken, r.ExpiresIn, r.User));
    }

    private CookieOptions CookieOptions(DateTimeOffset expires) => new()
    {
        HttpOnly = true,
        Secure = configuration.GetValue("Auth:SecureCookies", true),
        SameSite = SameSiteMode.Strict,
        Path = "/api/v1/auth",
        Expires = expires,
    };

    private ClientInfo Client() => new(currentUser.IpAddress, Request.Headers.UserAgent.ToString());
}
