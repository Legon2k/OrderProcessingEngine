using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Application.Common.Interfaces;

public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    Guid? UserId { get; }
    CustomerId? CustomerId { get; }
    string? Username { get; }
    bool IsAdmin { get; }
    bool IsInRole(string role);
}
