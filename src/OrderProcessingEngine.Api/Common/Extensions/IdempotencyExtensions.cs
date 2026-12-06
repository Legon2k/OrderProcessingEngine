using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using OrderProcessingEngine.Api.Common.Filters;
using OrderProcessingEngine.Application.Common.Interfaces;

namespace OrderProcessingEngine.Api.Common.Extensions;

public static class IdempotencyExtensions
{
    public static RouteHandlerBuilder WithIdempotency<TRequest>(
        this RouteHandlerBuilder builder,
        bool isRequired = true)
    {
        return builder.AddIdempotencyCore(
            ctx => ctx.Arguments.OfType<TRequest>().FirstOrDefault(),
            isRequired);
    }

    public static RouteHandlerBuilder WithIdempotency(
        this RouteHandlerBuilder builder,
        bool isRequired = true)
    {
        return builder.AddIdempotencyCore(payloadExtractor: null, isRequired);
    }

    private static RouteHandlerBuilder AddIdempotencyCore(
        this RouteHandlerBuilder builder,
        Func<EndpointFilterInvocationContext, object?>? payloadExtractor,
        bool isRequired)
    {
        return builder
            .AddEndpointFilterFactory((_, next) => async context =>
            {
                var services = context.HttpContext.RequestServices;
                var filter = new IdempotentEndpointFilter(
                    services.GetRequiredService<IIdempotencyStore>(),
                    services.GetRequiredService<IOptions<JsonOptions>>(),
                    services.GetRequiredService<ILogger<IdempotentEndpointFilter>>(),
                    payloadExtractor,
                    isRequired);

                return await filter.InvokeAsync(context, next);
            })
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    }
}
