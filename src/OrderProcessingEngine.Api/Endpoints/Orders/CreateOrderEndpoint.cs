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
        app.MapPost("/api/v1/orders", async (CreateOrderRequest request, CancellationToken ct) =>
            {
                // Simulate creation logic (Application Layer handler dispatch)
                var createdOrderId = Guid.NewGuid();
                var response = new CreateOrderResponse(createdOrderId, "PendingPayment");

                return TypedResults.Created($"/api/v1/orders/{createdOrderId}", response);
            })
            .WithName("CreateOrder")
            .WithSummary("Creates a new e-commerce order")
            .WithRequestValidation<CreateOrderRequest>()
            .Produces<CreateOrderResponse>(StatusCodes.Status201Created);
    }
}
