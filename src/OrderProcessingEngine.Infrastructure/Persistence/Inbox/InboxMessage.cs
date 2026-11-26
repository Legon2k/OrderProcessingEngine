namespace OrderProcessingEngine.Infrastructure.Persistence.Inbox;

public sealed class InboxMessage
{
    public Guid Id { get; init; }
    public string Type { get; init; } = string.Empty;
    public DateTime ReceivedOnUtc { get; init; }
    public DateTime ProcessedOnUtc { get; init; }
    public string? TraceId { get; init; }
}
