using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using OrderProcessingEngine.Application.Common.Interfaces;
using OrderProcessingEngine.Application.Common.Messaging;
using OrderProcessingEngine.Application.Common.Results;
using OrderProcessingEngine.Application.Orders.Common;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Application.Orders.Queries.GetOrderById;

public sealed class GetOrderByIdQueryHandler : IQueryHandler<GetOrderByIdQuery, OrderResponse>
{
    private readonly IApplicationDbContext _context;
    private readonly HybridCache _cache;
    private readonly ICurrentUser _currentUser;

    public GetOrderByIdQueryHandler(
        IApplicationDbContext context,
        HybridCache cache,
        ICurrentUser currentUser)
    {
        _context = context;
        _cache = cache;
        _currentUser = currentUser;
    }

    public async Task<Result<OrderResponse>> Handle(GetOrderByIdQuery request, CancellationToken cancellationToken)
    {
        var cacheKey = OrderCacheKeys.ById(request.OrderId);
        var tags = new[] { OrderCacheKeys.Tags.Order(request.OrderId), OrderCacheKeys.Tags.AllOrders };

        // HybridCache binds the cached value to tags for group invalidation
        var order = await _cache.GetOrCreateAsync(
            cacheKey,
            async token => await FetchOrderFromDatabaseAsync(request.OrderId, token),
            tags: tags,
            cancellationToken: cancellationToken);

        if (order is null)
        {
            return Result.Failure<OrderResponse>(
                Error.NotFound("Order.NotFound", $"Order with ID '{request.OrderId}' was not found."));
        }

        // Ownership check runs in nanoseconds after HybridCache lookup
        if (!_currentUser.IsAdmin && order.CustomerId != _currentUser.UserId)
        {
            return Result.Failure<OrderResponse>(
                Error.Forbidden("Order.Forbidden", "You do not have permission to access this order."));
        }

        return Result.Success(order);
    }

    private async Task<OrderResponse?> FetchOrderFromDatabaseAsync(Guid orderIdGuid, CancellationToken cancellationToken)
    {
        var orderId = new OrderId(orderIdGuid);

        return await _context.Orders
            .AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new OrderResponse(
                o.Id.Value,
                o.CustomerId.Value,
                o.Status.ToString(),
                o.Currency.Code,
                o.Items.Sum(i => i.UnitPrice.Amount * i.Quantity),
                new AddressResponse(
                    o.ShippingAddress.Street,
                    o.ShippingAddress.City,
                    o.ShippingAddress.PostalCode,
                    o.ShippingAddress.Country),
                o.Items.Select(i => new OrderItemResponse(
                    i.Id.Value,
                    i.ProductId.Value,
                    i.UnitPrice.Amount,
                    i.Quantity,
                    i.UnitPrice.Amount * i.Quantity)).ToList()
            ))
            .FirstOrDefaultAsync(cancellationToken);
    }
}
