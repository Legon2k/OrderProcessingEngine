using AwesomeAssertions;
using OrderProcessingEngine.Domain.Common.ValueObjects;
using OrderProcessingEngine.Domain.Exceptions;
using Xunit;

namespace OrderProcessingEngine.Domain.UnitTests.Common;

public sealed class MoneyTests
{
    [Fact]
    public void Constructor_WithNegativeAmount_ShouldThrowDomainRuleViolationException()
    {
        // Act
        var act = () => new Money(-10m, Currency.USD);

        // Assert
        act.Should().Throw<DomainRuleViolationException>()
            .WithMessage("Money amount cannot be negative.");
    }

    [Fact]
    public void Addition_WithSameCurrencies_ShouldSumAmounts()
    {
        // Arrange
        var money1 = new Money(100.50m, Currency.USD);
        var money2 = new Money(50.25m, Currency.USD);

        // Act
        var result = money1 + money2;

        // Assert
        result.Amount.Should().Be(150.75m);
        result.Currency.Should().Be(Currency.USD);
    }

    [Fact]
    public void Addition_WithDifferentCurrencies_ShouldThrowDomainRuleViolationException()
    {
        // Arrange
        var usd = new Money(100m, Currency.USD);
        var eur = new Money(50m, Currency.EUR);

        // Act
        var act = () => _ = usd + eur;

        // Assert
        act.Should().Throw<DomainRuleViolationException>()
            .WithMessage("*different currencies*");
    }
}
