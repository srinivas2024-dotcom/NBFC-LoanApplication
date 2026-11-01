using Nbfc.BuildingBlocks.Web;
using Nbfc.Notifications.Application;
using Nbfc.Notifications.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults("notifications");
builder.Services.AddNotificationsApplication();
builder.Services.AddNotificationsInfrastructure(builder.Configuration);

var app = builder.Build();

app.UseServiceDefaults();
await app.MigrateDatabaseAsync<NotificationsDbContext>(NotificationsSeeder.SeedAsync);

await app.RunAsync();
