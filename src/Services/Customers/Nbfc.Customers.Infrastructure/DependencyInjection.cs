using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nbfc.BuildingBlocks.Infrastructure;
using Nbfc.BuildingBlocks.Messaging.RabbitMq;
using Nbfc.Contracts.Customers;
using Nbfc.Contracts.Identity;
using Nbfc.Customers.Application;
using Nbfc.Customers.Infrastructure.Persistence;
using Nbfc.Customers.Infrastructure.Providers;

namespace Nbfc.Customers.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddCustomersInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddServiceDbContext<CustomersDbContext>(configuration);
        services.AddScoped<ICustomersDbContext>(sp => sp.GetRequiredService<CustomersDbContext>());
        services.AddPiiProtection(configuration);

        services.AddProviderResilience("kyc-provider");
        services.AddScoped<IKycProvider, MockKycProvider>();
        services.AddScoped<IPennyDropProvider, MockPennyDropProvider>();
        services.AddSingleton<IAadhaarVault, MockAadhaarVault>();

        services.AddRabbitMqMessaging<CustomersDbContext>(configuration, m => m
            .Handle<UserRegistered, UserRegisteredHandler>()
            .Handle<VerifyKyc, VerifyKycHandler>());
        return services;
    }
}
