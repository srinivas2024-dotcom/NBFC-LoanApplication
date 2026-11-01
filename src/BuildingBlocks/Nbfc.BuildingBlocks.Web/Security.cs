using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Nbfc.BuildingBlocks.Application;

namespace Nbfc.BuildingBlocks.Web;

public static class Policies
{
    public const string Customer = nameof(Customer);
    public const string LoanOfficer = nameof(LoanOfficer);
    public const string CreditManager = nameof(CreditManager);
    public const string Admin = nameof(Admin);
    public const string Staff = nameof(Staff);
    public const string Underwriter = nameof(Underwriter);
    public const string InternalCustomersRead = "internal:customers.read";
}

public static class Claims
{
    public const string Subject = "sub";
    public const string Name = "name";
    public const string Email = "email";
    public const string Role = "role";
    public const string Scope = "scope";
}

public static class SecurityExtensions
{
    /// <summary>
    /// Validates RS256 tokens from the Identity Service. Keys are fetched (and refreshed on rotation) from its
    /// discovery document; issuer and audience are fixed strings so URLs can differ between host and container.
    /// </summary>
    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var jwt = configuration.GetSection("Jwt");
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                o.MetadataAddress = jwt["MetadataAddress"] ?? throw new InvalidOperationException("Jwt:MetadataAddress is not configured.");
                o.RequireHttpsMetadata = jwt.GetValue("RequireHttpsMetadata", false);
                o.MapInboundClaims = false;
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt["Issuer"],
                    ValidAudience = jwt["Audience"],
                    NameClaimType = Claims.Name,
                    RoleClaimType = Claims.Role,
                    ClockSkew = TimeSpan.FromSeconds(30),
                };
            });
        return services;
    }

    public static IServiceCollection AddNbfcAuthorization(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(Policies.Customer, p => p.RequireRole(Roles.Customer))
            .AddPolicy(Policies.LoanOfficer, p => p.RequireRole(Roles.LoanOfficer))
            .AddPolicy(Policies.CreditManager, p => p.RequireRole(Roles.CreditManager))
            .AddPolicy(Policies.Admin, p => p.RequireRole(Roles.Admin))
            .AddPolicy(Policies.Staff, p => p.RequireRole(Roles.Staff))
            .AddPolicy(Policies.Underwriter, p => p.RequireRole(Roles.LoanOfficer, Roles.CreditManager))
            .AddPolicy(Policies.InternalCustomersRead, p => p
                .RequireRole(Roles.Service)
                .RequireAssertion(ctx => ctx.User.FindAll(Claims.Scope)
                    .SelectMany(c => c.Value.Split(' '))
                    .Contains("customers.read")));
        return services;
    }
}

internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid UserId => Guid.TryParse(Principal?.FindFirstValue(Claims.Subject), out var id)
        ? id
        : throw new InvalidOperationException("No authenticated user.");

    public string? Name => Principal?.FindFirstValue(Claims.Name);
    public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
    public bool IsInRole(string role) => Principal?.IsInRole(role) == true;
}
