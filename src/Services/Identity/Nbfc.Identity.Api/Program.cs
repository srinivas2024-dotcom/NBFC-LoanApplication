using Nbfc.BuildingBlocks.Web;
using Nbfc.Identity.Application;
using Nbfc.Identity.Infrastructure;
using Nbfc.Identity.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults("identity");
builder.Services.AddIdentityApplication();
builder.Services.AddIdentityInfrastructure(builder.Configuration);

var app = builder.Build();

app.UseServiceDefaults();
await app.MigrateDatabaseAsync<NbfcIdentityDbContext>(IdentitySeeder.SeedAsync);

await app.RunAsync();
