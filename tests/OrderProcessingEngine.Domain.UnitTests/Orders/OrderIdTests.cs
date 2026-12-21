using AwesomeAssertions;
using OrderProcessingEngine.Domain.Orders.ValueObjects;
using Xunit;

namespace OrderProcessingEngine.Domain.UnitTests.Orders;

public sealed class OrderIdTests
{
    [Fact]
    public void TryParse_WithValidGuidString_ShouldReturnTrueAndPopulateOrderId()
    {
        // Arrange
        var guid = Guid.NewGuid();
        var guidString = guid.ToString();

        // Act
        var success = OrderId.TryParse(guidString, null, out var result);

        // Assert
        success.Should().BeTrue();
        result.Value.Should().Be(guid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("invalid-guid-string")]
    [InlineData("12345")]
    public void TryParse_WithInvalidString_ShouldReturnFalseAndDefaultResult(string? invalidInput)
    {
        // Act
        var success = OrderId.TryParse(invalidInput, null, out var result);

        // Assert
        success.Should().BeFalse();
        result.Should().Be(default(OrderId));
    }

    [Fact]
    public void Parse_WithInvalidString_ShouldThrowFormatException()
    {
        // Act
        var act = () => OrderId.Parse("invalid-guid", null);

        // Assert
        act.Should().Throw<FormatException>()
            .WithMessage("*Invalid Guid format*");
    }
}
