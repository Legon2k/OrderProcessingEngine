using OrderProcessingEngine.Application.Common.Messaging;

namespace OrderProcessingEngine.Application.Orders.Queries.GetOrderById;

public sealed record OrderResponse(
    Guid Id,
    Guid CustomerId,
    string Status,
    string Currency,
    decimal TotalAmount,
    AddressResponse ShippingAddress,
    IReadOnlyList<OrderItemResponse> Items);

public sealed record AddressResponse(
    string Street,
    string City,
    string PostalCode,
    string Country);

public sealed record OrderItemResponse(
    Guid Id,
    Guid ProductId,
    decimal UnitPrice,
    int Quantity,
    decimal TotalPrice);

public sealed record GetOrderByIdQuery(Guid OrderId) : IQuery<OrderResponse>;
