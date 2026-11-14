using System.Diagnostics.CodeAnalysis;

namespace OrderProcessingEngine.Domain.Orders.ValueObjects;

public readonly record struct CustomerId(Guid Value) : IParsable<CustomerId>
{
    public static CustomerId New() => new(Guid.NewGuid());
    public static CustomerId Empty => new(Guid.Empty);

    public override string ToString() => Value.ToString();

    public static CustomerId Parse(string s, IFormatProvider? provider = null)
    {
        return TryParse(s, provider, out var result)
            ? result
            : throw new FormatException($"Invalid Guid format for {nameof(CustomerId)}.");
    }

    public static bool TryParse(
        [NotNullWhen(true)] string? s,
        IFormatProvider? provider,
        out CustomerId result)
    {
        if (Guid.TryParse(s, out var guid))
        {
            result = new CustomerId(guid);
            return true;
        }

        result = default;
        return false;
    }
}
