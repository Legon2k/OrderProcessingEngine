using AwesomeAssertions;
using OrderProcessingEngine.Application.Orders.Queries.GetOrders;

namespace OrderProcessingEngine.Application.UnitTests.Orders.Queries.GetOrders;

public sealed class OrderCursorTests
{
    [Fact]
    public void EncodeAndTryDecode_WithValidValues_ShouldRoundTripWithUtcKind()
    {
        // Arrange
        var timestamp = new DateTime(2026, 12, 6, 10, 30, 45, 123, DateTimeKind.Utc);
        var orderId = Guid.NewGuid();

        // Act
        var encoded = OrderCursor.Encode(timestamp, orderId);
        var decodedOk = OrderCursor.TryDecode(encoded, out var decoded);

        // Assert
        encoded.Should().NotContainAny("+", "/", "="); // Must be URL-safe Base64Url
        decodedOk.Should().BeTrue();
        decoded.Should().NotBeNull();
        decoded!.Id.Should().Be(orderId);
        decoded.CreatedAtUtc.Should().Be(timestamp);
        decoded.CreatedAtUtc.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-valid-base64!!!")]
    [InlineData("e30")] // Base64Url for "{}" (Guid.Empty -> invalid cursor)
    public void TryDecode_WithInvalidOrMalformedCursor_ShouldReturnFalse(string? rawCursor)
    {
        // Act
        var success = OrderCursor.TryDecode(rawCursor, out var cursor);

        // Assert
        success.Should().BeFalse();
        cursor.Should().BeNull();
    }
}
