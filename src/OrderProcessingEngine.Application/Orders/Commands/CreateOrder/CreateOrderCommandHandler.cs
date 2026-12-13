using OrderProcessingEngine.Application.Common.Observability;
using OrderProcessingEngine.Application.Common.Interfaces;
using OrderProcessingEngine.Application.Common.Messaging;
using OrderProcessingEngine.Application.Common.Results;
using OrderProcessingEngine.Domain.Common.ValueObjects;
using OrderProcessingEngine.Domain.Exceptions;
using OrderProcessingEngine.Domain.Orders;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Application.Orders.Commands.CreateOrder;

public sealed class CreateOrderCommandHandler : ICommandHandler<CreateOrderCommand, OrderId>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUser _currentUser;

    public CreateOrderCommandHandler(
        IApplicationDbContext context,
        ICurrentUser currentUser)
    {
        _context = context;
        _currentUser = currentUser;
    }

    public async Task<Result<OrderId>> Handle(
        CreateOrderCommand request,
        CancellationToken cancellationToken)
    {
        // Enforce ownership: non-admin customers can only create orders for their own CustomerId
        if (!_currentUser.IsAuthenticated)
        {
            return Result.Failure<OrderId>(
                Error.Forbidden("Order.Forbidden", "Authenticated user context is required."));
        }

        if (!_currentUser.IsAdmin && _currentUser.UserId != request.CustomerId)
        {
            return Result.Failure<OrderId>(
                Error.Forbidden("Order.Forbidden", "Customers can only create orders for themselves."));
        }

        try
        {
            var currency = Currency.FromCode(request.Currency);
            var address = new Address(
                request.Street,
                request.City,
                request.PostalCode,
                request.Country);

            // 1. Создаем Aggregate Root (генерирует OrderCreatedDomainEvent)
            var order = Order.Create(
                new CustomerId(request.CustomerId),
                address,
                currency);

            // 2. Добавляем позиции (генерирует OrderItemAddedDomainEvent)
            foreach (var item in request.Items)
            {
                var price = new Money(item.UnitPrice, currency);
                order.AddItem(new ProductId(item.ProductId), price, item.Quantity);
            }

            // 3. Сохраняем (Outbox-интерцептор автоматически перехватит события и сохранит в outbox_messages)
            _context.Orders.Add(order);
            await _context.SaveChangesAsync(cancellationToken);

            // Record custom business metric with currency tag
            DiagnosticsConfig.OrdersCreatedCounter.Add(1, new KeyValuePair<string, object?>("currency", currency.Code));

            return Result.Success(order.Id);
        }
        catch (Exception ex) when (ex is DomainRuleViolationException or ArgumentException)
        {
            return Result.Failure<OrderId>(Error.Validation("Order.Validation", ex.Message));
        }
    }
}
