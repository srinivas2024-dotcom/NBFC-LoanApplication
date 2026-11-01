using Nbfc.BuildingBlocks.Web;
using Nbfc.Disbursements.Application;
using Nbfc.Disbursements.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults("disbursements");
builder.Services.AddDisbursementsApplication();
builder.Services.AddDisbursementsInfrastructure(builder.Configuration);

var app = builder.Build();

app.UseServiceDefaults();
await app.MigrateDatabaseAsync<DisbursementsDbContext>();

await app.RunAsync();
