using Nbfc.BuildingBlocks.Web;
using Nbfc.Loans.Application;
using Nbfc.Loans.Infrastructure;
using Nbfc.Loans.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults("loans");
builder.Services.AddLoansApplication();
builder.Services.AddLoansInfrastructure(builder.Configuration);

var app = builder.Build();

app.UseServiceDefaults();
await app.MigrateDatabaseAsync<LoansDbContext>(LoansSeeder.SeedAsync);

await app.RunAsync();
