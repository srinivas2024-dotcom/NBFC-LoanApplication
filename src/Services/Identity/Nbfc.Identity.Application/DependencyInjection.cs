using Microsoft.Extensions.DependencyInjection;
using Nbfc.Identity.Application.Auth;
using Nbfc.Identity.Application.Users;

namespace Nbfc.Identity.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddIdentityApplication(this IServiceCollection services)
    {
        services.AddScoped<AuthService>();
        services.AddScoped<UserAdminService>();
        return services;
    }
}
