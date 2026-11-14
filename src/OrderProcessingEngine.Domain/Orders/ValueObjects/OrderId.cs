namespace OrderProcessingEngine.Domain.Orders.ValueObjects;

public readonly record struct OrderId(Guid Value) : IParsable<OrderId>
{
    public static OrderId New() => new(Guid.NewGuid());
    public static OrderId Empty => new(Guid.Empty);

    public override string ToString() => Value.ToString();

    public static OrderId Parse(string s, IFormatProvider? provider = null)
    {
        return TryParse(s, provider, out var result)
            ? result
            : throw new FormatException($"Invalid Guid format for {nameof(OrderId)}.");
    }

    public static bool TryParse(string? s, IFormatProvider? provider, out OrderId result)
    {
        if (Guid.TryParse(s, out var guid))
        {
            result = new OrderId(guid);
            return true;
        }

        result = default;
        return false;
    }
}
