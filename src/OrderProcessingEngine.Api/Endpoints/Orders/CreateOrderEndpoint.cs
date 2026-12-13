using FluentValidation;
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

public sealed class CreateOrderRequestValidator : AbstractValidator<CreateOrderRequest>
{
    public CreateOrderRequestValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty().WithMessage("CustomerId is required.");
        RuleFor(x => x.Street).NotEmpty().MaximumLength(200);
        RuleFor(x => x.City).NotEmpty().MaximumLength(100);
        RuleFor(x => x.PostalCode).NotEmpty().MaximumLength(20);
        RuleFor(x => x.Country).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Currency).NotEmpty().Length(3).WithMessage("Currency must be 3 ISO characters.");
        RuleFor(x => x.Items).NotEmpty().WithMessage("Order must contain at least one item.");
        RuleForEach(x => x.Items).ChildRules(items =>
        {
            items.RuleFor(i => i.ProductId).NotEmpty();
            items.RuleFor(i => i.Quantity).GreaterThan(0);
            items.RuleFor(i => i.UnitPrice).GreaterThan(0);
        });
    }
}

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
        .RequireRateLimiting(RateLimitingExtensions.OrdersPolicyName)
        .RequireAuthorization(AuthenticationExtensions.CustomerOrAdminPolicy)
        .ProducesProblem(StatusCodes.Status429TooManyRequests)
        .WithRequestValidation<CreateOrderRequest>()
        .WithIdempotency<CreateOrderRequest>() // Enables SHA-256 request payload fingerprinting
        .Produces<CreateOrderResponse>(StatusCodes.Status201Created)
        .ProducesProblem(StatusCodes.Status400BadRequest);
    }
}
