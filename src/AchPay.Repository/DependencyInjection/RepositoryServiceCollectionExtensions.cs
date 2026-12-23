using Microsoft.Extensions.DependencyInjection;

namespace AchPay.Repository.DependencyInjection;

public static class RepositoryServiceCollectionExtensions
{
    public static IServiceCollection AddAchPayRepository(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // EF Core DbContext, SQL Server migrations, and repository adapters are registered in ADO #19.
        return services;
    }
}
