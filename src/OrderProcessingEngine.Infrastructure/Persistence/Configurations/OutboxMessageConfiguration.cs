using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OrderProcessingEngine.Infrastructure.Persistence.Outbox;

namespace OrderProcessingEngine.Infrastructure.Persistence.Configurations;

public sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages");

        builder.HasKey(m => m.Id);

        builder.Property(m => m.Id)
            .HasColumnName("id");

        builder.Property(m => m.OccurredOnUtc)
            .HasColumnName("occurred_on_utc")
            .IsRequired();

        builder.Property(m => m.Type)
            .HasColumnName("type")
            .HasMaxLength(256)
            .IsRequired();

        builder.Property(m => m.Content)
            .HasColumnName("content")
            .HasColumnType("jsonb")
            .IsRequired();

        builder.Property(m => m.ProcessedOnUtc)
            .HasColumnName("processed_on_utc");

        builder.Property(m => m.Error)
            .HasColumnName("error");

        builder.Property(m => m.RetryCount)
            .HasColumnName("retry_count")
            .HasDefaultValue(0)
            .IsRequired();

        builder.Property(m => m.NextRetryAtUtc)
            .HasColumnName("next_retry_at_utc");

        builder.Property(m => m.IsDeadLettered)
            .HasColumnName("is_dead_lettered")
            .HasDefaultValue(false)
            .IsRequired();

        // Partial index excluding both successfully processed and dead-lettered messages
        builder.HasIndex(m => m.OccurredOnUtc)
            .HasFilter("processed_on_utc IS NULL AND is_dead_lettered = false")
            .HasDatabaseName("ix_outbox_messages_unprocessed");
    }
}
