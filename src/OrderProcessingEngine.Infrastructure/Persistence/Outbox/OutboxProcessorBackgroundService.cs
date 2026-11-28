using OrderProcessingEngine.Application.Common.Observability;
using System.Diagnostics;
using System.Text.Json;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OrderProcessingEngine.Application.Common.IntegrationEvents;
using OrderProcessingEngine.Domain.Common;
using OrderProcessingEngine.Domain.Orders;
using OrderProcessingEngine.Domain.Orders.Events;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Infrastructure.Persistence.Outbox;

public sealed class OutboxProcessorBackgroundService : BackgroundService
{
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

        while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await ProcessOutboxMessagesAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error occurred while processing outbox messages.");
            }
        }

        _logger.LogInformation("Outbox Processor Background Service stopped.");
    }

    private async Task ProcessOutboxMessagesAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var publishEndpoint = scope.ServiceProvider.GetRequiredService<IPublishEndpoint>();

        var strategy = dbContext.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            // Fetch pending messages safely across multiple pod replicas
            var messages = await dbContext.OutboxMessages
                .FromSqlRaw("""
                    SELECT id, occurred_on_utc, type, content, processed_on_utc, error, "TraceId"
                    FROM outbox_messages
                    WHERE processed_on_utc IS NULL
                    ORDER BY occurred_on_utc
                    LIMIT 20
                    FOR UPDATE SKIP LOCKED
                    """)
                .ToListAsync(cancellationToken);

            if (messages.Count == 0)
            {
                return;
            }

            _logger.LogInformation("Found {Count} unprocessed outbox messages to publish to RabbitMQ.", messages.Count);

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

                    // Reconstruct parent ActivityContext from the W3C traceparent stored in Outbox
                    ActivityContext.TryParse(message.TraceId, null, out var parentContext);

                    // Start a child span linked to the original HTTP request trace
                    // MassTransit automatically propagates Activity.Current through RabbitMQ headers
                    using var activity = DiagnosticsConfig.ActivitySource.StartActivity(
                        name: "Outbox.Publish",
                        ActivityKind.Producer,
                        parentContext);

                    activity?.SetTag("outbox.message_id", message.Id);
                    activity?.SetTag("outbox.event_type", message.Type);

                    // Map domain event to external Integration Event and publish to RabbitMQ
                    await PublishIntegrationEventAsync(domainEvent, message, dbContext, publishEndpoint, cancellationToken);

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
    }

    private async Task PublishIntegrationEventAsync(
        object domainEvent,
        OutboxMessage message,
        ApplicationDbContext dbContext,
        IPublishEndpoint publishEndpoint,
        CancellationToken cancellationToken)
    {
        switch (domainEvent)
        {
            case OrderCreatedDomainEvent createdEvent:
            {
                // Fetch full order details including items for downstream integration consumers
                var order = await dbContext.Orders
                    .AsNoTracking()
                    .Include(o => o.Items)
                    .FirstOrDefaultAsync(o => o.Id == createdEvent.OrderId, cancellationToken);

                if (order is null)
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

                _logger.LogInformation("Publishing OrderCreatedIntegrationEvent to RabbitMQ (OrderId: {OrderId}, TraceId: {TraceId}).",
                    order.Id.Value, message.TraceId);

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

                _logger.LogInformation("Publishing OrderPaidIntegrationEvent to RabbitMQ (OrderId: {OrderId}, TraceId: {TraceId}).",
                    paidEvent.OrderId.Value, message.TraceId);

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
