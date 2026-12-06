using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OrderProcessingEngine.Application.Common.Interfaces;
using OrderProcessingEngine.Infrastructure.Persistence;
using OrderProcessingEngine.Infrastructure.Persistence.Interceptors;
using OrderProcessingEngine.Infrastructure.Persistence.Outbox;
using OrderProcessingEngine.Infrastructure.Consumers;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using OrderProcessingEngine.Infrastructure.Caching;
using StackExchange.Redis;
using Microsoft.Extensions.Caching.Hybrid;
using Npgsql;
using OrderProcessingEngine.Infrastructure.Persistence.Maintenance;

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

        // Shared NpgsqlDataSource for Dapper read queries (traced by Npgsql.OpenTelemetry)
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddSingleton<ISqlConnectionFactory, NpgsqlConnectionFactory>();

        // MassTransit configuration with RabbitMQ transport
        services.AddMassTransit(busConfig =>
        {
            busConfig.SetKebabCaseEndpointNameFormatter();

            // Register our idempotent consumer
            busConfig.AddConsumer<OrderCreatedIntegrationEventConsumer>();

            busConfig.UsingRabbitMq((context, cfg) =>
            {
                var host = configuration["RabbitMQ:Host"] ?? "localhost";
                var port = ushort.TryParse(configuration["RabbitMQ:Port"], out var p) ? p : (ushort)5672;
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

        // 1. Configure Redis L2 Distributed Cache
        var redisConnectionString = configuration.GetConnectionString("Redis")
                                    ?? configuration["Redis:Configuration"]
                                    ?? "localhost:6379";

        var redisConfigOptions = ConfigurationOptions.Parse(redisConnectionString);
        redisConfigOptions.AbortOnConnectFail = false;

        // Register a single shared Redis connection pool for both HybridCache and Idempotency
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

        // 2. Configure HybridCache (L1 In-Memory + L2 Redis)
        services.AddHybridCache(options =>
        {
            // Maximum size of cached entry in L1
            options.MaximumPayloadBytes = 1024 * 1024; // 1 MB
            options.MaximumKeyLength = 256;

            // Default expiration settings
            options.DefaultEntryOptions = new HybridCacheEntryOptions
            {
                Expiration = TimeSpan.FromMinutes(10),         // L2 Redis TTL
                LocalCacheExpiration = TimeSpan.FromMinutes(1) // L1 In-Memory TTL
            };
        });

        // 3. Register Redis-backed Idempotency Store
        services.AddSingleton<IIdempotencyStore, RedisIdempotencyStore>();

        services.AddHostedService<OutboxProcessorBackgroundService>();

        // Register background message retention purge job
        services.AddSingleton<MessageRetentionBackgroundService>();
        services.AddHostedService(sp => sp.GetRequiredService<MessageRetentionBackgroundService>());

        return services;
    }
}
