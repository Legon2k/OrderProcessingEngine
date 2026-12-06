using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace OrderProcessingEngine.Application.Common.Observability;

public static class DiagnosticsConfig
{
    public const string ServiceName = "OrderProcessingEngine";


    // ActivitySource for custom distributed tracing spans
    public static readonly ActivitySource ActivitySource = new(ServiceName);

    // Meter for custom business metrics
    public static readonly Meter Meter = new(ServiceName);

    public static readonly Counter<long> OrdersCreatedCounter = Meter.CreateCounter<long>(
        name: "orders.created",
        unit: "{orders}",
        description: "Total number of successfully created orders");

    public static readonly Counter<long> OutboxDeadLetteredCounter = Meter.CreateCounter<long>(
        name: "outbox.dead_lettered",
        unit: "{messages}",
        description: "Total number of outbox messages moved to dead-letter after exhausting retries or non-retryable errors");
}
