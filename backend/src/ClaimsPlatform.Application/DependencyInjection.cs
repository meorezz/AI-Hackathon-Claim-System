using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ClaimsPlatform.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<ClaimsOptions>(config.GetSection("Claims"));
        services.AddValidatorsFromAssemblyContaining<SubmitClaimValidator>();
        services.AddScoped<AuthService>();
        services.AddScoped<ClaimService>();
        services.AddScoped<WorkloadService>();
        services.AddSingleton(TimeProvider.System);
        return services;
    }
}
