using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using OrderProcessingEngine.Application.Common.Interfaces;
using OrderProcessingEngine.Application.Common.Messaging;
using OrderProcessingEngine.Application.Common.Results;
using OrderProcessingEngine.Domain.Exceptions;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Application.Orders.Commands.PayOrder;

public sealed class PayOrderCommandHandler : ICommandHandler<PayOrderCommand>
{
    private readonly IApplicationDbContext _context;
    private readonly HybridCache _cache;

    public PayOrderCommandHandler(IApplicationDbContext context, HybridCache cache)
    {
        _context = context;
        _cache = cache;
    }

    public async Task<Result> Handle(PayOrderCommand request, CancellationToken cancellationToken)
    {
        var orderId = new OrderId(request.OrderId);

        var order = await _context.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);

        if (order is null)
        {
            return Result.Failure(Error.NotFound("Order.NotFound", $"Order with ID '{request.OrderId}' was not found."));
        }

        try
        {
            order.MarkAsPaid();

            await _context.SaveChangesAsync(cancellationToken);

            // Invalidate order cache so subsequent reads fetch the updated "Paid" status
            var cacheKey = $"orders:{request.OrderId}";
            await _cache.RemoveAsync(cacheKey, cancellationToken);

            return Result.Success();
        }
        catch (DomainRuleViolationException ex)
        {
            return Result.Failure(Error.Conflict("Order.CannotPay", ex.Message));
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(Error.Conflict("Order.ConcurrencyConflict",
                "The order was modified by another concurrent transaction. Please retry."));
        }
    }
}
