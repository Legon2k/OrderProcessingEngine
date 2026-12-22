using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using OrderProcessingEngine.Domain.Orders.ValueObjects;

namespace OrderProcessingEngine.Api.Common.Extensions;

internal sealed class StronglyTypedIdSchemaTransformer : IOpenApiSchemaTransformer
{
    private static readonly HashSet<Type> StronglyTypedGuidIds =
    [
        typeof(OrderId),
        typeof(CustomerId),
        typeof(OrderItemId),
        typeof(ProductId)
    ];

    public Task TransformAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken)
    {
        var rawType = context.ParameterDescription?.Type ?? context.JsonTypeInfo.Type;
        var underlyingType = Nullable.GetUnderlyingType(rawType);
        var targetType = underlyingType ?? rawType;

        if (!StronglyTypedGuidIds.Contains(targetType))
        {
            return Task.CompletedTask;
        }

        // In Microsoft.OpenApi v2 (.NET 10), schema.Type uses the JsonSchemaType flags enum
        schema.Type = underlyingType is not null
            ? JsonSchemaType.String | JsonSchemaType.Null
            : JsonSchemaType.String;

        schema.Format = "uuid";
        schema.Properties?.Clear();
        schema.Required?.Clear();

        return Task.CompletedTask;
    }
}
