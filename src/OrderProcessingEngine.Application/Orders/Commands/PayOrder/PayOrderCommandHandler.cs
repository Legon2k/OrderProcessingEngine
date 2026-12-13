using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using OrderProcessingEngine.Application.Common.Interfaces;
using OrderProcessingEngine.Application.Common.Messaging;
using OrderProcessingEngine.Application.Common.Results;
using OrderProcessingEngine.Application.Orders.Common;
using OrderProcessingEngine.Domain.Exceptions;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Application.Orders.Commands.PayOrder;

public sealed class PayOrderCommandHandler : ICommandHandler<PayOrderCommand>
{
    private readonly IApplicationDbContext _context;
    private readonly HybridCache _cache;
    private readonly ICurrentUser _currentUser;

    public PayOrderCommandHandler(
        IApplicationDbContext context,
        HybridCache cache,
        ICurrentUser currentUser)
    {
        _context = context;
        _cache = cache;
        _currentUser = currentUser;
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

        // Ownership check: only the order owner or an Admin can pay for the order
        if (!_currentUser.IsAdmin && order.CustomerId.Value != _currentUser.UserId)
        {
            return Result.Failure(
                Error.Forbidden("Order.Forbidden", "You do not have permission to modify this order."));
        }

        try
        {
            order.MarkAsPaid();

            await _context.SaveChangesAsync(cancellationToken);

            // Invalidate by Tag: evicts any cached entry tagged with this OrderId
            var orderTag = OrderCacheKeys.Tags.Order(request.OrderId);
            await _cache.RemoveByTagAsync(orderTag, cancellationToken);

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
