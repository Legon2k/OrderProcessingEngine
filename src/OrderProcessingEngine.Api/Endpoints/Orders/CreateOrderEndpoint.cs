using FluentValidation;
using MediatR;
using OrderProcessingEngine.Api.Common.Extensions;
using OrderProcessingEngine.Application.Common.Results;
using OrderProcessingEngine.Application.Orders.Commands.CreateOrder;
using OrderProcessingEngine.Domain.Orders.Enums;

namespace OrderProcessingEngine.Api.Endpoints.Orders;

// Контракты эндпоинта (DTO)
public sealed record CreateOrderRequest(
    Guid CustomerId,
    string Street,
    string City,
    string PostalCode,
    string Country,
    string Currency,
    List<OrderItemRequestDto> Items);

public sealed record OrderItemRequestDto(
    Guid ProductId,
    int Quantity,
    decimal UnitPrice);

public sealed record CreateOrderResponse(Guid OrderId, string Status);

// Валидатор HTTP-запроса для фильтра WithRequestValidation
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
        var ordersGroup = app.MapGroup("/api/v2/orders")
            .WithTags("Orders v2 (Minimal API)");

        ordersGroup.MapPost("/", async (
            CreateOrderRequest request,
            ISender sender,
            CancellationToken ct) =>
        {
            // 1. Преобразуем Request DTO в Application Command
            var command = new CreateOrderCommand(
                request.CustomerId,
                request.Street ?? string.Empty,
                request.City ?? string.Empty,
                request.PostalCode ?? string.Empty,
                request.Country ?? string.Empty,
                request.Currency ?? string.Empty,
                request.Items?.Select(i => new CreateOrderItemDto(i.ProductId, i.UnitPrice, i.Quantity)).ToList()
                ?? []);

            // 2. Отправляем команду в MediatR Pipeline
            var result = await sender.Send(command, ct);

            // 3. Если бизнес-логика вернула ошибку — отдаем RFC 7807 ProblemDetails
            if (result.IsFailure)
            {
                var statusCode = result.Error.Type switch
                {
                    ErrorType.Validation => StatusCodes.Status400BadRequest,
                    ErrorType.NotFound => StatusCodes.Status404NotFound,
                    ErrorType.Conflict => StatusCodes.Status409Conflict,
                    _ => StatusCodes.Status500InternalServerError
                };

                return Results.Problem(
                    statusCode: statusCode,
                    title: result.Error.Code,
                    detail: result.Error.Description);
            }

            // 4. Успех: 201 Created с телом ответа
            var response = new CreateOrderResponse(result.Value.Value, OrderStatus.PendingPayment.ToString());
            return TypedResults.Created($"/api/v2/orders/{result.Value.Value}", response);
        })
        .WithName("CreateOrderV2")
        .WithSummary("Creates a new order using modern Minimal APIs pipeline")
        .WithRequestValidation<CreateOrderRequest>()
        .Produces<CreateOrderResponse>(StatusCodes.Status201Created)
        .ProducesProblem(StatusCodes.Status400BadRequest);
    }
}
