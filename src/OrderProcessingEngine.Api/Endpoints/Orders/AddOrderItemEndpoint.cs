using MediatR;
using OrderProcessingEngine.Api.Common.Extensions;
using OrderProcessingEngine.Application.Orders.Commands.AddOrderItem;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Api.Endpoints.Orders;

public sealed record AddOrderItemRequest(
    Guid ProductId,
    decimal UnitPrice,
    string Currency,
    int Quantity);

public sealed class AddOrderItemEndpoint : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v2/orders/{id:guid}/items", async (
                OrderId id,
                AddOrderItemRequest request,
                ISender sender,
                CancellationToken ct) =>
            {
                var command = new AddOrderItemCommand(
                    id.Value,
                    request.ProductId,
                    request.UnitPrice,
                    request.Currency ?? string.Empty,
                    request.Quantity);

                var result = await sender.Send(command, ct);

                return result.IsSuccess
                    ? Results.NoContent()
                    : result.Error.ToProblemDetails();
            })
            .WithName("AddOrderItemV2")
            .WithSummary("Adds an item to a pending order")
            .WithTags("Orders v2 (Minimal API)")
            .WithIdempotency<AddOrderItemRequest>(isRequired: false)
            .RequireRateLimiting(RateLimitingExtensions.OrdersPolicyName)
            .Produces(StatusCodes.Status204NoContent)
            .RequireAuthorization(AuthenticationExtensions.CustomerOrAdminPolicy)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
    }
}
