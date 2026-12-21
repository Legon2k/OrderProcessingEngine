using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OrderProcessingEngine.Infrastructure.Persistence;
using OrderProcessingEngine.Infrastructure.Persistence.Outbox;
using Xunit;

namespace OrderProcessingEngine.IntegrationTests;

[Collection(IntegrationTestSuite.Name)]
public sealed class OutboxResilienceTests(IntegrationTestWebAppFactory factory)
{
    [Fact]
    public void RecordFailureAndScheduleRetry_ShouldApplyExponentialBackoff_AndDeadLetterOnMaxRetries()
    {
        // Arrange
        var message = new OutboxMessage
        {
            Id = Guid.NewGuid(),
            OccurredOnUtc = DateTime.UtcNow,
            Type = "TestEvent",
            Content = "{}"
        };

        var now = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
        var expectedMinDelaysSeconds = new[] { 5d, 10d, 20d, 40d };

        // Act & Assert: Attempts 1..4 schedule exponential backoff (5s, 10s, 20s, 40s + 0..1.5s jitter)
        for (var attempt = 0; attempt < expectedMinDelaysSeconds.Length; attempt++)
        {
            var isDeadLettered = message.RecordFailureAndScheduleRetry($"Transient error #{attempt + 1}", now);

            isDeadLettered.Should().BeFalse();
            message.IsDeadLettered.Should().BeFalse();
            message.RetryCount.Should().Be(attempt + 1);
            message.NextRetryAtUtc.Should().NotBeNull();

            var actualDelaySeconds = (message.NextRetryAtUtc!.Value - now).TotalSeconds;
            actualDelaySeconds.Should().BeInRange(
                expectedMinDelaysSeconds[attempt],
                expectedMinDelaysSeconds[attempt] + 1.5);
        }

        // Act & Assert: Attempt 5 exceeds MaxRetries -> moves to dead-letter
        var movedToDeadLetter = message.RecordFailureAndScheduleRetry("Final error #5", now);

        movedToDeadLetter.Should().BeTrue();
        message.IsDeadLettered.Should().BeTrue();
        message.RetryCount.Should().Be(OutboxMessage.MaxRetries);
        message.NextRetryAtUtc.Should().BeNull();
        message.ProcessedOnUtc.Should().BeNull();
    }

    [Fact]
    public async Task OutboxWorker_WithPoisonPillAndFutureRetry_ShouldDeadLetterPoisonPill_AndSkipFutureRetry()
    {
        // Ensure TestServer host and background worker are running
        _ = factory.CreateClient();

        var poisonPillId = Guid.NewGuid();
        var futureRetryId = Guid.NewGuid();

        using (var scope = factory.Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            dbContext.OutboxMessages.AddRange(
                new OutboxMessage
                {
                    Id = poisonPillId,
                    OccurredOnUtc = DateTime.UtcNow,
                    Type = "OrderProcessingEngine.Domain.Orders.Events.NonExistentPoisonEvent",
                    Content = "{}"
                },
                new OutboxMessage
                {
                    Id = futureRetryId,
                    OccurredOnUtc = DateTime.UtcNow,
                    Type = "OrderProcessingEngine.Domain.Orders.Events.NonExistentFutureEvent",
                    Content = "{}",
                    RetryCount = 2,
                    NextRetryAtUtc = DateTime.UtcNow.AddHours(1) // Scheduled far in the future
                });

            await dbContext.SaveChangesAsync();
        }

        // Wait for worker tick to dead-letter the poison pill
        var timeout = DateTime.UtcNow.AddSeconds(10);
        OutboxMessage? poisonPill = null;

        while (DateTime.UtcNow < timeout)
        {
            using var scope = factory.Services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            poisonPill = await dbContext.OutboxMessages
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == poisonPillId);

            if (poisonPill is { IsDeadLettered: true })
            {
                break;
            }

            await Task.Delay(500);
        }

        // Assert 1: Poison pill was dead-lettered cleanly without marking ProcessedOnUtc
        poisonPill.Should().NotBeNull();
        poisonPill!.IsDeadLettered.Should().BeTrue();
        poisonPill.ProcessedOnUtc.Should().BeNull();
        poisonPill.Error.Should().Contain("could not be resolved");

        // Assert 2: Future-scheduled retry message was NOT touched by the worker
        using (var scope = factory.Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var futureMsg = await dbContext.OutboxMessages
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == futureRetryId);

            futureMsg.Should().NotBeNull();
            futureMsg!.IsDeadLettered.Should().BeFalse();
            futureMsg.RetryCount.Should().Be(2);
            futureMsg.ProcessedOnUtc.Should().BeNull();
        }
    }
}
