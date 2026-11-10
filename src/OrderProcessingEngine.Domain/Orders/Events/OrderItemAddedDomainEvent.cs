using OrderProcessingEngine.Domain.Common;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Domain.Orders.Events;

public sealed record OrderItemAddedDomainEvent(
    OrderId OrderId,
    OrderItemId ItemId,
    ProductId ProductId,
    int Quantity) : IDomainEvent;
