using System.Diagnostics.CodeAnalysis;
using Defra.WasteObligations.AuditEvents.Metrics;

namespace Defra.WasteObligations.Api.Utils.Metrics;

[ExcludeFromCodeCoverage]
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddRequestMetrics(this IServiceCollection services)
    {
        services.AddMetrics();
        services.AddTransient<MetricsMiddleware>();
        services.AddSingleton<IRequestMetrics, RequestMetrics>();
        services.AddSingleton<IObligationCalculationMetrics, ObligationCalculationMetrics>();
        services.AddSingleton<IObligationComparisonMetrics, ObligationComparisonMetrics>();
        services.AddSingleton<IComplianceDeclarationMetrics, ComplianceDeclarationMetrics>();
        services.AddSingleton<IEmailMetrics, EmailMetrics>();
        services.AddSingleton<IOrganisationEligibilityRefreshMetrics, OrganisationEligibilityRefreshMetrics>();
        services.AddSingleton<IOrganisationObligationHydrationMetrics, OrganisationObligationHydrationMetrics>();
        services.AddSingleton<IAuditEventMetrics, AuditEventMetrics>();

        return services;
    }
}
