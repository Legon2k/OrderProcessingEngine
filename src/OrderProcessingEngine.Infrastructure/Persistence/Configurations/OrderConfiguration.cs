using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OrderProcessingEngine.Domain.Common.ValueObjects;
using OrderProcessingEngine.Domain.Orders;
using OrderProcessingEngine.Domain.Orders.ValueObjects;
using OrderProcessingEngine.Infrastructure.Persistence.Interceptors;

namespace OrderProcessingEngine.Infrastructure.Persistence.Configurations;

public sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("orders");

        builder.HasKey(o => o.Id);

        builder.Property<uint>("xmin")
            .HasColumnName("xmin")
            .IsRowVersion();

        // Strongly-Typed ID -> Guid
        builder.Property(o => o.Id)
            .HasColumnName("id")
            .HasConversion(id => id.Value, value => new OrderId(value))
            .ValueGeneratedNever();

        builder.Property(o => o.CustomerId)
            .HasColumnName("customer_id")
            .HasConversion(id => id.Value, value => new CustomerId(value))
            .IsRequired();

        builder.Property(o => o.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(o => o.Currency)
            .HasColumnName("currency")
            .HasConversion(c => c.Code, code => Currency.FromCode(code))
            .HasMaxLength(3)
            .IsRequired();

        // Complex Type для Address (.NET 8/10 нативный тип значения, в одной таблице)
        builder.ComplexProperty(o => o.ShippingAddress, addressBuilder =>
        {
            addressBuilder.Property(a => a.Street)
                .HasColumnName("shipping_street")
                .HasMaxLength(200)
                .IsRequired();

            addressBuilder.Property(a => a.City)
                .HasColumnName("shipping_city")
                .HasMaxLength(100)
                .IsRequired();

            addressBuilder.Property(a => a.PostalCode)
                .HasColumnName("shipping_postal_code")
                .HasMaxLength(20)
                .IsRequired();

            addressBuilder.Property(a => a.Country)
                .HasColumnName("shipping_country")
                .HasMaxLength(100)
                .IsRequired();
        });

        // Маппинг приватного поля _items: доступ напрямую к полю (Field)
        builder.HasMany(o => o.Items)
            .WithOne()
            .HasForeignKey("order_id")
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(o => o.Items)
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        // Игнорируем вычисляемые и доменные свойства
        builder.Ignore(o => o.TotalAmount);
        builder.Ignore(o => o.DomainEvents);

        // Shadow Properties для аудита
        builder.Property<DateTime>(UpdateAuditableEntitiesInterceptor.CreatedAtUtc)
            .HasColumnName("created_at_utc")
            .IsRequired();

        builder.Property<DateTime?>(UpdateAuditableEntitiesInterceptor.UpdatedAtUtc)
            .HasColumnName("updated_at_utc");

        // Composite B-Tree index for unfiltered Keyset Pagination: ORDER BY created_at_utc DESC, id DESC
        builder.HasIndex(UpdateAuditableEntitiesInterceptor.CreatedAtUtc, nameof(Order.Id))
            .IsDescending(true, true)
            .HasDatabaseName("ix_orders_created_at_utc_id_desc");

        // Composite B-Tree index for status-filtered Keyset Pagination
        builder.HasIndex(nameof(Order.Status), UpdateAuditableEntitiesInterceptor.CreatedAtUtc, nameof(Order.Id))
            .IsDescending(false, true, true)
            .HasDatabaseName("ix_orders_status_created_at_utc_id_desc");

        builder.HasIndex(nameof(Order.CustomerId), UpdateAuditableEntitiesInterceptor.CreatedAtUtc, nameof(Order.Id))
            .IsDescending(false, true, true)
            .HasDatabaseName("ix_orders_customer_id_created_at_utc_id_desc");
    }
}
