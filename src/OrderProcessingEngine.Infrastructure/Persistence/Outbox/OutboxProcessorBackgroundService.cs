using System.Diagnostics;
using System.Text.Json;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OrderProcessingEngine.Application.Common.IntegrationEvents;
using OrderProcessingEngine.Application.Common.Observability;
using OrderProcessingEngine.Domain.Common;
using OrderProcessingEngine.Domain.Orders;
using OrderProcessingEngine.Domain.Orders.Events;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Infrastructure.Persistence.Outbox;

public sealed class OutboxProcessorBackgroundService : BackgroundService
{
    private const int BatchSize = 100;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<OutboxProcessorBackgroundService> _logger;

    public OutboxProcessorBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<OutboxProcessorBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Outbox Processor Background Service started.");

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var processedCount = await ProcessOutboxMessagesAsync(stoppingToken);

                // Adaptive drain-loop: if the batch was full, immediately fetch the next batch without sleeping
                if (processedCount == BatchSize)
                {
                    continue;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error occurred while processing outbox messages.");
            }

            if (!await timer.WaitForNextTickAsync(stoppingToken))
            {
                break;
            }
        }

        _logger.LogInformation("Outbox Processor Background Service stopped.");
    }

    private async Task<int> ProcessOutboxMessagesAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var publisher = scope.ServiceProvider.GetRequiredService<IPublishEndpoint>();

        var strategy = dbContext.Database.CreateExecutionStrategy();
        var processedCount = 0;

        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            // Fetch only eligible pending messages: not processed, not dead-lettered, and backoff window elapsed
            var messages = await dbContext.OutboxMessages
                .FromSqlRaw("""
                    SELECT id, occurred_on_utc, type, content, processed_on_utc, error, "TraceId", retry_count, next_retry_at_utc, is_dead_lettered
                    FROM outbox_messages
                    WHERE processed_on_utc IS NULL
                      AND is_dead_lettered = FALSE
                      AND (next_retry_at_utc IS NULL OR next_retry_at_utc <= NOW())
                    ORDER BY occurred_on_utc
                    LIMIT 100
                    FOR UPDATE SKIP LOCKED
                    """)
                .ToListAsync(cancellationToken);

            processedCount = messages.Count;
            if (processedCount == 0)
            {
                return;
            }

            _logger.LogInformation("Processing batch of {Count} outbox messages.", processedCount);

            var utcNow = DateTime.UtcNow;
            var deserializedEvents = new List<(OutboxMessage Message, object DomainEvent)>(processedCount);

            // 1. Deserialize events (non-retryable poison pills are dead-lettered immediately)
            foreach (var message in messages)
            {
                try
                {
                    var eventType = typeof(IDomainEvent).Assembly.GetType(message.Type)
                                 ?? Type.GetType(message.Type);

                    if (eventType is null)
                    {
                        _logger.LogError(
                            "Dead-lettering outbox message {Id}: event type '{Type}' could not be resolved.",
                            message.Id, message.Type);
                        message.MarkAsDeadLetter($"Type '{message.Type}' could not be resolved.");
                        DiagnosticsConfig.OutboxDeadLetteredCounter.Add(1, new KeyValuePair<string, object?>("reason", "type_not_found"));
                        continue;
                    }

                    var domainEvent = JsonSerializer.Deserialize(message.Content, eventType, JsonOptions);
                    if (domainEvent is null)
                    {
                        _logger.LogError(
                            "Dead-lettering outbox message {Id}: deserialization returned null.",
                            message.Id);
                        message.MarkAsDeadLetter("Deserialization returned null.");
                        DiagnosticsConfig.OutboxDeadLetteredCounter.Add(1, new KeyValuePair<string, object?>("reason", "null_payload"));
                        continue;
                    }

                    deserializedEvents.Add((message, domainEvent));
                }
                catch (JsonException ex)
                {
                    // Corrupted JSON is non-retryable — dead-letter immediately
                    _logger.LogError(ex, "Dead-lettering outbox message {Id} due to corrupted JSON.", message.Id);
                    message.MarkAsDeadLetter(ex.ToString());
                    DiagnosticsConfig.OutboxDeadLetteredCounter.Add(1, new KeyValuePair<string, object?>("reason", "json_error"));
                }
            }

            // 2. Batch-preload Orders for OrderCreatedDomainEvent (eliminates N+1 queries)
            var createdOrderIds = deserializedEvents
                .Select(x => x.DomainEvent)
                .OfType<OrderCreatedDomainEvent>()
                .Select(e => e.OrderId)
                .Distinct()
                .ToList();

            var ordersById = createdOrderIds.Count > 0
                ? await dbContext.Orders
                    .AsNoTracking()
                    .Include(o => o.Items)
                    .Where(o => createdOrderIds.Contains(o.Id))
                    .ToDictionaryAsync(o => o.Id, cancellationToken)
                : new Dictionary<OrderId, Order>();

            // 3. Publish to RabbitMQ with exponential backoff and dead-letter protection on transient failures
            foreach (var (message, domainEvent) in deserializedEvents)
            {
                try
                {
                    ActivityContext.TryParse(message.TraceId, null, out var parentContext);

                    using var activity = DiagnosticsConfig.ActivitySource.StartActivity(
                        "Outbox.Publish",
                        ActivityKind.Producer,
                        parentContext);

                    activity?.SetTag("outbox.message_id", message.Id);
                    activity?.SetTag("outbox.event_type", message.Type);
                    activity?.SetTag("outbox.retry_count", message.RetryCount);

                    await PublishIntegrationEventAsync(domainEvent, message, ordersById, publisher, cancellationToken);

                    message.MarkAsProcessed(DateTime.UtcNow);
                }
                catch (Exception ex)
                {
                    var deadLettered = message.RecordFailureAndScheduleRetry(ex.ToString(), utcNow);

                    if (deadLettered)
                    {
                        _logger.LogError(
                            ex,
                            "Dead-lettering outbox message {Id} after {MaxRetries} failed attempts.",
                            message.Id, OutboxMessage.MaxRetries);
                        DiagnosticsConfig.OutboxDeadLetteredCounter.Add(1, new KeyValuePair<string, object?>("reason", "max_retries_exceeded"));
                    }
                    else
                    {
                        _logger.LogWarning(
                            ex,
                            "Failed to publish outbox message {Id} (attempt {RetryCount}/{MaxRetries}). Next retry at {NextRetryAtUtc:O}.",
                            message.Id, message.RetryCount, OutboxMessage.MaxRetries, message.NextRetryAtUtc);
                    }
                }
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });

        return processedCount;
    }

    private async Task PublishIntegrationEventAsync(
        object domainEvent,
        OutboxMessage message,
        Dictionary<OrderId, Order> ordersById, // Use concrete Dictionary<,> to satisfy CA1859
        IPublishEndpoint publishEndpoint,
        CancellationToken cancellationToken)
    {
        switch (domainEvent)
        {
            case OrderCreatedDomainEvent createdEvent:
            {
                if (!ordersById.TryGetValue(createdEvent.OrderId, out var order))
                {
                    _logger.LogWarning("Order {OrderId} not found while publishing OrderCreatedIntegrationEvent.", createdEvent.OrderId);
                    return;
                }

                var integrationEvent = new OrderCreatedIntegrationEvent(
                    EventId: message.Id,
                    OccurredOnUtc: message.OccurredOnUtc,
                    TraceParent: message.TraceId,
                    OrderId: order.Id.Value,
                    CustomerId: order.CustomerId.Value,
                    Currency: order.Currency.Code,
                    TotalAmount: order.TotalAmount.Amount,
                    Items: order.Items.Select(i => new OrderItemIntegrationDto(
                        i.ProductId.Value,
                        i.Quantity,
                        i.UnitPrice.Amount)).ToList()
                );

                await publishEndpoint.Publish(integrationEvent, context =>
                {
                    if (!string.IsNullOrEmpty(message.TraceId))
                    {
                        context.Headers.Set("traceparent", message.TraceId);
                    }
                }, cancellationToken);

                break;
            }

            case OrderPaidDomainEvent paidEvent:
            {
                var integrationEvent = new OrderPaidIntegrationEvent(
                    EventId: message.Id,
                    OccurredOnUtc: message.OccurredOnUtc,
                    TraceParent: message.TraceId,
                    OrderId: paidEvent.OrderId.Value
                );

                await publishEndpoint.Publish(integrationEvent, context =>
                {
                    if (!string.IsNullOrEmpty(message.TraceId))
                    {
                        context.Headers.Set("traceparent", message.TraceId);
                    }
                }, cancellationToken);

                break;
            }

            case OrderCancelledDomainEvent cancelledEvent:
            {
                var integrationEvent = new OrderCancelledIntegrationEvent(
                    EventId: message.Id,
                    OccurredOnUtc: message.OccurredOnUtc,
                    TraceParent: message.TraceId,
                    OrderId: cancelledEvent.OrderId.Value,
                    Reason: cancelledEvent.Reason
                );

                await publishEndpoint.Publish(integrationEvent, context =>
                {
                    if (!string.IsNullOrEmpty(message.TraceId))
                    {
                        context.Headers.Set("traceparent", message.TraceId);
                    }
                }, cancellationToken);

                break;
            }

            default:
                _logger.LogDebug("No integration event mapping found for domain event type '{Type}'.", domainEvent.GetType().Name);
                break;
        }
    }
}
