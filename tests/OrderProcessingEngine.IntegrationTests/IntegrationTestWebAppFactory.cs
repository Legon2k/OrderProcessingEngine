using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using OrderProcessingEngine.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace OrderProcessingEngine.IntegrationTests;

public class IntegrationTestWebAppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _dbContainer = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("order_processing_test_db")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Redirect connection string to the dynamically provisioned Testcontainer
        builder.UseSetting("ConnectionStrings:Database", _dbContainer.GetConnectionString());
    }

    public async Task InitializeAsync()
    {
        // 1. Start the PostgreSQL Docker container
        await _dbContainer.StartAsync();

        // 2. Apply migrations BEFORE starting the WebApplicationFactory host!
        // This eliminates the race condition with OutboxProcessorBackgroundService.
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(_dbContainer.GetConnectionString())
            .Options;

        await using var dbContext = new ApplicationDbContext(options);
        await dbContext.Database.MigrateAsync();
    }

    public new async Task DisposeAsync()
    {
        // 1. Gracefully stop Kestrel, MassTransit, and all BackgroundServices first
        await base.DisposeAsync();

        // 2. Stop and dispose the Docker container cleanly
        await _dbContainer.StopAsync();
        await _dbContainer.DisposeAsync();
    }
}
