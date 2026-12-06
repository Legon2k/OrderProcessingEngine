using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace OrderProcessingEngine.Infrastructure.Persistence.Maintenance;

public sealed class MessageRetentionBackgroundService : BackgroundService
{
    private const int DeleteBatchSize = 5_000;
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromHours(1);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<MessageRetentionBackgroundService> _logger;
    private readonly TimeSpan _retentionPeriod;

    public MessageRetentionBackgroundService(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<MessageRetentionBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        var rawRetentionDays = configuration["Retention:MessageRetentionDays"];
        var retentionDays = int.TryParse(rawRetentionDays, CultureInfo.InvariantCulture, out var parsedDays)
            ? parsedDays
            : 7;

        _retentionPeriod = TimeSpan.FromDays(Math.Max(1, retentionDays));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Message Retention Background Service started (Retention: {Days} days, Interval: {Hours}h).",
            _retentionPeriod.TotalDays,
            CleanupInterval.TotalHours);

        using var timer = new PeriodicTimer(CleanupInterval);

        // Wait for the first tick before purging so startup stays clean and fast
        while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var cutoffUtc = DateTime.UtcNow.Subtract(_retentionPeriod);
                await PurgeExpiredMessagesAsync(cutoffUtc, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while purging expired outbox/inbox messages.");
            }
        }
    }

    public async Task<(int OutboxDeleted, int InboxDeleted)> PurgeExpiredMessagesAsync(
        DateTime cutoffUtc,
        CancellationToken cancellationToken = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var totalOutboxDeleted = 0;
        var totalInboxDeleted = 0;

        // Drain expired processed outbox messages in bounded batches (preserves dead-lettered rows where processed_on_utc IS NULL)
        int deleted;
        do
        {
            deleted = await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""
                 DELETE FROM outbox_messages
                 WHERE id IN (
                     SELECT id
                     FROM outbox_messages
                     WHERE processed_on_utc IS NOT NULL
                       AND processed_on_utc < {cutoffUtc}
                     LIMIT {DeleteBatchSize}
                 )
                 """,
                cancellationToken);

            totalOutboxDeleted += deleted;
        }
        while (deleted == DeleteBatchSize && !cancellationToken.IsCancellationRequested);

        // Drain expired inbox messages in bounded batches
        do
        {
            deleted = await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""
                 DELETE FROM inbox_messages
                 WHERE id IN (
                     SELECT id
                     FROM inbox_messages
                     WHERE processed_on_utc < {cutoffUtc}
                     LIMIT {DeleteBatchSize}
                 )
                 """,
                cancellationToken);

            totalInboxDeleted += deleted;
        }
        while (deleted == DeleteBatchSize && !cancellationToken.IsCancellationRequested);

        if (totalOutboxDeleted > 0 || totalInboxDeleted > 0)
        {
            _logger.LogInformation(
                "Purged {OutboxCount} outbox messages and {InboxCount} inbox messages older than {CutoffUtc:O}.",
                totalOutboxDeleted,
                totalInboxDeleted,
                cutoffUtc);
        }

        return (totalOutboxDeleted, totalInboxDeleted);
    }
}
