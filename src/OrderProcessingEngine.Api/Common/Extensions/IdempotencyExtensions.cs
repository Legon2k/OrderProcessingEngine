using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using OrderProcessingEngine.Api.Common.Filters;
using OrderProcessingEngine.Application.Common.Interfaces;

namespace OrderProcessingEngine.Api.Common.Extensions;

public static class IdempotencyExtensions
{
    public static RouteHandlerBuilder WithIdempotency(
        this RouteHandlerBuilder builder,
        bool isRequired = true)
    {
        return builder
            .AddEndpointFilterFactory((_, next) => async context =>
            {
                var services = context.HttpContext.RequestServices;
                var filter = new IdempotentEndpointFilter(
                    services.GetRequiredService<IIdempotencyStore>(),
                    services.GetRequiredService<IOptions<JsonOptions>>(),
                    services.GetRequiredService<ILogger<IdempotentEndpointFilter>>(),
                    isRequired);

                return await filter.InvokeAsync(context, next);
            })
            .ProducesProblem(StatusCodes.Status409Conflict);
    }
}
