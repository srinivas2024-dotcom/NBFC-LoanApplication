using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Nbfc.BuildingBlocks.Messaging.RabbitMq;
using Nbfc.Identity.Application;
using Nbfc.Identity.Domain;

namespace Nbfc.Identity.Infrastructure.Persistence;

public sealed class NbfcIdentityDbContext(DbContextOptions<NbfcIdentityDbContext> options)
    : IdentityDbContext<User, Role, Guid>(options), IIdentityDbContext
{
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<LoginAudit> LoginAudits => Set<LoginAudit>();
    public DbSet<ServiceClient> ServiceClients => Set<ServiceClient>();
    public DbSet<SigningKey> SigningKeys => Set<SigningKey>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(40);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<User>(b =>
        {
            b.ToTable("users");
            b.Property(u => u.FullName).HasMaxLength(200);
            b.HasIndex(u => u.PhoneNumber).IsUnique();
        });
        builder.Entity<Role>().ToTable("roles");
        builder.Entity<IdentityUserRole<Guid>>().ToTable("user_roles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");

        builder.Entity<RefreshToken>(b =>
        {
            b.HasIndex(t => t.TokenHash).IsUnique();
            b.HasIndex(t => t.FamilyId);
            b.HasIndex(t => t.UserId);
            b.Property(t => t.CreatedByIp).HasMaxLength(64);
            b.Property(t => t.UserAgent).HasMaxLength(300);
            b.HasOne<User>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<LoginAudit>(b =>
        {
            b.ToTable("login_audit");
            b.HasIndex(a => new { a.UserId, a.OccurredAt });
            b.Property(a => a.UserName).HasMaxLength(256);
            b.Property(a => a.FailureReason).HasMaxLength(40);
            b.Property(a => a.IpAddress).HasMaxLength(64);
            b.Property(a => a.UserAgent).HasMaxLength(300);
        });

        builder.Entity<SigningKey>(b =>
        {
            b.HasKey(k => k.Kid);
            b.Property(k => k.Kid).HasMaxLength(64);
            b.Property(k => k.Algorithm).HasMaxLength(10);
        });

        builder.Entity<ServiceClient>(b =>
        {
            b.HasIndex(c => c.ClientId).IsUnique();
            b.Property(c => c.ClientId).HasMaxLength(100);
            b.Property(c => c.AllowedScopes).HasMaxLength(500);
        });

        builder.AddMessagingTables();
    }
}

/// <summary>Used by `dotnet ef` so migrations can be created without starting the API.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<NbfcIdentityDbContext>
{
    public NbfcIdentityDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<NbfcIdentityDbContext>()
            .UseNpgsql("Host=localhost;Database=identity_db;Username=nbfc;Password=nbfc")
            .UseSnakeCaseNamingConvention()
            .Options);
}
