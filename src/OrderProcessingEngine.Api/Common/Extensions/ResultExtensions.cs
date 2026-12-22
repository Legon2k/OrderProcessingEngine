using OrderProcessingEngine.Application.Common.Results;

namespace OrderProcessingEngine.Api.Common.Extensions;

public static class ResultExtensions
{
    public static IResult ToProblemDetails(this Error error)
    {
        if (error.Type == ErrorType.Validation && error.ValidationErrors is { Count: > 0 })
        {
            return Results.ValidationProblem(
                errors: error.ValidationErrors.ToDictionary(kvp => kvp.Key, kvp => kvp.Value),
                detail: error.Description,
                statusCode: StatusCodes.Status400BadRequest,
                title: error.Code);
        }

        var statusCode = error.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status500InternalServerError
        };

        return Results.Problem(
            statusCode: statusCode,
            title: error.Code,
            detail: error.Description);
    }
}
