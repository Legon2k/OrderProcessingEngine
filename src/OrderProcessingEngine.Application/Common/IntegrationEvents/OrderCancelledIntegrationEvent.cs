namespace OrderProcessingEngine.Application.Common.IntegrationEvents;

public sealed record OrderCancelledIntegrationEvent(
    Guid EventId,
    DateTime OccurredOnUtc,
    string? TraceParent,
    Guid OrderId,
    string Reason) : IIntegrationEvent;
