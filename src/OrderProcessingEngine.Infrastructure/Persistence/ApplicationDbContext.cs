using Microsoft.EntityFrameworkCore;
using OrderProcessingEngine.Domain.Orders;
using OrderProcessingEngine.Infrastructure.Persistence.Outbox;
using OrderProcessingEngine.Application.Common.Interfaces;

namespace OrderProcessingEngine.Infrastructure.Persistence;

public sealed class ApplicationDbContext : DbContext, IApplicationDbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options) { }

    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Автоматически регистрирует все IEntityTypeConfiguration в этой сборке
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);

        base.OnModelCreating(modelBuilder);
    }
}
