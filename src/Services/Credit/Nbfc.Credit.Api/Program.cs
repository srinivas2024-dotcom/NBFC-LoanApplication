using Nbfc.BuildingBlocks.Web;
using Nbfc.Credit.Application;
using Nbfc.Credit.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults("credit");
builder.Services.AddCreditApplication();
builder.Services.AddCreditInfrastructure(builder.Configuration);

var app = builder.Build();

app.UseServiceDefaults();
await app.MigrateDatabaseAsync<CreditDbContext>(CreditSeeder.SeedAsync);

await app.RunAsync();
