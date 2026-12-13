using Dapper;
using OrderProcessingEngine.Application.Common.Interfaces;
using OrderProcessingEngine.Application.Common.Messaging;
using OrderProcessingEngine.Application.Common.Results;
using OrderProcessingEngine.Domain.Orders.Enums;

namespace OrderProcessingEngine.Application.Orders.Queries.GetOrders;

public sealed class GetOrdersQueryHandler : IQueryHandler<GetOrdersQuery, PagedOrdersResponse>
{
    private readonly ISqlConnectionFactory _connectionFactory;
    private readonly ICurrentUser _currentUser;

    public GetOrdersQueryHandler(
        ISqlConnectionFactory connectionFactory,
        ICurrentUser currentUser)
    {
        _connectionFactory = connectionFactory;
        _currentUser = currentUser;
    }

    public async Task<Result<PagedOrdersResponse>> Handle(
        GetOrdersQuery request,
        CancellationToken cancellationToken)
    {
        var conditions = new List<string>();
        var parameters = new DynamicParameters();

        // Enforce tenant isolation on Dapper Read-Side: Customers only see their own orders
        if (!_currentUser.IsAdmin)
        {
            if (_currentUser.UserId is null)
            {
                return Result.Failure<PagedOrdersResponse>(
                    Error.Forbidden("Order.Forbidden", "Authenticated customer identity is required."));
            }

            conditions.Add("o.customer_id = @CustomerId");
            parameters.Add("CustomerId", _currentUser.UserId.Value);
        }

        // Normalize status filter to match stored enum string representation
        if (!string.IsNullOrWhiteSpace(request.Status) &&
            Enum.TryParse<OrderStatus>(request.Status, ignoreCase: true, out var parsedStatus))
        {
            conditions.Add("o.status = @Status");
            parameters.Add("Status", parsedStatus.ToString());
        }

        // Apply keyset cursor predicate using PostgreSQL tuple comparison
        if (OrderCursor.TryDecode(request.Cursor, out var cursor) && cursor is not null)
        {
            conditions.Add("(o.created_at_utc, o.id) < (@CursorCreatedAtUtc, @CursorId)");
            parameters.Add("CursorCreatedAtUtc", cursor.CreatedAtUtc);
            parameters.Add("CursorId", cursor.Id);
        }

        // Fetch pageSize + 1 rows to determine HasNextPage without running COUNT(*)
        parameters.Add("FetchLimit", request.PageSize + 1);

        var whereClause = conditions.Count > 0
            ? $"WHERE {string.Join(" AND ", conditions)}"
            : string.Empty;

        var sql = $"""
            WITH paged_orders AS (
                SELECT
                    o.id,
                    o.customer_id,
                    o.status,
                    o.currency,
                    o.created_at_utc,
                    o.shipping_city,
                    o.shipping_country
                FROM orders o
                {whereClause}
                ORDER BY o.created_at_utc DESC, o.id DESC
                LIMIT @FetchLimit
            )
            SELECT
                po.id AS Id,
                po.customer_id AS CustomerId,
                po.status AS Status,
                po.currency AS Currency,
                po.created_at_utc AS CreatedAtUtc,
                po.shipping_city AS ShippingCity,
                po.shipping_country AS ShippingCountry,
                COALESCE(agg.total_amount, 0::numeric) AS TotalAmount,
                COALESCE(agg.items_count, 0) AS ItemsCount
            FROM paged_orders po
            LEFT JOIN LATERAL (
                SELECT
                    SUM(oi.unit_price_amount * oi.quantity) AS total_amount,
                    COUNT(*)::int AS items_count
                FROM order_items oi
                WHERE oi.order_id = po.id
            ) agg ON TRUE
            ORDER BY po.created_at_utc DESC, po.id DESC;
            """;

        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken);

        var command = new CommandDefinition(sql, parameters, cancellationToken: cancellationToken);
        var rows = (await connection.QueryAsync<OrderSummaryResponse>(command)).AsList();

        var hasNextPage = rows.Count > request.PageSize;
        if (hasNextPage)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        string? nextCursor = null;
        if (hasNextPage && rows.Count > 0)
        {
            var lastItem = rows[^1];
            nextCursor = OrderCursor.Encode(lastItem.CreatedAtUtc, lastItem.Id);
        }

        return Result.Success(new PagedOrdersResponse(rows, nextCursor, hasNextPage));
    }
}
