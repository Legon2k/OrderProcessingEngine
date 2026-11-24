using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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
        // Перенаправляем строку подключения к базе данных на запущенный Testcontainer
        builder.UseSetting("ConnectionStrings:Database", _dbContainer.GetConnectionString());
    }

    public async Task InitializeAsync()
    {
        // 1. Стартуем временный контейнер в Docker
        await _dbContainer.StartAsync();

        // 2. Автоматически накатываем все EF Core миграции на созданную базу
        using var scope = Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await dbContext.Database.MigrateAsync();
    }

    public new async Task DisposeAsync()
    {
        await _dbContainer.StopAsync();
        await _dbContainer.DisposeAsync();
    }
}
