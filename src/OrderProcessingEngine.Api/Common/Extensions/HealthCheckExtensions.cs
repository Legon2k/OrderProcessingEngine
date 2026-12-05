using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using StackExchange.Redis;

namespace OrderProcessingEngine.Api.Common.Extensions;

public static class HealthCheckExtensions
{
    private static readonly string[] ReadyTags = ["ready"];

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public static IServiceCollection AddProductionHealthChecks(this IServiceCollection services)
    {
        // Note: MassTransit automatically registers the "masstransit-bus" health check
        // with the "ready" tag to monitor the live RabbitMQ bus and receive endpoints.
        services.AddHealthChecks()
            // Reuses the registered Singleton NpgsqlDataSource from DI
            .AddNpgSql(
                name: "postgresql",
                tags: ReadyTags,
                timeout: TimeSpan.FromSeconds(3))
            // Reuses the shared Singleton IConnectionMultiplexer from DI
            .AddRedis(
                sp => sp.GetRequiredService<IConnectionMultiplexer>(),
                name: "redis",
                tags: ReadyTags,
                timeout: TimeSpan.FromSeconds(3));

        return services;
    }

    public static WebApplication MapProductionHealthChecks(this WebApplication app)
    {
        // Liveness probe: verifies the host process is alive (zero external dependency checks)
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = WriteHealthResponseAsync
        });

        // Readiness probe: verifies PostgreSQL, Redis, and RabbitMQ (MassTransit bus) connectivity
        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("ready"),
            ResponseWriter = WriteHealthResponseAsync
        });

        return app;
    }

    private static async Task WriteHealthResponseAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json; charset=utf-8";

        var response = new
        {
            status = report.Status.ToString(),
            totalDurationMs = Math.Round(report.TotalDuration.TotalMilliseconds, 2),
            checks = report.Entries.Select(entry => new
            {
                name = entry.Key,
                status = entry.Value.Status.ToString(),
                durationMs = Math.Round(entry.Value.Duration.TotalMilliseconds, 2),
                description = entry.Value.Description,
                error = entry.Value.Exception?.Message,
                tags = entry.Value.Tags
            })
        };

        await context.Response.WriteAsync(JsonSerializer.Serialize(response, JsonOptions));
    }
}
