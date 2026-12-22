using System.Globalization;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OrderProcessingEngine.Application.Common.Interfaces;
using OrderProcessingEngine.Infrastructure.Caching;
using OrderProcessingEngine.Infrastructure.Consumers;
using OrderProcessingEngine.Infrastructure.Persistence;
using OrderProcessingEngine.Infrastructure.Persistence.Interceptors;
using OrderProcessingEngine.Infrastructure.Persistence.Maintenance;
using OrderProcessingEngine.Infrastructure.Persistence.Outbox;
using StackExchange.Redis;

namespace OrderProcessingEngine.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Database")
            ?? throw new InvalidOperationException("Connection string 'Database' was not found.");

        services.AddSingleton<ConvertDomainEventsToOutboxMessagesInterceptor>();
        services.AddSingleton<UpdateAuditableEntitiesInterceptor>();

        // Shared NpgsqlDataSource for Dapper read queries and health checks (traced by Npgsql.OpenTelemetry)
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddSingleton<ISqlConnectionFactory, NpgsqlConnectionFactory>();

        services.AddDbContext<ApplicationDbContext>((sp, options) =>
        {
            var outboxInterceptor = sp.GetRequiredService<ConvertDomainEventsToOutboxMessagesInterceptor>();
            var auditInterceptor = sp.GetRequiredService<UpdateAuditableEntitiesInterceptor>();

            options.UseNpgsql(connectionString, npgsqlOptions =>
            {
                npgsqlOptions.EnableRetryOnFailure(
                    maxRetryCount: 3,
                    maxRetryDelay: TimeSpan.FromSeconds(5),
                    errorCodesToAdd: null);
            })
            .AddInterceptors(auditInterceptor, outboxInterceptor);
        });

        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<ApplicationDbContext>());

        // 1. Shared Redis connection pool (reused by HybridCache L2, IdempotencyStore, and HealthChecks)
        var redisConnectionString = configuration.GetConnectionString("Redis")
            ?? configuration["Redis:Configuration"]
            ?? "localhost:6379";

        var redisConfigOptions = ConfigurationOptions.Parse(redisConnectionString);
        redisConfigOptions.AbortOnConnectFail = false;

        services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisConfigOptions));

        services.AddStackExchangeRedisCache(options =>
        {
            options.InstanceName = "OrderProcessing_";
            options.ConfigurationOptions = redisConfigOptions;
        });

        services.AddOptions<RedisCacheOptions>()
            .Configure<IConnectionMultiplexer>((options, multiplexer) =>
            {
                options.ConnectionMultiplexerFactory = () => Task.FromResult(multiplexer);
            });

        // 2. HybridCache (short L1 TTL bounds multi-pod staleness in K8s; L2 Redis shields PostgreSQL)
        var localCacheSeconds = int.TryParse(
            configuration["Caching:LocalCacheExpirationSeconds"],
            CultureInfo.InvariantCulture,
            out var parsedLocalSeconds) ? parsedLocalSeconds : 10;

        var distributedCacheMinutes = int.TryParse(
            configuration["Caching:DistributedCacheExpirationMinutes"],
            CultureInfo.InvariantCulture,
            out var parsedDistributedMinutes) ? parsedDistributedMinutes : 10;

        services.AddHybridCache(options =>
        {
            options.MaximumPayloadBytes = 1024 * 1024; // 1 MB
            options.MaximumKeyLength = 256;

            options.DefaultEntryOptions = new HybridCacheEntryOptions
            {
                Expiration = TimeSpan.FromMinutes(Math.Max(1, distributedCacheMinutes)),         // L2 Redis TTL (default: 10m)
                LocalCacheExpiration = TimeSpan.FromSeconds(Math.Clamp(localCacheSeconds, 1, 300)) // L1 In-Memory TTL (default: 10s)
            };
        });

        // 3. Redis-backed Edge Idempotency Store
        services.AddSingleton<IIdempotencyStore, RedisIdempotencyStore>();

        // 4. MassTransit with RabbitMQ transport & Idempotent Inbox Consumer
        services.AddMassTransit(busConfig =>
        {
            busConfig.SetKebabCaseEndpointNameFormatter();
            busConfig.AddConsumer<OrderCreatedIntegrationEventConsumer>();

            busConfig.UsingRabbitMq((context, cfg) =>
            {
                var host = configuration["RabbitMQ:Host"] ?? "localhost";
                var port = ushort.TryParse(configuration["RabbitMQ:Port"], CultureInfo.InvariantCulture, out var p)
                    ? p
                    : (ushort)5672;
                var username = configuration["RabbitMQ:Username"] ?? "guest";
                var password = configuration["RabbitMQ:Password"] ?? "guest";

                cfg.Host(host, port, "/", h =>
                {
                    h.Username(username);
                    h.Password(password);
                });

                cfg.ConfigureEndpoints(context);
            });
        });

        // 5. Background Services (Transactional Outbox Worker & Message Retention Purge)
        services.AddHostedService<OutboxProcessorBackgroundService>();
        services.AddSingleton<MessageRetentionBackgroundService>();
        services.AddHostedService(sp => sp.GetRequiredService<MessageRetentionBackgroundService>());

        return services;
    }
}
