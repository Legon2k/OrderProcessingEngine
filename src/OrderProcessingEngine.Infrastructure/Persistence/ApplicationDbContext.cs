using Microsoft.EntityFrameworkCore;
using OrderProcessingEngine.Application.Common.Interfaces;
using OrderProcessingEngine.Domain.Orders;
using OrderProcessingEngine.Infrastructure.Persistence.Inbox;
using OrderProcessingEngine.Infrastructure.Persistence.Outbox;

namespace OrderProcessingEngine.Infrastructure.Persistence;

public sealed class ApplicationDbContext : DbContext, IApplicationDbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options) { }

    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>(); // <- Added InboxMessages

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);
        base.OnModelCreating(modelBuilder);
    }
}
