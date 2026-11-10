using OrderProcessingEngine.Domain.Common;
using OrderProcessingEngine.Domain.Common.ValueObjects;
using OrderProcessingEngine.Domain.Exceptions;
using OrderProcessingEngine.Domain.Orders.Entities;
using OrderProcessingEngine.Domain.Orders.Enums;
using OrderProcessingEngine.Domain.Orders.Events;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Domain.Orders;

public sealed class Order : AggregateRoot<OrderId>
{
    private readonly List<OrderItem> _items = [];

    public CustomerId CustomerId { get; private set; }
    public OrderStatus Status { get; private set; }
    public Address ShippingAddress { get; private set; } = null!;
    public Currency Currency { get; private set; }

    public IReadOnlyCollection<OrderItem> Items => _items.AsReadOnly();

    public Money TotalAmount => _items.Count == 0
        ? Money.Zero(Currency)
        : _items.Aggregate(Money.Zero(Currency), (acc, item) => acc + item.TotalPrice);

    private Order() { }

    private Order(OrderId id, CustomerId customerId, Address shippingAddress, Currency currency)
        : base(id)
    {
        CustomerId = customerId;
        ShippingAddress = shippingAddress;
        Currency = currency;
        Status = OrderStatus.PendingPayment;

        RaiseDomainEvent(new OrderCreatedDomainEvent(Id, CustomerId));
    }

    public static Order Create(CustomerId customerId, Address shippingAddress, Currency currency)
    {
        if (customerId.Value == Guid.Empty)
            throw new DomainRuleViolationException("CustomerId cannot be empty.");

        ArgumentNullException.ThrowIfNull(shippingAddress);

        return new Order(OrderId.New(), customerId, shippingAddress, currency);
    }

    public void AddItem(ProductId productId, Money unitPrice, int quantity)
    {
        EnsureOrderCanBeModified();

        if (unitPrice.Currency != Currency)
            throw new DomainRuleViolationException(
                $"Item currency '{unitPrice.Currency}' does not match order currency '{Currency}'.");

        var existingItem = _items.FirstOrDefault(i => i.ProductId == productId);
        if (existingItem is not null)
        {
            if (existingItem.UnitPrice != unitPrice)
                throw new DomainRuleViolationException("Item already exists with a different price.");

            existingItem.AddQuantity(quantity);
            RaiseDomainEvent(new OrderItemAddedDomainEvent(Id, existingItem.Id, productId, quantity));
            return;
        }

        var newItem = new OrderItem(OrderItemId.New(), productId, unitPrice, quantity);
        _items.Add(newItem);

        RaiseDomainEvent(new OrderItemAddedDomainEvent(Id, newItem.Id, productId, quantity));
    }

    public void RemoveItem(OrderItemId orderItemId)
    {
        EnsureOrderCanBeModified();

        var item = _items.FirstOrDefault(i => i.Id == orderItemId)
            ?? throw new DomainRuleViolationException($"Order item with id '{orderItemId.Value}' was not found.");

        _items.Remove(item);
    }

    public void MarkAsPaid()
    {
        if (Status != OrderStatus.PendingPayment)
            throw new DomainRuleViolationException($"Cannot pay order in status '{Status}'.");

        if (_items.Count == 0)
            throw new DomainRuleViolationException("Cannot pay an empty order.");

        Status = OrderStatus.Paid;
        RaiseDomainEvent(new OrderPaidDomainEvent(Id));
    }

    public void Cancel(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainRuleViolationException("Cancellation reason must be provided.");

        if (Status is OrderStatus.Shipped or OrderStatus.Cancelled)
            throw new DomainRuleViolationException($"Cannot cancel order in status '{Status}'.");

        Status = OrderStatus.Cancelled;
        RaiseDomainEvent(new OrderCancelledDomainEvent(Id, reason));
    }

    private void EnsureOrderCanBeModified()
    {
        if (Status != OrderStatus.PendingPayment)
            throw new DomainRuleViolationException($"Order cannot be modified when in status '{Status}'.");
    }
}
