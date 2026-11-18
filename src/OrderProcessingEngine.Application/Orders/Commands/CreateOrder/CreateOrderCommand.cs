using OrderProcessingEngine.Application.Common.Messaging;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Application.Orders.Commands.CreateOrder;

public sealed record CreateOrderItemDto(
    Guid ProductId,
    decimal UnitPrice,
    int Quantity);

public sealed record CreateOrderCommand(
    Guid CustomerId,
    string Street,
    string City,
    string PostalCode,
    string Country,
    string Currency,
    IReadOnlyList<CreateOrderItemDto> Items) : ICommand<OrderId>;
