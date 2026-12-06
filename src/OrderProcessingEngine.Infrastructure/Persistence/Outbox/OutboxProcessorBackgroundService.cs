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

            // Fetch up to 100 pending messages safely across concurrent replicas
            var messages = await dbContext.OutboxMessages
                .FromSqlRaw("""
                    SELECT id, occurred_on_utc, type, content, processed_on_utc, error, "TraceId"
                    FROM outbox_messages
                    WHERE processed_on_utc IS NULL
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

            // 1. Deserialize all valid events in the batch first
            var deserializedEvents = new List<(OutboxMessage Message, object DomainEvent)>(processedCount);

            foreach (var message in messages)
            {
                try
                {
                    var eventType = typeof(IDomainEvent).Assembly.GetType(message.Type)
                                 ?? Type.GetType(message.Type);

                    if (eventType is null)
                    {
                        _logger.LogWarning("Could not resolve event type '{Type}'. Skipping message {Id}.", message.Type, message.Id);
                        message.Error = $"Type '{message.Type}' could not be resolved.";
                        message.ProcessedOnUtc = DateTime.UtcNow;
                        continue;
                    }

                    var domainEvent = JsonSerializer.Deserialize(message.Content, eventType, JsonOptions);
                    if (domainEvent is null)
                    {
                        _logger.LogWarning("Failed to deserialize outbox message {Id} content.", message.Id);
                        message.Error = "Deserialization returned null.";
                        message.ProcessedOnUtc = DateTime.UtcNow;
                        continue;
                    }

                    deserializedEvents.Add((message, domainEvent));
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to deserialize outbox message {Id}.", message.Id);
                    message.Error = ex.ToString();
                }
            }

            // 2. Batch-preload Orders for all OrderCreatedDomainEvent items (eliminates N+1 queries)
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

            // 3. Publish integration events to RabbitMQ preserving W3C traceparent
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

                    await PublishIntegrationEventAsync(domainEvent, message, ordersById, publisher, cancellationToken);

                    message.ProcessedOnUtc = DateTime.UtcNow;
                    message.Error = null;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to publish outbox message {Id} to RabbitMQ.", message.Id);
                    message.Error = ex.ToString();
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

            default:
                _logger.LogDebug("No integration event mapping found for domain event type '{Type}'.", domainEvent.GetType().Name);
                break;
        }
    }
}
