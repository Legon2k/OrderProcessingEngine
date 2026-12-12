using OrderProcessingEngine.Application.Common.Interfaces;
using OrderProcessingEngine.Application.Common.Security;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Api.Common.Security;

public sealed class HttpContextCurrentUser : ICurrentUser
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public HttpContextCurrentUser(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public bool IsAuthenticated =>
        _httpContextAccessor.HttpContext?.User.Identity?.IsAuthenticated == true;

    public Guid? UserId
    {
        get
        {
            var sub = _httpContextAccessor.HttpContext?.User.FindFirst("sub")?.Value;
            return Guid.TryParse(sub, out var guid) ? guid : null;
        }
    }

    public CustomerId? CustomerId =>
        UserId is { } id && id != Guid.Empty ? new CustomerId(id) : null;

    public string? Username =>
        _httpContextAccessor.HttpContext?.User.FindFirst("preferred_username")?.Value;

    public bool IsAdmin => IsInRole(AppRoles.Admin);

    public bool IsInRole(string role) =>
        _httpContextAccessor.HttpContext?.User.IsInRole(role) == true;
}
