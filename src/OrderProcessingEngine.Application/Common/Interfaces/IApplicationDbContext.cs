using Microsoft.EntityFrameworkCore;
using OrderProcessingEngine.Domain.Orders;

namespace OrderProcessingEngine.Application.Common.Interfaces;

public interface IApplicationDbContext
{
    DbSet<Order> Orders { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
