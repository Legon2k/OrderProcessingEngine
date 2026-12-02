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
        TimeSpan inFlightTtl,
        CancellationToken cancellationToken = default)
    {
        var db = _redis.GetDatabase();
        var redisKey = FormatKey(key);

        var inFlightRecord = new IdempotencyRecord(IdempotencyStatus.InFlight);
        var payload = JsonSerializer.Serialize(inFlightRecord, JsonOptions);

        // Atomic SET NX EX: succeeds only if no request with this key is active or completed
        var acquired = await db.StringSetAsync(
            redisKey,
            payload,
            expiry: inFlightTtl,
            when: When.NotExists);

        if (acquired)
        {
            return IdempotencyAcquireResult.Acquired();
        }

        // Key already exists — inspect whether it is still InFlight or already Completed
        var existingValue = await db.StringGetAsync(redisKey);
        if (existingValue.IsNullOrEmpty)
        {
            // Edge case: key expired right between SET NX and GET — ask client to retry
            return IdempotencyAcquireResult.InFlight();
        }

        var existingRecord = JsonSerializer.Deserialize<IdempotencyRecord>(existingValue.ToString(), JsonOptions);
        if (existingRecord is null || existingRecord.Status == IdempotencyStatus.InFlight)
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
