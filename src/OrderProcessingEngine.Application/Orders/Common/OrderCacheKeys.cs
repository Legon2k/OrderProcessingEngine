namespace OrderProcessingEngine.Application.Orders.Common;

public static class OrderCacheKeys
{
    private const string Prefix = "orders";

    public static string ById(Guid orderId) => $"{Prefix}:{orderId}";

    public static class Tags
    {
        public const string AllOrders = "orders-all";
        public static string Order(Guid orderId) => $"order:{orderId}";
        public static string Customer(Guid customerId) => $"customer:{customerId}";
    }
}
