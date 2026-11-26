using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using OrderProcessingEngine.Application.Common.IntegrationEvents;
using OrderProcessingEngine.Infrastructure.Persistence;
using OrderProcessingEngine.Infrastructure.Persistence.Inbox;

namespace OrderProcessingEngine.Infrastructure.Consumers;

public sealed class OrderCreatedIntegrationEventConsumer : IConsumer<OrderCreatedIntegrationEvent>
{
    private readonly ApplicationDbContext _dbContext;
    private readonly ILogger<OrderCreatedIntegrationEventConsumer> _logger;

    public OrderCreatedIntegrationEventConsumer(
        ApplicationDbContext dbContext,
        ILogger<OrderCreatedIntegrationEventConsumer> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task Consume(ConsumeContext<OrderCreatedIntegrationEvent> context)
    {
        var message = context.Message;
        var eventId = message.EventId;

        // 1. Initial fast check to avoid work if already processed
        var alreadyProcessed = await _dbContext.InboxMessages
            .AnyAsync(m => m.Id == eventId, context.CancellationToken);

        if (alreadyProcessed)
        {
            _logger.LogWarning(
                "⚡ [INBOX DUPLICATE DETECTED] Message {EventId} for Order #{OrderId} was already processed. Skipping.",
                eventId, message.OrderId);
            return;
        }

        var strategy = _dbContext.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(context.CancellationToken);

            try
            {
                // Business side-effects
                _logger.LogInformation(
                    "📦 [INBOX CONSUMER] Reserving inventory for Order #{OrderId} ({ItemCount} items, Total: {Total:F2} {Currency}).",
                    message.OrderId, message.Items.Count, message.TotalAmount, message.Currency);

                await Task.Delay(50, context.CancellationToken);

                // Register in Inbox
                var inboxMessage = new InboxMessage
                {
                    Id = eventId,
                    Type = message.GetType().FullName ?? message.GetType().Name,
                    ReceivedOnUtc = DateTime.UtcNow,
                    ProcessedOnUtc = DateTime.UtcNow,
                    TraceId = message.TraceParent
                };

                _dbContext.InboxMessages.Add(inboxMessage);

                await _dbContext.SaveChangesAsync(context.CancellationToken);
                await transaction.CommitAsync(context.CancellationToken);

                _logger.LogInformation("✅ [INBOX CONSUMER] Successfully processed and recorded message {EventId} into Inbox.", eventId);
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                // Concurrency race condition: another instance committed this EventId concurrently!
                _logger.LogWarning(
                    "⚡ [INBOX CONCURRENT DUPLICATE] Message {EventId} was committed concurrently by another instance. Rolling back gracefully.",
                    eventId);

                await transaction.RollbackAsync(context.CancellationToken);
                // Graceful ACK: do NOT re-throw, message is safely processed by the winning instance
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ [INBOX CONSUMER] Failed to process message {EventId} for Order #{OrderId}.", eventId, message.OrderId);
                await transaction.RollbackAsync(context.CancellationToken);
                throw; // Real error: re-throw to allow MassTransit retries
            }
        });
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        return ex.InnerException is PostgresException pgEx
            && pgEx.SqlState == PostgresErrorCodes.UniqueViolation; // Code "23505"
    }
}
