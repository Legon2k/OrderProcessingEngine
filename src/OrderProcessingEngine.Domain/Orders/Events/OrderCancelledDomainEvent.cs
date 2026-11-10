using OrderProcessingEngine.Domain.Common;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Domain.Orders.Events;

public sealed record OrderCancelledDomainEvent(OrderId OrderId, string Reason) : IDomainEvent;
