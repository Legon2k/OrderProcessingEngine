using FluentValidation;
using OrderProcessingEngine.Domain.Orders.Enums;

namespace OrderProcessingEngine.Application.Orders.Queries.GetOrders;

public sealed class GetOrdersQueryValidator : AbstractValidator<GetOrdersQuery>
{
    public GetOrdersQueryValidator()
    {
        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, 100)
            .WithMessage("PageSize must be between 1 and 100.");

        RuleFor(x => x.Status)
            .Must(status => Enum.TryParse<OrderStatus>(status, ignoreCase: true, out _))
            .When(x => !string.IsNullOrWhiteSpace(x.Status))
            .WithMessage("Status must be a valid OrderStatus (PendingPayment, Paid, Shipped, Cancelled).");

        RuleFor(x => x.Cursor)
            .Must(cursor => OrderCursor.TryDecode(cursor, out _))
            .When(x => !string.IsNullOrWhiteSpace(x.Cursor))
            .WithMessage("Cursor is malformed or invalid.");
    }
}
