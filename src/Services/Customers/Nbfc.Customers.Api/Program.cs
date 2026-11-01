using Nbfc.BuildingBlocks.Web;
using Nbfc.Customers.Application;
using Nbfc.Customers.Infrastructure;
using Nbfc.Customers.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults("customers");
builder.Services.AddCustomersApplication();
builder.Services.AddCustomersInfrastructure(builder.Configuration);

var app = builder.Build();

app.UseServiceDefaults();
await app.MigrateDatabaseAsync<CustomersDbContext>();

await app.RunAsync();
