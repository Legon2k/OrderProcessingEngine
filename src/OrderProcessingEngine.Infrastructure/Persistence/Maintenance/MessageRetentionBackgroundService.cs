using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OrderProcessingEngine.Application.Common.Observability;

namespace OrderProcessingEngine.Infrastructure.Persistence.Maintenance;

public sealed class MessageRetentionBackgroundService : BackgroundService
{
    private const int DeleteBatchSize = 5_000;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<MessageRetentionBackgroundService> _logger;
    private readonly TimeSpan _retentionPeriod;
    private readonly TimeSpan _cleanupInterval;

    public MessageRetentionBackgroundService(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<MessageRetentionBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        var retentionDays = int.TryParse(
            configuration["Retention:MessageRetentionDays"],
            CultureInfo.InvariantCulture,
            out var parsedDays) ? parsedDays : 7;

        var intervalSeconds = int.TryParse(
            configuration["Retention:CleanupIntervalSeconds"],
            CultureInfo.InvariantCulture,
            out var parsedSeconds) ? parsedSeconds : 3600; // Default: 1 hour

        _retentionPeriod = TimeSpan.FromDays(Math.Max(1, retentionDays));
        _cleanupInterval = TimeSpan.FromSeconds(Math.Max(5, intervalSeconds));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Message Retention Background Service started (Retention: {Days}d, Interval: {Seconds}s).",
            _retentionPeriod.TotalDays,
            _cleanupInterval.TotalSeconds);

        using var timer = new PeriodicTimer(_cleanupInterval);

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
        // Emit a dedicated OTel span visible in Aspire Dashboard Traces
        using var activity = DiagnosticsConfig.ActivitySource.StartActivity("Maintenance.PurgeExpiredMessages");
        activity?.SetTag("retention.cutoff_utc", cutoffUtc.ToString("O"));

        using var scope = _scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var totalOutboxDeleted = 0;
        var totalInboxDeleted = 0;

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

        activity?.SetTag("retention.outbox_deleted", totalOutboxDeleted);
        activity?.SetTag("retention.inbox_deleted", totalInboxDeleted);

        // Always log a heartbeat summary per sweep so operations can verify liveness
        _logger.LogInformation(
            "Retention sweep completed: purged {OutboxCount} outbox and {InboxCount} inbox messages older than {CutoffUtc:O}.",
            totalOutboxDeleted,
            totalInboxDeleted,
            cutoffUtc);

        return (totalOutboxDeleted, totalInboxDeleted);
    }
}
