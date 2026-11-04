namespace OrderProcessingEngine.Api.Endpoints;

/// <summary>
/// Contract for defining decoupled Minimal API endpoint slices.
/// </summary>
public interface IEndpoint
{
    void MapEndpoint(IEndpointRouteBuilder app);
}
