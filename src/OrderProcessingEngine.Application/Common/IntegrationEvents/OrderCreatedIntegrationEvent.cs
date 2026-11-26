namespace OrderProcessingEngine.Application.Common.IntegrationEvents;

public sealed record OrderCreatedIntegrationEvent(
    Guid EventId,
    DateTime OccurredOnUtc,
    string? TraceParent,
    Guid OrderId,
    Guid CustomerId,
    string Currency,
    decimal TotalAmount,
    IReadOnlyList<OrderItemIntegrationDto> Items) : IIntegrationEvent;

public sealed record OrderItemIntegrationDto(
    Guid ProductId,
    int Quantity,
    decimal UnitPrice);
