using OrderProcessingEngine.Domain.Common;
using OrderProcessingEngine.Domain.Common.ValueObjects;
using OrderProcessingEngine.Domain.Exceptions;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Domain.Orders.Entities;

public sealed class OrderItem : Entity<OrderItemId>
{
    public ProductId ProductId { get; private set; }
    public Money UnitPrice { get; private set; }
    public int Quantity { get; private set; }

    public Money TotalPrice => UnitPrice * Quantity;

    internal OrderItem(OrderItemId id, ProductId productId, Money unitPrice, int quantity)
        : base(id)
    {
        if (quantity <= 0)
            throw new DomainRuleViolationException("Quantity must be greater than zero.");

        ProductId = productId;
        UnitPrice = unitPrice;
        Quantity = quantity;
    }

    private OrderItem() { }

    internal void AddQuantity(int additionalQuantity)
    {
        if (additionalQuantity <= 0)
            throw new DomainRuleViolationException("Additional quantity must be greater than zero.");

        Quantity += additionalQuantity;
    }
}
