using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using OrderProcessingEngine.Application.Common.Interfaces;
using OrderProcessingEngine.Application.Common.Messaging;
using OrderProcessingEngine.Application.Common.Results;
using OrderProcessingEngine.Application.Orders.Common;
using OrderProcessingEngine.Domain.Exceptions;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Application.Orders.Commands.CancelOrder;

public sealed class CancelOrderCommandHandler : ICommandHandler<CancelOrderCommand>
{
    private readonly IApplicationDbContext _context;
    private readonly HybridCache _cache;
    private readonly ICurrentUser _currentUser;

    public CancelOrderCommandHandler(
        IApplicationDbContext context,
        HybridCache cache,
        ICurrentUser currentUser)
    {
        _context = context;
        _cache = cache;
        _currentUser = currentUser;
    }

    public async Task<Result> Handle(CancelOrderCommand request, CancellationToken cancellationToken)
    {
        var orderId = new OrderId(request.OrderId);

        var order = await _context.Orders
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);

        if (order is null)
        {
            return Result.Failure(Error.NotFound("Order.NotFound", $"Order with ID '{request.OrderId}' was not found."));
        }

        // Ownership check: only the order owner or an Admin can cancel the order
        if (!_currentUser.IsAdmin && order.CustomerId.Value != _currentUser.UserId)
        {
            return Result.Failure(
                Error.Forbidden("Order.Forbidden", "You do not have permission to modify this order."));
        }

        try
        {
            // Raises OrderCancelledDomainEvent and validates status transition
            order.Cancel(request.Reason);

            await _context.SaveChangesAsync(cancellationToken);

            // Invalidate cached read model by tag
            await _cache.RemoveByTagAsync(OrderCacheKeys.Tags.Order(request.OrderId), cancellationToken);

            return Result.Success();
        }
        catch (DomainRuleViolationException ex)
        {
            return Result.Failure(Error.Conflict("Order.CannotCancel", ex.Message));
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(Error.Conflict("Order.ConcurrencyConflict",
                "The order was modified by another concurrent transaction. Please retry."));
        }
    }
}
