using AwesomeAssertions;
using OrderProcessingEngine.Domain.Common.ValueObjects;
using OrderProcessingEngine.Domain.Exceptions;
using OrderProcessingEngine.Domain.Orders;
using OrderProcessingEngine.Domain.Orders.Enums;
using OrderProcessingEngine.Domain.Orders.Events;
using OrderProcessingEngine.Domain.Orders.ValueObjects;
using Xunit;

namespace OrderProcessingEngine.Domain.UnitTests.Orders;

public sealed class OrderTests
{
    private static Address CreateValidAddress() =>
        new("Baker Street 221B", "London", "NW1 6XE", "United Kingdom");

    [Fact]
    public void Create_WithValidParameters_ShouldInitializeOrderAndRaiseOrderCreatedEvent()
    {
        // Arrange
        var customerId = CustomerId.New();
        var address = CreateValidAddress();
        var currency = Currency.USD;

        // Act
        var order = Order.Create(customerId, address, currency);

        // Assert
        order.Id.Value.Should().NotBeEmpty();
        order.CustomerId.Should().Be(customerId);
        order.Status.Should().Be(OrderStatus.PendingPayment);
        order.Currency.Should().Be(currency);
        order.ShippingAddress.Should().Be(address);
        order.Items.Should().BeEmpty();
        order.TotalAmount.Should().Be(Money.Zero(currency));

        // Проверяем генерацию доменного события
        order.DomainEvents.Should().ContainSingle()
            .Which.Should().BeOfType<OrderCreatedDomainEvent>()
            .Which.Should().Match<OrderCreatedDomainEvent>(e =>
                e.OrderId == order.Id && e.CustomerId == customerId);
    }

    [Fact]
    public void Create_WithEmptyCustomerId_ShouldThrowDomainRuleViolationException()
    {
        // Act
        var act = () => Order.Create(CustomerId.Empty, CreateValidAddress(), Currency.USD);

        // Assert
        act.Should().Throw<DomainRuleViolationException>()
            .WithMessage("CustomerId cannot be empty.");
    }

    [Fact]
    public void AddItem_WhenOrderIsPending_ShouldAddItemAndRaiseOrderItemAddedEvent()
    {
        // Arrange
        var order = Order.Create(CustomerId.New(), CreateValidAddress(), Currency.USD);
        var productId = ProductId.New();
        var price = new Money(50m, Currency.USD);

        // Act
        order.AddItem(productId, price, quantity: 2);

        // Assert
        order.Items.Should().HaveCount(1);
        var item = order.Items.First();
        item.ProductId.Should().Be(productId);
        item.UnitPrice.Should().Be(price);
        item.Quantity.Should().Be(2);
        order.TotalAmount.Should().Be(new Money(100m, Currency.USD));

        order.DomainEvents.OfType<OrderItemAddedDomainEvent>()
            .Should().ContainSingle()
            .Which.Should().Match<OrderItemAddedDomainEvent>(e =>
                e.OrderId == order.Id && e.ProductId == productId && e.Quantity == 2);
    }

    [Fact]
    public void AddItem_WithExistingProduct_ShouldIncreaseQuantityInsteadOfAddingNewItem()
    {
        // Arrange
        var order = Order.Create(CustomerId.New(), CreateValidAddress(), Currency.USD);
        var productId = ProductId.New();
        var price = new Money(40m, Currency.USD);

        order.AddItem(productId, price, quantity: 2);

        // Act
        order.AddItem(productId, price, quantity: 3);

        // Assert
        order.Items.Should().HaveCount(1);
        order.Items.First().Quantity.Should().Be(5);
        order.TotalAmount.Should().Be(new Money(200m, Currency.USD));
    }

    [Fact]
    public void AddItem_WithDifferentCurrency_ShouldThrowDomainRuleViolationException()
    {
        // Arrange
        var order = Order.Create(CustomerId.New(), CreateValidAddress(), Currency.USD);
        var itemInEur = new Money(50m, Currency.EUR);

        // Act
        var act = () => order.AddItem(ProductId.New(), itemInEur, quantity: 1);

        // Assert
        act.Should().Throw<DomainRuleViolationException>()
            .WithMessage("*does not match order currency*");
    }

    [Fact]
    public void MarkAsPaid_WhenOrderHasItems_ShouldChangeStatusToPaidAndRaiseOrderPaidEvent()
    {
        // Arrange
        var order = Order.Create(CustomerId.New(), CreateValidAddress(), Currency.USD);
        order.AddItem(ProductId.New(), new Money(100m, Currency.USD), quantity: 1);

        // Act
        order.MarkAsPaid();

        // Assert
        order.Status.Should().Be(OrderStatus.Paid);
        order.DomainEvents.OfType<OrderPaidDomainEvent>()
            .Should().ContainSingle()
            .Which.OrderId.Should().Be(order.Id);
    }

    [Fact]
    public void MarkAsPaid_WhenOrderIsEmpty_ShouldThrowDomainRuleViolationException()
    {
        // Arrange
        var order = Order.Create(CustomerId.New(), CreateValidAddress(), Currency.USD);

        // Act
        var act = () => order.MarkAsPaid();

        // Assert
        act.Should().Throw<DomainRuleViolationException>()
            .WithMessage("Cannot pay an empty order.");
    }

    [Fact]
    public void Cancel_WhenOrderIsPending_ShouldChangeStatusToCancelledAndRaiseOrderCancelledEvent()
    {
        // Arrange
        var order = Order.Create(CustomerId.New(), CreateValidAddress(), Currency.USD);

        // Act
        order.Cancel("Customer changed mind");

        // Assert
        order.Status.Should().Be(OrderStatus.Cancelled);
        order.DomainEvents.OfType<OrderCancelledDomainEvent>()
            .Should().ContainSingle()
            .Which.Should().Match<OrderCancelledDomainEvent>(e =>
                e.OrderId == order.Id && e.Reason == "Customer changed mind");
    }

    [Fact]
    public void AddItem_WhenOrderIsCancelled_ShouldThrowDomainRuleViolationException()
    {
        // Arrange
        var order = Order.Create(CustomerId.New(), CreateValidAddress(), Currency.USD);
        order.Cancel("Out of stock");

        // Act
        var act = () => order.AddItem(ProductId.New(), new Money(20m, Currency.USD), 1);

        // Assert
        act.Should().Throw<DomainRuleViolationException>()
            .WithMessage("Order cannot be modified when in status 'Cancelled'.");
    }
}
