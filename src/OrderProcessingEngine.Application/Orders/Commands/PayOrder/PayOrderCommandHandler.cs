using Microsoft.EntityFrameworkCore;
using OrderProcessingEngine.Application.Common.Interfaces;
using OrderProcessingEngine.Application.Common.Messaging;
using OrderProcessingEngine.Application.Common.Results;
using OrderProcessingEngine.Domain.Exceptions;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Application.Orders.Commands.PayOrder;

public sealed class PayOrderCommandHandler : ICommandHandler<PayOrderCommand>
{
    private readonly IApplicationDbContext _context;

    public PayOrderCommandHandler(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<Result> Handle(PayOrderCommand request, CancellationToken cancellationToken)
    {
        var orderId = new OrderId(request.OrderId);

        // Загружаем агрегат с его позициями для проверки бизнес-инвариантов
        var order = await _context.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);

        if (order is null)
        {
            return Result.Failure(Error.NotFound("Order.NotFound", $"Order with ID '{request.OrderId}' was not found."));
        }

        try
        {
            // Изменяем состояние (порождает событие OrderPaidDomainEvent)
            order.MarkAsPaid();

            // Сохраняем в БД (Outbox-интерцептор атомарно положит событие в outbox_messages)
            await _context.SaveChangesAsync(cancellationToken);

            return Result.Success();
        }
        catch (DomainRuleViolationException ex)
        {
            return Result.Failure(Error.Conflict("Order.CannotPay", ex.Message));
        }
        catch (DbUpdateConcurrencyException)
        {
            // Сработал PostgreSQL токен xmin — параллельная модификация
            return Result.Failure(Error.Conflict("Order.ConcurrencyConflict",
                "The order was modified by another concurrent transaction. Please retry."));
        }
    }
}
