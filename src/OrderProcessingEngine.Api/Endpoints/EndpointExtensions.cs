using System.Reflection;

namespace OrderProcessingEngine.Api.Endpoints;

public static class EndpointExtensions
{
    /// <summary>
    /// Scans the target assembly and registers all classes implementing IEndpoint as singletons.
    /// </summary>
    public static IServiceCollection AddEndpoints(this IServiceCollection services, Assembly assembly)
    {
        var endpointTypes = assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false } && t.IsAssignableTo(typeof(IEndpoint)));

        foreach (var type in endpointTypes)
        {
            services.AddSingleton(typeof(IEndpoint), type);
        }

        return services;
    }

    /// <summary>
    /// Maps all discovered IEndpoint implementations into the application routing pipeline.
    /// </summary>
    public static IApplicationBuilder MapEndpoints(this WebApplication app)
    {
        var endpoints = app.Services.GetServices<IEndpoint>();

        foreach (var endpoint in endpoints)
        {
            endpoint.MapEndpoint(app);
        }

        return app;
    }
}
