using AwesomeAssertions;
using OrderProcessingEngine.Application.Orders.Queries.GetOrders;
using Xunit;

namespace OrderProcessingEngine.Application.UnitTests.Orders.Queries.GetOrders;

public sealed class GetOrdersQueryValidatorTests
{
    private readonly GetOrdersQueryValidator _validator = new();

    [Fact]
    public void Validate_WithDefaultQuery_ShouldBeValid()
    {
        var result = _validator.Validate(new GetOrdersQuery());
        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(101)]
    public void Validate_WithOutOfRangePageSize_ShouldFail(int pageSize)
    {
        var result = _validator.Validate(new GetOrdersQuery(PageSize: pageSize));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == nameof(GetOrdersQuery.PageSize));
    }

    [Theory]
    [InlineData("Paid", true)]
    [InlineData("pendingpayment", true)] // Case-insensitive enum check
    [InlineData("UnknownStatus", false)]
    public void Validate_StatusFilter_ShouldMatchOrderStatusEnum(string status, bool expectedValid)
    {
        var result = _validator.Validate(new GetOrdersQuery(Status: status));
        result.IsValid.Should().Be(expectedValid);
    }

    [Fact]
    public void Validate_WithMalformedCursor_ShouldFail()
    {
        var result = _validator.Validate(new GetOrdersQuery(Cursor: "broken-cursor-value"));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == nameof(GetOrdersQuery.Cursor));
    }
}
