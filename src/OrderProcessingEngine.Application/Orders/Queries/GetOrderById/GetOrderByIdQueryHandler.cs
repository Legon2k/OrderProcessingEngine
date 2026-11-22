using Microsoft.EntityFrameworkCore;
using OrderProcessingEngine.Application.Common.Interfaces;
using OrderProcessingEngine.Application.Common.Messaging;
using OrderProcessingEngine.Application.Common.Results;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Application.Orders.Queries.GetOrderById;

public sealed class GetOrderByIdQueryHandler : IQueryHandler<GetOrderByIdQuery, OrderResponse>
{
    private readonly IApplicationDbContext _context;

    public GetOrderByIdQueryHandler(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<Result<OrderResponse>> Handle(GetOrderByIdQuery request, CancellationToken cancellationToken)
    {
        var orderId = new OrderId(request.OrderId);

        // Быстрая No-Tracking проекция сразу в DTO
        var order = await _context.Orders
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

        if (order is null)
        {
            return Result.Failure<OrderResponse>(
                Error.NotFound("Order.NotFound", $"Order with ID '{request.OrderId}' was not found."));
        }

        return Result.Success(order);
    }
}
