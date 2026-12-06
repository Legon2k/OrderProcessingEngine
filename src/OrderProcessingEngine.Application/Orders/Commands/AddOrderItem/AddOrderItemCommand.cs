using OrderProcessingEngine.Application.Common.Messaging;

namespace OrderProcessingEngine.Application.Orders.Commands.AddOrderItem;

public sealed record AddOrderItemCommand(
    Guid OrderId,
    Guid ProductId,
    decimal UnitPrice,
    string Currency,
    int Quantity) : ICommand;
