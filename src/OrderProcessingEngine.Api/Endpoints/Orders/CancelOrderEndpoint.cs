using MediatR;
using OrderProcessingEngine.Api.Common.Extensions;
using OrderProcessingEngine.Application.Orders.Commands.CancelOrder;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Api.Endpoints.Orders;

public sealed record CancelOrderRequest(string Reason);

public sealed class CancelOrderEndpoint : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v2/orders/{id:guid}/cancel", async (
                OrderId id,
                CancelOrderRequest request,
                ISender sender,
                CancellationToken ct) =>
            {
                var command = new CancelOrderCommand(id.Value, request.Reason ?? string.Empty);
                var result = await sender.Send(command, ct);

                return result.IsSuccess
                    ? Results.NoContent()
                    : result.Error.ToProblemDetails();
            })
            .WithName("CancelOrderV2")
            .WithSummary("Cancels an order with a reason")
            .WithTags("Orders v2 (Minimal API)")
            .RequireRateLimiting(RateLimitingExtensions.OrdersPolicyName)
            .Produces(StatusCodes.Status204NoContent)
            .RequireAuthorization(AuthenticationExtensions.CustomerOrAdminPolicy)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
    }
}
