namespace OrderProcessingEngine.Application.Common.IntegrationEvents;

public sealed record OrderPaidIntegrationEvent(
    Guid EventId,
    DateTime OccurredOnUtc,
    string? TraceParent,
    Guid OrderId) : IIntegrationEvent;
