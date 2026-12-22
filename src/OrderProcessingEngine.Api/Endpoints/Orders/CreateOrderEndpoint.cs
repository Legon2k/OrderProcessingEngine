using MediatR;
using OrderProcessingEngine.Api.Common.Extensions;
using OrderProcessingEngine.Application.Orders.Commands.CreateOrder;
using OrderProcessingEngine.Domain.Orders.Enums;

namespace OrderProcessingEngine.Api.Endpoints.Orders;

public sealed record CreateOrderRequest(
    Guid CustomerId,
    string Street,
    string City,
    string PostalCode,
    string Country,
    string Currency,
    List<OrderItemRequestDto> Items);

public sealed record OrderItemRequestDto(Guid ProductId, int Quantity, decimal UnitPrice);
public sealed record CreateOrderResponse(Guid OrderId, string Status);

public sealed class CreateOrderEndpoint : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v2/orders", async (
            CreateOrderRequest request,
            ISender sender,
            CancellationToken ct) =>
        {
            var command = new CreateOrderCommand(
                request.CustomerId,
                request.Street ?? string.Empty,
                request.City ?? string.Empty,
                request.PostalCode ?? string.Empty,
                request.Country ?? string.Empty,
                request.Currency ?? string.Empty,
                request.Items?.Select(i => new CreateOrderItemDto(i.ProductId, i.UnitPrice, i.Quantity)).ToList() ?? []);

            var result = await sender.Send(command, ct);

            if (result.IsFailure)
            {
                return result.Error.ToProblemDetails();
            }

            var response = new CreateOrderResponse(result.Value.Value, OrderStatus.PendingPayment.ToString());
            return TypedResults.Created($"/api/v2/orders/{result.Value.Value}", response);
        })
        .WithName("CreateOrderV2")
        .WithSummary("Creates a new order")
        .WithTags("Orders v2 (Minimal API)")
        .RequireAuthorization(AuthenticationExtensions.CustomerOrAdminPolicy)
        .WithIdempotency<CreateOrderRequest>()
        .RequireRateLimiting(RateLimitingExtensions.OrdersPolicyName)
        .Produces<CreateOrderResponse>(StatusCodes.Status201Created)
        .ProducesValidationProblem()
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status403Forbidden)
        .ProducesProblem(StatusCodes.Status429TooManyRequests);
    }
}
