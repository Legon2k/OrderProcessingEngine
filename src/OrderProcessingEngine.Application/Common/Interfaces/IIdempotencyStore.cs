namespace OrderProcessingEngine.Application.Common.Interfaces;

public enum IdempotencyStatus
{
    InFlight = 1,
    Completed = 2
}

public sealed record IdempotencyRecord(
    IdempotencyStatus Status,
    int StatusCode = 0,
    string? BodyJson = null,
    string? ContentType = null,
    IReadOnlyDictionary<string, string>? Headers = null);

public enum IdempotencyAcquireOutcome
{
    Acquired = 1,
    InFlight = 2,
    Completed = 3
}

public sealed record IdempotencyAcquireResult(
    IdempotencyAcquireOutcome Outcome,
    IdempotencyRecord? ExistingRecord = null)
{
    public static IdempotencyAcquireResult Acquired() => new(IdempotencyAcquireOutcome.Acquired);
    public static IdempotencyAcquireResult InFlight() => new(IdempotencyAcquireOutcome.InFlight);
    public static IdempotencyAcquireResult Completed(IdempotencyRecord record) => new(IdempotencyAcquireOutcome.Completed, record);
}

public interface IIdempotencyStore
{
    Task<IdempotencyAcquireResult> TryAcquireAsync(
        string key,
        TimeSpan inFlightTtl,
        CancellationToken cancellationToken = default);

    Task CompleteAsync(
        string key,
        IdempotencyRecord record,
        TimeSpan completedTtl,
        CancellationToken cancellationToken = default);

    Task ReleaseAsync(
        string key,
        CancellationToken cancellationToken = default);
}
