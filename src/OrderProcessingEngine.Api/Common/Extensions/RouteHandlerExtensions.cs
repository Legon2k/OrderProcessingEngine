using OrderProcessingEngine.Api.Common.Filters;

namespace OrderProcessingEngine.Api.Common.Extensions;

public static class RouteHandlerExtensions
{
    /// <summary>
    /// Attaches an automatic FluentValidation filter for the specified DTO.
    /// </summary>
    public static RouteHandlerBuilder WithRequestValidation<TRequest>(this RouteHandlerBuilder builder)
    {
        return builder.AddEndpointFilter<ValidationFilter<TRequest>>()
                      .ProducesValidationProblem();
    }
}
