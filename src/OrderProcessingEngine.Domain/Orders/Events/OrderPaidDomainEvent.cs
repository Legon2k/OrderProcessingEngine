using OrderProcessingEngine.Domain.Common;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Domain.Orders.Events;

public sealed record OrderPaidDomainEvent(OrderId OrderId) : IDomainEvent;
