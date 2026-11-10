namespace OrderProcessingEngine.Domain.Orders.Enums;

public enum OrderStatus
{
    PendingPayment = 1,
    Paid = 2,
    Shipped = 3,
    Cancelled = 4
}
