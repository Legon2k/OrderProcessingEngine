using System.Globalization;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using OrderProcessingEngine.Application.Common.Security;
using OrderProcessingEngine.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;
using Xunit;

namespace OrderProcessingEngine.IntegrationTests;

public class IntegrationTestWebAppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public static readonly Guid DefaultAdminId = Guid.Parse("99999999-9999-9999-9999-999999999999");

    private readonly PostgreSqlContainer _dbContainer = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("order_processing_test_db")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    private readonly RabbitMqContainer _rabbitMqContainer = new RabbitMqBuilder("rabbitmq:3-management-alpine")
        .WithUsername("guest")
        .WithPassword("guest")
        .Build();

    private readonly RedisContainer _redisContainer = new RedisBuilder("redis:7-alpine")
        .Build();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Database", _dbContainer.GetConnectionString());
        builder.UseSetting("ConnectionStrings:Redis", _redisContainer.GetConnectionString());

        builder.UseSetting("RabbitMQ:Host", _rabbitMqContainer.Hostname);
        builder.UseSetting(
            "RabbitMQ:Port",
            _rabbitMqContainer.GetMappedPublicPort(5672).ToString(CultureInfo.InvariantCulture));
        builder.UseSetting("RabbitMQ:Username", "guest");
        builder.UseSetting("RabbitMQ:Password", "guest");

        // Raise rate limit for the shared integration test suite (>30 rapid requests);
        // dedicated 429 tests override this via WithWebHostBuilder.
        builder.UseSetting("RateLimiting:TokenLimit", "1000");
        builder.UseSetting("RateLimiting:TokensPerPeriod", "1000");

        // Configure the real JwtBearerHandler to validate locally signed test JWTs without spinning up Keycloak
        builder.ConfigureTestServices(services =>
        {
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Authority = null;
                options.MetadataAddress = null;
                options.RequireHttpsMetadata = false;
                options.Configuration = new OpenIdConnectConfiguration { Issuer = TestJwtTokenGenerator.Issuer };
                options.TokenValidationParameters.ValidIssuers = [TestJwtTokenGenerator.Issuer];
                options.TokenValidationParameters.ValidAudience = TestJwtTokenGenerator.Audience;
                options.TokenValidationParameters.IssuerSigningKey = TestJwtTokenGenerator.SigningKey;
            });
        });
    }

    public HttpClient CreateAnonymousClient() => CreateClient();

    public HttpClient CreateAdminClient() =>
        CreateAuthenticatedClient(DefaultAdminId, "test-admin", AppRoles.Admin);

    public HttpClient CreateCustomerClient(Guid customerId, string username = "test-customer") =>
        CreateAuthenticatedClient(customerId, username, AppRoles.Customer);

    public HttpClient CreateAuthenticatedClient(Guid userId, string username, params string[] roles)
    {
        var client = CreateClient();
        var token = TestJwtTokenGenerator.GenerateToken(userId, username, roles);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public async Task InitializeAsync()
    {
        await Task.WhenAll(
            _dbContainer.StartAsync(),
            _rabbitMqContainer.StartAsync(),
            _redisContainer.StartAsync());

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(_dbContainer.GetConnectionString())
            .Options;

        await using var dbContext = new ApplicationDbContext(options);
        await dbContext.Database.MigrateAsync();
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();

        await Task.WhenAll(
            _dbContainer.DisposeAsync().AsTask(),
            _rabbitMqContainer.DisposeAsync().AsTask(),
            _redisContainer.DisposeAsync().AsTask());
    }
}
