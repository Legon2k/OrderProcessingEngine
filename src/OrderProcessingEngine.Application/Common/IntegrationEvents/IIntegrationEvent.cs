namespace OrderProcessingEngine.Application.Common.IntegrationEvents;

public interface IIntegrationEvent
{
    Guid EventId { get; }
    DateTime OccurredOnUtc { get; }
    string? TraceParent { get; }
}
