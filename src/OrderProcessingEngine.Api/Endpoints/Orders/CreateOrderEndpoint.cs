using FluentValidation;
using OrderProcessingEngine.Api.Common.Extensions;

namespace OrderProcessingEngine.Api.Endpoints.Orders;

public record CreateOrderRequest(Guid CustomerId, decimal TotalAmount, List<OrderItemDto> Items);
public record OrderItemDto(Guid ProductId, int Quantity, decimal UnitPrice);
public record CreateOrderResponse(Guid OrderId, string Status);

public sealed class CreateOrderRequestValidator : AbstractValidator<CreateOrderRequest>
{
    public CreateOrderRequestValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty().WithMessage("CustomerId is required.");
        RuleFor(x => x.TotalAmount).GreaterThan(0).WithMessage("Total amount must be greater than zero.");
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
        // Define a scoped route group for Orders v2
        var ordersGroup = app.MapGroup("/api/v2/orders")
            .WithTags("Orders v2 (Minimal API)"); // Groups this endpoint in Scalar sidebar

        ordersGroup.MapPost("/", async (CreateOrderRequest request, CancellationToken ct) =>
            {
                var createdOrderId = Guid.NewGuid();
                var response = new CreateOrderResponse(createdOrderId, "PendingPayment");

                return TypedResults.Created($"/api/v2/orders/{createdOrderId}", response);
            })
            .WithName("CreateOrderV2")
            .WithSummary("Creates a new order using modern Minimal APIs pipeline")
            .WithRequestValidation<CreateOrderRequest>()
            .Produces<CreateOrderResponse>(StatusCodes.Status201Created);
    }
}
