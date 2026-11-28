using System.Text.Json;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OrderProcessingEngine.Domain.Common;
using OrderProcessingEngine.Infrastructure.Persistence.Outbox;

namespace OrderProcessingEngine.Infrastructure.Persistence.Interceptors;

public sealed class ConvertDomainEventsToOutboxMessagesInterceptor : SaveChangesInterceptor
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        var dbContext = eventData.Context;
        if (dbContext is null)
        {
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        // 1. Извлекаем все агрегаты с зарегистрированными доменными событиями
        var aggregates = dbContext.ChangeTracker
            .Entries<IHasDomainEvents>()
            .Where(entry => entry.Entity.DomainEvents.Count != 0)
            .Select(entry => entry.Entity)
            .ToList();

        // 2. Достаем события и сразу очищаем их у сущностей в памяти
        var domainEvents = aggregates
            .SelectMany(aggregate =>
            {
                var events = aggregate.DomainEvents.ToList();
                aggregate.ClearDomainEvents();
                return events;
            })
            .ToList();

        if (domainEvents.Count == 0)
        {
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        // 3. Создаем записи OutboxMessage
        var outboxMessages = domainEvents.Select(domainEvent => new OutboxMessage
        {
            Id = domainEvent.EventId,
            OccurredOnUtc = domainEvent.OccurredOnUtc,
            Type = domainEvent.GetType().FullName ?? domainEvent.GetType().Name,
            Content = JsonSerializer.Serialize(domainEvent, domainEvent.GetType(), JsonOptions),
            // Store full W3C traceparent (00-<traceId>-<spanId>-<flags>) to link worker spans
            TraceId = System.Diagnostics.Activity.Current?.Id
        }).ToList();

        // 4. Добавляем в DbSet текущего контекста (сохранится в рамках одной транзакции)
        dbContext.Set<OutboxMessage>().AddRange(outboxMessages);

        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}
