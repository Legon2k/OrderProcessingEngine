using MediatR;
using OrderProcessingEngine.Api.Common.Extensions;
using OrderProcessingEngine.Application.Orders.Queries.GetOrderById;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Api.Endpoints.Orders;

public sealed class GetOrderByIdEndpoint : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v2/orders/{id:guid}", async (
                OrderId id,
                ISender sender,
                CancellationToken ct) =>
            {
                var result = await sender.Send(new GetOrderByIdQuery(id.Value), ct);

                return result.IsSuccess
                    ? Results.Ok(result.Value)
                    : result.Error.ToProblemDetails();
            })
            .WithName("GetOrderByIdV2")
            .WithSummary("Gets an order by ID")
            .WithTags("Orders v2 (Minimal API)")
            .RequireRateLimiting(RateLimitingExtensions.OrdersPolicyName)
            .RequireAuthorization(AuthenticationExtensions.CustomerOrAdminPolicy)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .Produces<OrderResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }
}
