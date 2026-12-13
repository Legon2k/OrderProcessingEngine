using MediatR;
using OrderProcessingEngine.Api.Common.Extensions;
using OrderProcessingEngine.Application.Orders.Queries.GetOrders;

namespace OrderProcessingEngine.Api.Endpoints.Orders;

public sealed class GetOrdersEndpoint : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v2/orders", async (
                ISender sender,
                CancellationToken ct,
                string? cursor = null,
                int pageSize = 20,
                string? status = null) =>
            {
                var query = new GetOrdersQuery(cursor, pageSize, status);
                var result = await sender.Send(query, ct);

                return result.IsSuccess
                    ? Results.Ok(result.Value)
                    : result.Error.ToProblemDetails();
            })
            .WithName("GetOrdersV2")
            .WithSummary("Lists orders using Keyset (Cursor) Pagination")
            .WithTags("Orders v2 (Minimal API)")
            .RequireRateLimiting(RateLimitingExtensions.OrdersPolicyName)
            .Produces<PagedOrdersResponse>(StatusCodes.Status200OK)
            .RequireAuthorization(AuthenticationExtensions.CustomerOrAdminPolicy)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
    }
}
