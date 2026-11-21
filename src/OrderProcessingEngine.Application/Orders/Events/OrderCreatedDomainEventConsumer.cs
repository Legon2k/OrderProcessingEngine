using MediatR;
using Microsoft.Extensions.Logging;
using OrderProcessingEngine.Application.Common.Events;
using OrderProcessingEngine.Domain.Orders.Events;

namespace OrderProcessingEngine.Application.Orders.Events;

public sealed class OrderCreatedDomainEventConsumer : INotificationHandler<DomainEventNotification<OrderCreatedDomainEvent>>
{
    private readonly ILogger<OrderCreatedDomainEventConsumer> _logger;

    public OrderCreatedDomainEventConsumer(ILogger<OrderCreatedDomainEventConsumer> logger)
    {
        _logger = logger;
    }

    public Task Handle(
        DomainEventNotification<OrderCreatedDomainEvent> notification,
        CancellationToken cancellationToken)
    {
        var domainEvent = notification.DomainEvent;

        _logger.LogInformation(
            "🎉 [OUTBOX CONSUMER] Order #{OrderId} processed for Customer #{CustomerId}. Sending welcome notification...",
            domainEvent.OrderId,
            domainEvent.CustomerId);

        return Task.CompletedTask;
    }
}
