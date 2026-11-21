using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OrderProcessingEngine.Application.Common.Events;
using OrderProcessingEngine.Domain.Common;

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

        // Опрашиваем очередь каждые 5 секунд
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
        var publisher = scope.ServiceProvider.GetRequiredService<IPublisher>();

        // Оборачиваем весь транзакционный блок в CreateExecutionStrategy
        var strategy = dbContext.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            // Конкурентная выборка батча сообщений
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

            _logger.LogInformation("Found {Count} unprocessed outbox messages.", messages.Count);

            foreach (var message in messages)
            {
                try
                {
                    // Ищем тип события сначала в сборке Domain, затем глобально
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

                    var notificationType = typeof(DomainEventNotification<>).MakeGenericType(eventType);
                    var notification = Activator.CreateInstance(notificationType, domainEvent);

                    if (notification is INotification mediatrNotification)
                    {
                        _logger.LogInformation("Dispatching domain event '{Type}' (Outbox ID: {Id}, TraceId: {TraceId}).",
                            message.Type, message.Id, message.TraceId);

                        await publisher.Publish(mediatrNotification, cancellationToken);
                    }

                    message.ProcessedOnUtc = DateTime.UtcNow;
                    message.Error = null;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to process outbox message {Id}.", message.Id);
                    message.Error = ex.ToString();
                }
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
    }

}
