using Microsoft.Extensions.DependencyInjection;
using Nbfc.Loans.Application.Applications;
using Nbfc.Loans.Application.Documents;
using Nbfc.Loans.Application.Products;
using Nbfc.Loans.Application.Saga;

namespace Nbfc.Loans.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddLoansApplication(this IServiceCollection services)
    {
        services.AddScoped<ApplicationService>();
        services.AddScoped<DocumentService>();
        services.AddScoped<ProductService>();
        services.AddScoped<LoanSaga>();
        return services;
    }
}
