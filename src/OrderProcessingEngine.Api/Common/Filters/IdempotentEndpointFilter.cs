using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using OrderProcessingEngine.Application.Common.Interfaces;

namespace OrderProcessingEngine.Api.Common.Filters;

public sealed class IdempotentEndpointFilter : IEndpointFilter
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";
    public const string ReplayedHeader = "X-Idempotent-Replayed";

    private static readonly TimeSpan InFlightTtl = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan CompletedTtl = TimeSpan.FromHours(24);

    private readonly IIdempotencyStore _store;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly ILogger<IdempotentEndpointFilter> _logger;
    private readonly Func<EndpointFilterInvocationContext, object?>? _payloadExtractor;
    private readonly bool _isRequired;

    public IdempotentEndpointFilter(
        IIdempotencyStore store,
        IOptions<JsonOptions> jsonOptions,
        ILogger<IdempotentEndpointFilter> logger,
        Func<EndpointFilterInvocationContext, object?>? payloadExtractor = null,
        bool isRequired = true)
    {
        _store = store;
        _jsonOptions = jsonOptions.Value.SerializerOptions;
        _logger = logger;
        _payloadExtractor = payloadExtractor;
        _isRequired = isRequired;
    }

    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var httpContext = context.HttpContext;
        var ct = httpContext.RequestAborted;

        // 1. Validate Idempotency-Key header
        if (!httpContext.Request.Headers.TryGetValue(IdempotencyKeyHeader, out var rawKey) ||
            string.IsNullOrWhiteSpace(rawKey.ToString()))
        {
            if (!_isRequired)
            {
                return await next(context);
            }

            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Idempotency.MissingKey",
                detail: $"Header '{IdempotencyKeyHeader}' is required for this endpoint.");
        }

        var idempotencyKey = rawKey.ToString().Trim();
        if (idempotencyKey.Length > 128)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Idempotency.InvalidKey",
                detail: $"Header '{IdempotencyKeyHeader}' must not exceed 128 characters.");
        }

        // Scope key by authenticated user subject + HTTP method + path to prevent cross-user replay
        var userScope = httpContext.User.FindFirst("sub")?.Value ?? "anonymous";
        var scopedKey = $"{userScope}:{httpContext.Request.Method}:{httpContext.Request.Path.Value?.ToLowerInvariant()}:{idempotencyKey}";

        // 2. Compute canonical SHA-256 fingerprint of the bound request DTO (if configured)
        var requestHash = ComputeRequestHash(context);

        // 3. Atomically acquire lock or inspect existing record in Redis
        var acquireResult = await _store.TryAcquireAsync(scopedKey, requestHash, InFlightTtl, ct);

        if (acquireResult.Outcome == IdempotencyAcquireOutcome.PayloadMismatch)
        {
            _logger.LogWarning(
                "Idempotency payload mismatch detected for Idempotency-Key '{Key}'. Returning 422 Unprocessable Entity.",
                idempotencyKey);

            return Results.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Idempotency.PayloadMismatch",
                detail: "The provided Idempotency-Key was already used with a different request payload.");
        }

        if (acquireResult.Outcome == IdempotencyAcquireOutcome.InFlight)
        {
            _logger.LogWarning("Concurrent request detected for Idempotency-Key '{Key}'. Returning 409 Conflict.", idempotencyKey);

            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Idempotency.RequestInFlight",
                detail: "A request with the same Idempotency-Key is currently being processed. Please retry shortly.");
        }

        if (acquireResult.Outcome == IdempotencyAcquireOutcome.Completed && acquireResult.ExistingRecord is not null)
        {
            _logger.LogInformation("Replaying cached idempotent response for Idempotency-Key '{Key}'.", idempotencyKey);
            return BuildReplayedResult(httpContext, acquireResult.ExistingRecord);
        }

        // 4. Execute endpoint handler
        object? result;
        try
        {
            result = await next(context);
        }
        catch
        {
            await _store.ReleaseAsync(scopedKey, CancellationToken.None);
            throw;
        }

        // 5. Persist 2xx responses with RequestHash; release lock for 4xx/5xx
        var statusCode = ExtractStatusCode(result);
        if (statusCode is >= 200 and < 300)
        {
            var record = BuildCompletedRecord(result, statusCode.Value, requestHash);
            await _store.CompleteAsync(scopedKey, record, CompletedTtl, CancellationToken.None);
        }
        else
        {
            await _store.ReleaseAsync(scopedKey, CancellationToken.None);
        }

        return result;
    }

    private string? ComputeRequestHash(EndpointFilterInvocationContext context)
    {
        if (_payloadExtractor is null)
        {
            return null;
        }

        var payload = _payloadExtractor(context);
        if (payload is null)
        {
            return null;
        }

        // Canonical JSON bytes -> SHA-256 lowercase hex (immune to client whitespace formatting)
        var canonicalJsonBytes = JsonSerializer.SerializeToUtf8Bytes(payload, payload.GetType(), _jsonOptions);
        var hashBytes = SHA256.HashData(canonicalJsonBytes);
        return Convert.ToHexStringLower(hashBytes);
    }

    private IdempotencyRecord BuildCompletedRecord(object? result, int statusCode, string? requestHash)
    {
        string? bodyJson = null;
        if (result is IValueHttpResult { Value: not null } valueResult)
        {
            bodyJson = JsonSerializer.Serialize(valueResult.Value, valueResult.Value.GetType(), _jsonOptions);
        }

        var headers = new Dictionary<string, string>();
        if (result?.GetType().GetProperty("Location")?.GetValue(result) is string location &&
            !string.IsNullOrEmpty(location))
        {
            headers["Location"] = location;
        }

        return new IdempotencyRecord(
            Status: IdempotencyStatus.Completed,
            StatusCode: statusCode,
            BodyJson: bodyJson,
            ContentType: bodyJson is not null ? "application/json; charset=utf-8" : null,
            Headers: headers.Count > 0 ? headers : null,
            RequestHash: requestHash);
    }

    private static IResult BuildReplayedResult(HttpContext httpContext, IdempotencyRecord record)
    {
        httpContext.Response.Headers[ReplayedHeader] = "true";

        if (record.Headers is not null)
        {
            foreach (var (headerName, headerValue) in record.Headers)
            {
                httpContext.Response.Headers[headerName] = headerValue;
            }
        }

        return record.BodyJson is not null
            ? Results.Content(record.BodyJson, record.ContentType ?? "application/json; charset=utf-8", statusCode: record.StatusCode)
            : Results.StatusCode(record.StatusCode);
    }

    private static int? ExtractStatusCode(object? result)
    {
        if (result is IStatusCodeHttpResult statusCodeResult)
        {
            return statusCodeResult.StatusCode;
        }

        return result is null ? null : StatusCodes.Status200OK;
    }
}
