using OrderProcessingEngine.Application.Common.Messaging;

namespace OrderProcessingEngine.Application.Orders.Commands.PayOrder;

public sealed record PayOrderCommand(Guid OrderId) : ICommand;
