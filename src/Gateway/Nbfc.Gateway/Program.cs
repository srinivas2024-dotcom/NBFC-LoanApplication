using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Nbfc.BuildingBlocks.Web;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.AddObservability("gateway");
builder.Services.AddJwtAuthentication(builder.Configuration);
builder.Services.AddNbfcAuthorization();
builder.Services.AddHealthChecks();

// Rate limiting (built-in .NET limiter). Policies are attached per route in appsettings ReverseProxy:Routes.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.OnRejected = (context, _) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString();
        return ValueTask.CompletedTask;
    };

    // Authenticated: token bucket per user. Anonymous: fixed window per IP.
    o.AddPolicy("per-user", ctx => ctx.User.FindFirstValue("sub") is { } sub
        ? RateLimitPartition.GetTokenBucketLimiter($"user:{sub}", _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = 100, TokensPerPeriod = 50, ReplenishmentPeriod = TimeSpan.FromSeconds(10), QueueLimit = 0, AutoReplenishment = true,
        })
        : RateLimitPartition.GetFixedWindowLimiter($"ip:{ClientIp(ctx)}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
        }));

    // Login / register: brute-force protection per IP.
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter($"auth:{ClientIp(ctx)}", _ => new FixedWindowRateLimiterOptions
    {
        PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
    }));

    // Refresh / logout: every page load and every tab restores its session with a refresh, so these must not share
    // the login budget (users were signed out after a few reloads). They need a valid random HttpOnly cookie, so
    // there is nothing to brute-force; this only caps abuse.
    o.AddPolicy("session", ctx => RateLimitPartition.GetFixedWindowLimiter($"session:{ClientIp(ctx)}", _ => new FixedWindowRateLimiterOptions
    {
        PermitLimit = 300, Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
    }));

    // Creating / submitting applications: a handful per user per minute.
    o.AddPolicy("submit", ctx => RateLimitPartition.GetSlidingWindowLimiter($"submit:{ctx.User.FindFirstValue("sub") ?? ClientIp(ctx)}",
        _ => new SlidingWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), SegmentsPerWindow = 6, QueueLimit = 0 }));
});

builder.Services.AddCors(o => o.AddPolicy("spa", p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:4200"])
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()
    .WithExposedHeaders("X-Correlation-Id", "Retry-After")));

builder.Services.AddReverseProxy().LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

var app = builder.Build();

app.UseCorrelationId();
app.UseSerilogRequestLogging();
app.UseCors("spa");
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

// Service-to-service token issuance is internal only.
app.MapPost("/api/v1/auth/token", () => Results.NotFound()).AllowAnonymous();
app.MapReverseProxy();
app.MapHealthEndpoints();

await app.RunAsync();

static string ClientIp(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
