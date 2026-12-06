using System.Security.Cryptography;

namespace OrderProcessingEngine.Infrastructure.Persistence.Outbox;

public sealed class OutboxMessage
{
    public const int MaxRetries = 5;
    private static readonly TimeSpan BaseRetryDelay = TimeSpan.FromSeconds(5);

    public Guid Id { get; init; }
    public DateTime OccurredOnUtc { get; init; }
    public string Type { get; init; } = string.Empty;
    public string Content { get; init; } = string.Empty;
    public DateTime? ProcessedOnUtc { get; set; }
    public string? Error { get; set; }
    public string? TraceId { get; init; }

    public int RetryCount { get; set; }
    public DateTime? NextRetryAtUtc { get; set; }
    public bool IsDeadLettered { get; set; }

    public void MarkAsProcessed(DateTime utcNow)
    {
        ProcessedOnUtc = utcNow;
        Error = null;
        NextRetryAtUtc = null;
        IsDeadLettered = false;
    }

    public void MarkAsDeadLetter(string error)
    {
        Error = error;
        IsDeadLettered = true;
        NextRetryAtUtc = null;
    }

    /// <summary>
    /// Applies exponential backoff with jitter (5s, 10s, 20s, 40s).
    /// Returns true if the message exceeded MaxRetries and was moved to dead-letter.
    /// </summary>
    public bool RecordFailureAndScheduleRetry(string error, DateTime utcNow)
    {
        RetryCount++;
        Error = error;

        if (RetryCount >= MaxRetries)
        {
            IsDeadLettered = true;
            NextRetryAtUtc = null;
            return true;
        }

        // Exponential backoff: 5s, 10s, 20s, 40s + cryptographic jitter (0..1500ms) to prevent thundering herd
        var backoffSeconds = BaseRetryDelay.TotalSeconds * Math.Pow(2, RetryCount - 1);
        var jitterMs = RandomNumberGenerator.GetInt32(0, 1500);
        NextRetryAtUtc = utcNow.AddSeconds(backoffSeconds).AddMilliseconds(jitterMs);

        return false;
    }
}
