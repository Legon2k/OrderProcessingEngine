using OrderProcessingEngine.Application.Common.Messaging;

namespace OrderProcessingEngine.Application.Orders.Queries.GetOrders;

public sealed record OrderSummaryResponse(
    Guid Id,
    Guid CustomerId,
    string Status,
    string Currency,
    DateTime CreatedAtUtc,
    string ShippingCity,
    string ShippingCountry,
    decimal TotalAmount,
    int ItemsCount);

public sealed record PagedOrdersResponse(
    IReadOnlyList<OrderSummaryResponse> Items,
    string? NextCursor,
    bool HasNextPage);

public sealed record GetOrdersQuery(
    string? Cursor = null,
    int PageSize = 20,
    string? Status = null) : IQuery<PagedOrdersResponse>;
