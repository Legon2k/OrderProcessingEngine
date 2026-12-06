using OrderProcessingEngine.Application.Common.Messaging;

namespace OrderProcessingEngine.Application.Orders.Commands.CancelOrder;

public sealed record CancelOrderCommand(Guid OrderId, string Reason) : ICommand;
