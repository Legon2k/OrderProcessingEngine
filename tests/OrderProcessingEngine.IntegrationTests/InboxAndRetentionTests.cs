using AwesomeAssertions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OrderProcessingEngine.Application.Common.IntegrationEvents;
using OrderProcessingEngine.Infrastructure.Persistence;
using OrderProcessingEngine.Infrastructure.Persistence.Inbox;
using OrderProcessingEngine.Infrastructure.Persistence.Maintenance;
using OrderProcessingEngine.Infrastructure.Persistence.Outbox;
using Xunit;

namespace OrderProcessingEngine.IntegrationTests;

[Collection(IntegrationTestSuite.Name)]
public sealed class InboxAndRetentionTests(IntegrationTestWebAppFactory factory)
{
    [Fact]
    public async Task InboxConsumer_WhenDuplicateEventDeliveredConcurrentlyAndSequentially_ShouldProcessOnce()
    {
        // Ensure TestServer host and MassTransit bus are running
        _ = factory.CreateClient();

        var duplicateEventId = Guid.NewGuid();
        var integrationEvent = new OrderCreatedIntegrationEvent(
            EventId: duplicateEventId,
            OccurredOnUtc: DateTime.UtcNow,
            TraceParent: null,
            OrderId: Guid.NewGuid(),
            CustomerId: Guid.NewGuid(),
            Currency: "USD",
            TotalAmount: 150.00m,
            Items: [new(Guid.NewGuid(), Quantity: 3, UnitPrice: 50.00m)]);

        // Act 1: Publish 3 concurrent duplicates to trigger TOCTOU / PostgreSQL 23505 race handling
        var bus = factory.Services.GetRequiredService<IBus>();
        await Task.WhenAll(
            bus.Publish(integrationEvent),
            bus.Publish(integrationEvent),
            bus.Publish(integrationEvent));

        // Wait until recorded in inbox_messages
        var timeout = DateTime.UtcNow.AddSeconds(10);
        InboxMessage? recordedMessage = null;

        while (DateTime.UtcNow < timeout)
        {
            using var scope = factory.Services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            recordedMessage = await dbContext.InboxMessages
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == duplicateEventId);

            if (recordedMessage is not null)
            {
                break;
            }

            await Task.Delay(250);
        }

        recordedMessage.Should().NotBeNull("the first delivery must be recorded in inbox_messages");
        var originalProcessedAt = recordedMessage!.ProcessedOnUtc;

        // Act 2: Publish a 4th sequential duplicate after Inbox record is committed
        await bus.Publish(integrationEvent);
        await Task.Delay(1000);

        // Assert: Still strictly 1 record in inbox_messages with unchanged timestamp
        using (var scope = factory.Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var matchingRows = await dbContext.InboxMessages
                .AsNoTracking()
                .Where(m => m.Id == duplicateEventId)
                .ToListAsync();

            matchingRows.Should().ContainSingle();
            matchingRows[0].ProcessedOnUtc.Should().Be(originalProcessedAt);
        }
    }

    [Fact]
    public async Task MessageRetentionService_ShouldPurgeExpiredProcessedRows_AndKeepRecentAndDeadLettered()
    {
        _ = factory.CreateClient();

        var now = DateTime.UtcNow;
        var oldOutboxId = Guid.NewGuid();
        var recentOutboxId = Guid.NewGuid();
        var oldDeadLetterId = Guid.NewGuid();
        var oldInboxId = Guid.NewGuid();
        var recentInboxId = Guid.NewGuid();

        using (var scope = factory.Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            dbContext.OutboxMessages.AddRange(
                new OutboxMessage
                {
                    Id = oldOutboxId,
                    OccurredOnUtc = now.AddDays(-10),
                    ProcessedOnUtc = now.AddDays(-10),
                    Type = "OldProcessedEvent",
                    Content = "{}"
                },
                new OutboxMessage
                {
                    Id = recentOutboxId,
                    OccurredOnUtc = now.AddHours(-1),
                    ProcessedOnUtc = now.AddHours(-1),
                    Type = "RecentProcessedEvent",
                    Content = "{}"
                },
                new OutboxMessage
                {
                    Id = oldDeadLetterId,
                    OccurredOnUtc = now.AddDays(-15),
                    ProcessedOnUtc = null,
                    IsDeadLettered = true,
                    Error = "Permanent failure",
                    Type = "OldDeadLetterEvent",
                    Content = "{}"
                });

            dbContext.InboxMessages.AddRange(
                new InboxMessage
                {
                    Id = oldInboxId,
                    Type = "OldInboxEvent",
                    ReceivedOnUtc = now.AddDays(-10),
                    ProcessedOnUtc = now.AddDays(-10)
                },
                new InboxMessage
                {
                    Id = recentInboxId,
                    Type = "RecentInboxEvent",
                    ReceivedOnUtc = now.AddHours(-1),
                    ProcessedOnUtc = now.AddHours(-1)
                });

            await dbContext.SaveChangesAsync();
        }

        // Act: Purge messages older than 7 days
        var retentionService = factory.Services.GetRequiredService<MessageRetentionBackgroundService>();
        var (outboxDeleted, inboxDeleted) = await retentionService.PurgeExpiredMessagesAsync(now.AddDays(-7));

        // Assert
        outboxDeleted.Should().BeGreaterThanOrEqualTo(1);
        inboxDeleted.Should().BeGreaterThanOrEqualTo(1);

        using (var scope = factory.Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            (await dbContext.OutboxMessages.AnyAsync(m => m.Id == oldOutboxId)).Should().BeFalse();
            (await dbContext.OutboxMessages.AnyAsync(m => m.Id == recentOutboxId)).Should().BeTrue();
            (await dbContext.OutboxMessages.AnyAsync(m => m.Id == oldDeadLetterId))
                .Should().BeTrue("dead-lettered poison pills must never be purged automatically");

            (await dbContext.InboxMessages.AnyAsync(m => m.Id == oldInboxId)).Should().BeFalse();
            (await dbContext.InboxMessages.AnyAsync(m => m.Id == recentInboxId)).Should().BeTrue();
        }
    }
}
