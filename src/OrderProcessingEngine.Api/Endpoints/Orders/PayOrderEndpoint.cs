using MediatR;
using OrderProcessingEngine.Api.Common.Extensions;
using OrderProcessingEngine.Application.Orders.Commands.PayOrder;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Api.Endpoints.Orders;

public sealed class PayOrderEndpoint : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v2/orders/{id:guid}/pay", async (
                OrderId id,
                ISender sender,
                CancellationToken ct) =>
            {
                var result = await sender.Send(new PayOrderCommand(id.Value), ct);

                return result.IsSuccess
                    ? Results.NoContent()
                    : result.Error.ToProblemDetails();
            })
            .WithName("PayOrderV2")
            .WithSummary("Marks an order as paid")
            .WithTags("Orders v2 (Minimal API)")
            .RequireRateLimiting(RateLimitingExtensions.OrdersPolicyName)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .Produces(StatusCodes.Status204NoContent)
            .RequireAuthorization(AuthenticationExtensions.CustomerOrAdminPolicy)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }
}
