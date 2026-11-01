using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Infrastructure;
using Nbfc.BuildingBlocks.Messaging.RabbitMq;
using Nbfc.Identity.Application;
using Nbfc.Identity.Domain;
using Nbfc.Identity.Infrastructure.Persistence;
using Nbfc.Identity.Infrastructure.Tokens;

namespace Nbfc.Identity.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddIdentityInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddServiceDbContext<NbfcIdentityDbContext>(configuration);
        services.AddScoped<IIdentityDbContext>(sp => sp.GetRequiredService<NbfcIdentityDbContext>());

        services.AddIdentityCore<User>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.Password.RequiredLength = 8;
                o.Password.RequireNonAlphanumeric = false;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                o.Lockout.AllowedForNewUsers = true;
            })
            .AddRoles<Role>()
            .AddEntityFrameworkStores<NbfcIdentityDbContext>();

        services.AddScoped<IPasswordHasher<ServiceClient>, PasswordHasher<ServiceClient>>();
        services.AddOptions<TokenLifetimeOptions>().Bind(configuration.GetSection("Jwt"));
        services.AddPiiProtection(configuration);
        services.AddSingleton<SigningKeyStore>();
        services.AddScoped<ITokenIssuer, JwtTokenIssuer>();

        services.AddRabbitMqMessaging<NbfcIdentityDbContext>(configuration);
        return services;
    }
}

public sealed class SeedUser
{
    public string Email { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Mobile { get; set; } = "";
    public string Password { get; set; } = "";
    public string Role { get; set; } = "";
}

public sealed class SeedServiceClient
{
    public string ClientId { get; set; } = "";
    public string Secret { get; set; } = "";
    public string Scopes { get; set; } = "";
}

/// <summary>Creates roles, the configured staff users and service clients if they do not exist yet.</summary>
public static class IdentitySeeder
{
    public static async Task SeedAsync(IServiceProvider sp)
    {
        var config = sp.GetRequiredService<IConfiguration>();
        var roles = sp.GetRequiredService<RoleManager<Role>>();
        var users = sp.GetRequiredService<UserManager<User>>();
        var db = sp.GetRequiredService<NbfcIdentityDbContext>();
        var hasher = sp.GetRequiredService<IPasswordHasher<ServiceClient>>();
        var clock = sp.GetRequiredService<TimeProvider>();

        foreach (var role in Roles.All)
        {
            if (!await roles.RoleExistsAsync(role)) await roles.CreateAsync(new Role(role));
        }

        foreach (var seed in config.GetSection("Seed:Users").Get<SeedUser[]>() ?? [])
        {
            if (await users.FindByEmailAsync(seed.Email) is not null) continue;
            var user = new User
            {
                UserName = seed.Email,
                Email = seed.Email,
                EmailConfirmed = true,
                PhoneNumber = seed.Mobile,
                FullName = seed.FullName,
                UserType = UserType.Staff,
                CreatedAt = clock.GetUtcNow(),
            };
            var result = await users.CreateAsync(user, seed.Password);
            if (!result.Succeeded) throw new InvalidOperationException($"Seeding {seed.Email} failed: {result.Errors.First().Description}");
            await users.AddToRoleAsync(user, seed.Role);
        }

        foreach (var seed in config.GetSection("Seed:ServiceClients").Get<SeedServiceClient[]>() ?? [])
        {
            var client = await db.ServiceClients.SingleOrDefaultAsync(c => c.ClientId == seed.ClientId);
            if (client is null)
            {
                client = new ServiceClient { ClientId = seed.ClientId, AllowedScopes = seed.Scopes };
                db.ServiceClients.Add(client);
            }
            client.AllowedScopes = seed.Scopes;
            client.SecretHash = hasher.HashPassword(client, seed.Secret);
        }

        await db.SaveChangesAsync();
    }
}
