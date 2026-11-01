using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nbfc.BuildingBlocks.Application;
using Nbfc.BuildingBlocks.Messaging;
using Nbfc.Contracts.Customers;
using Nbfc.Contracts.Identity;
using Nbfc.Customers.Application.Kyc;
using Nbfc.Customers.Application.Profiles;
using Nbfc.Customers.Domain;

namespace Nbfc.Customers.Application;

/// <summary>Creates the customer profile shell when a customer signs up (same id as the Identity user).</summary>
public sealed class UserRegisteredHandler(ICustomersDbContext db, IBusinessNumberGenerator numbers) : IMessageHandler<UserRegistered>
{
    public async Task HandleAsync(UserRegistered message, MessageContext context, CancellationToken ct)
    {
        if (message.UserType != "Customer") return;
        if (await db.Customers.AnyAsync(c => c.Id == message.UserId, ct)) return;

        var number = await numbers.NextAsync("CUS", "customer_number_seq", ct);
        db.Customers.Add(Customer.Register(message.UserId, number, message.FullName, message.Email, message.Mobile));
    }
}

public sealed class VerifyKycHandler(KycService kyc) : IMessageHandler<VerifyKyc>
{
    public Task HandleAsync(VerifyKyc message, MessageContext context, CancellationToken ct) =>
        kyc.VerifyAsync(message.CustomerId, message.ApplicationId, KycTrigger.Saga, ct);
}

public static class DependencyInjection
{
    public static IServiceCollection AddCustomersApplication(this IServiceCollection services)
    {
        services.AddScoped<CustomerService>();
        services.AddScoped<KycService>();
        return services;
    }
}
