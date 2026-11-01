using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nbfc.BuildingBlocks.Infrastructure;
using Nbfc.BuildingBlocks.Messaging.RabbitMq;
using Nbfc.Contracts.Credit;
using Nbfc.Contracts.Customers;
using Nbfc.Contracts.Disbursements;
using Nbfc.Contracts.Loans;
using Nbfc.Loans.Application;
using Nbfc.Loans.Application.Saga;
using Nbfc.Loans.Infrastructure.Persistence;

namespace Nbfc.Loans.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddLoansInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddServiceDbContext<LoansDbContext>(configuration);
        services.AddScoped<ILoansDbContext>(sp => sp.GetRequiredService<LoansDbContext>());
        services.AddOptions<LoanSagaOptions>().Bind(configuration.GetSection("Saga"));

        services.AddInternalServiceClient<ICustomerDirectory, CustomerDirectoryClient>(configuration, "Services:Customers");
        services.AddHostedService<SagaTimeoutScheduler>();

        services.AddRabbitMqMessaging<LoansDbContext>(configuration, m => m
            .Handle<KycVerified, LoanSaga>()
            .Handle<KycRejected, LoanSaga>()
            .Handle<KycManualReviewRequired, LoanSaga>()
            .Handle<CreditAssessmentCompleted, LoanSaga>()
            .Handle<CreditAssessmentFailed, LoanSaga>()
            .Handle<UnderwritingApproved, LoanSaga>()
            .Handle<UnderwritingRejected, LoanSaga>()
            .Handle<SanctionAcceptanceTimedOut, LoanSaga>()
            .Handle<DisbursementCompleted, LoanSaga>()
            .Handle<DisbursementFailed, LoanSaga>()
            .Handle<ExposureReleased, LoanSaga>());
        return services;
    }
}
