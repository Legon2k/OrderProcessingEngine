using System.Text.Json;
using System.Text.Json.Serialization;

namespace OrderProcessingEngine.Domain.Common.Json;

public sealed class StronglyTypedIdJsonConverter<TId> : JsonConverter<TId>
    where TId : struct, IParsable<TId>
{
    public override TId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetString();
        return TId.TryParse(value, null, out var result)
            ? result
            : throw new JsonException($"Cannot convert '{value}' to {typeof(TId).Name}.");
    }

    public override void Write(Utf8JsonWriter writer, TId value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToString());
    }
}
