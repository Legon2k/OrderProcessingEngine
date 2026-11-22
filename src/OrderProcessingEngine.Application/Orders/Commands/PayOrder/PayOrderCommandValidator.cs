using FluentValidation;

namespace OrderProcessingEngine.Application.Orders.Commands.PayOrder;

public sealed class PayOrderCommandValidator : AbstractValidator<PayOrderCommand>
{
    public PayOrderCommandValidator()
    {
        RuleFor(x => x.OrderId).NotEmpty().WithMessage("OrderId cannot be empty.");
    }
}
