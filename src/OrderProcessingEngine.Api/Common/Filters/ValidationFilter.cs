using FluentValidation;

namespace OrderProcessingEngine.Api.Common.Filters;

/// <summary>
/// Intercepts incoming requests and validates the targeted argument using registered FluentValidation validators.
/// </summary>
/// <typeparam name="TRequest">The DTO model to validate.</typeparam>
public sealed class ValidationFilter<TRequest>(IValidator<TRequest>? validator = null) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (validator is null)
        {
            return await next(context);
        }

        var argument = context.Arguments.OfType<TRequest>().FirstOrDefault();
        if (argument is null)
        {
            return await next(context);
        }

        var validationResult = await validator.ValidateAsync(argument, context.HttpContext.RequestAborted);
        if (!validationResult.IsValid)
        {
            // Returns standard RFC 7807 validation problem details (HTTP 400 Bad Request)
            return TypedResults.ValidationProblem(validationResult.ToDictionary());
        }

        return await next(context);
    }
}
