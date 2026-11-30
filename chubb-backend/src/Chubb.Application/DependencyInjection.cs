using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace Chubb.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssemblyContaining<IssuePolicyValidator>();
        services.AddScoped<PolicyService>();
        services.AddSingleton(TimeProvider.System);
        return services;
    }
}
