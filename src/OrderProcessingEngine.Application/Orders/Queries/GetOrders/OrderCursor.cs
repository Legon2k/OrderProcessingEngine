using System.Buffers.Text;
using System.Text.Json;

namespace OrderProcessingEngine.Application.Orders.Queries.GetOrders;

public sealed record OrderCursor(DateTime CreatedAtUtc, Guid Id)
{
    public static string Encode(DateTime createdAtUtc, Guid id)
    {
        var utcTimestamp = DateTime.SpecifyKind(createdAtUtc, DateTimeKind.Utc);
        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(new OrderCursor(utcTimestamp, id));
        return Base64Url.EncodeToString(jsonBytes);
    }

    public static bool TryDecode(string? encodedCursor, out OrderCursor? cursor)
    {
        cursor = null;
        if (string.IsNullOrWhiteSpace(encodedCursor))
        {
            return false;
        }

        try
        {
            var jsonBytes = Base64Url.DecodeFromChars(encodedCursor);
            var decoded = JsonSerializer.Deserialize<OrderCursor>(jsonBytes);

            if (decoded is null || decoded.Id == Guid.Empty)
            {
                return false;
            }

            // Ensure UTC kind for Npgsql timestamptz parameter binding
            cursor = decoded with
            {
                CreatedAtUtc = DateTime.SpecifyKind(decoded.CreatedAtUtc, DateTimeKind.Utc)
            };
            return true;
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return false;
        }
    }
}
