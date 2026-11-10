using OrderProcessingEngine.Domain.Exceptions;

namespace OrderProcessingEngine.Domain.Common.ValueObjects;

public readonly record struct Currency
{
    public static readonly Currency USD = new("USD");
    public static readonly Currency EUR = new("EUR");
    public static readonly Currency RUB = new("RUB");

    public string Code { get; }

    private Currency(string code) => Code = code;

    public static Currency FromCode(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        var normalized = code.Trim().ToUpperInvariant();
        if (normalized.Length != 3)
            throw new DomainRuleViolationException($"Currency code '{code}' must be 3 ISO characters.");

        return normalized switch
        {
            "USD" => USD,
            "EUR" => EUR,
            "RUB" => RUB,
            _ => new Currency(normalized)
        };
    }

    public override string ToString() => Code;
}
