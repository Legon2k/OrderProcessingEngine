using OrderProcessingEngine.Domain.Exceptions;

namespace OrderProcessingEngine.Domain.Common.ValueObjects;

public readonly record struct Money
{
    public decimal Amount { get; }
    public Currency Currency { get; }

    public Money(decimal amount, Currency currency)
    {
        if (amount < 0)
            throw new DomainRuleViolationException("Money amount cannot be negative.");

        Amount = Math.Round(amount, 2, MidpointRounding.ToEven);
        Currency = currency;
    }

    public static Money Zero(Currency currency) => new(0m, currency);

    public static Money operator +(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return new Money(left.Amount + right.Amount, left.Currency);
    }

    public static Money operator -(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        if (left.Amount < right.Amount)
            throw new DomainRuleViolationException("Resulting money amount cannot be negative.");

        return new Money(left.Amount - right.Amount, left.Currency);
    }

    public static Money operator *(Money money, int multiplier)
    {
        if (multiplier < 0)
            throw new DomainRuleViolationException("Multiplier cannot be negative.");

        return new Money(money.Amount * multiplier, money.Currency);
    }

    private static void EnsureSameCurrency(Money left, Money right)
    {
        if (left.Currency != right.Currency)
            throw new DomainRuleViolationException(
                $"Cannot operate on money with different currencies: '{left.Currency}' and '{right.Currency}'.");
    }

    public override string ToString() => $"{Amount:F2} {Currency.Code}";
}
