using System.Text.Json;
using OrderProcessingEngine.Application.Common.Interfaces;
using StackExchange.Redis;

namespace OrderProcessingEngine.Infrastructure.Caching;

public sealed class RedisIdempotencyStore : IIdempotencyStore
{
    private const string KeyPrefix = "OrderProcessing_idempotency:";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IConnectionMultiplexer _redis;

    public RedisIdempotencyStore(IConnectionMultiplexer redis)
    {
        _redis = redis;
    }

    public async Task<IdempotencyAcquireResult> TryAcquireAsync(
        string key,
        string? requestHash,
        TimeSpan inFlightTtl,
        CancellationToken cancellationToken = default)
    {
        var db = _redis.GetDatabase();
        var redisKey = FormatKey(key);

        var inFlightRecord = new IdempotencyRecord(
            Status: IdempotencyStatus.InFlight,
            RequestHash: requestHash);

        var payload = JsonSerializer.Serialize(inFlightRecord, JsonOptions);

        // Atomic SET NX EX
        var acquired = await db.StringSetAsync(
            redisKey,
            payload,
            expiry: inFlightTtl,
            when: When.NotExists);

        if (acquired)
        {
            return IdempotencyAcquireResult.Acquired();
        }

        var existingValue = await db.StringGetAsync(redisKey);
        if (existingValue.IsNullOrEmpty)
        {
            return IdempotencyAcquireResult.InFlight();
        }

        var existingRecord = JsonSerializer.Deserialize<IdempotencyRecord>(existingValue.ToString(), JsonOptions);
        if (existingRecord is null)
        {
            return IdempotencyAcquireResult.InFlight();
        }

        // Reject reuse of an Idempotency-Key with a different request payload
        if (!string.IsNullOrEmpty(existingRecord.RequestHash) &&
            !string.Equals(existingRecord.RequestHash, requestHash, StringComparison.Ordinal))
        {
            return IdempotencyAcquireResult.PayloadMismatch();
        }

        if (existingRecord.Status == IdempotencyStatus.InFlight)
        {
            return IdempotencyAcquireResult.InFlight();
        }

        return IdempotencyAcquireResult.Completed(existingRecord);
    }

    public async Task CompleteAsync(
        string key,
        IdempotencyRecord record,
        TimeSpan completedTtl,
        CancellationToken cancellationToken = default)
    {
        var db = _redis.GetDatabase();
        var redisKey = FormatKey(key);
        var payload = JsonSerializer.Serialize(record, JsonOptions);

        await db.StringSetAsync(redisKey, payload, expiry: completedTtl, when: When.Always);
    }

    public async Task ReleaseAsync(
        string key,
        CancellationToken cancellationToken = default)
    {
        var db = _redis.GetDatabase();
        var redisKey = FormatKey(key);

        await db.KeyDeleteAsync(redisKey);
    }

    private static string FormatKey(string key) => $"{KeyPrefix}{key}";
}
