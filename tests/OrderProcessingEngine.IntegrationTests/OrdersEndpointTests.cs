using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using OrderProcessingEngine.Api.Controllers;
using OrderProcessingEngine.Api.Endpoints.Orders;

namespace OrderProcessingEngine.IntegrationTests;

public sealed class OrdersEndpointTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task CreateOrderV2_WithInvalidPayload_ShouldReturn400ValidationProblemDetails()
    {
        // Arrange: invalid payload (empty customer, negative amount, empty items)
        var invalidRequest = new CreateOrderRequest(
            CustomerId: Guid.Empty,
            TotalAmount: -50.0m,
            Items: []);

        // Act
        var response = await _client.PostAsJsonAsync("/api/v2/orders", invalidRequest);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var problemDetails = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problemDetails.Should().NotBeNull();
        problemDetails!.Errors.Should().ContainKey("CustomerId");
        problemDetails.Errors.Should().ContainKey("TotalAmount");
        problemDetails.Errors.Should().ContainKey("Items");
    }

    [Fact]
    public async Task GetMvcOrderById_ShouldReturn200Ok_WithExpectedPayload()
    {
        // Arrange
        var orderId = Guid.NewGuid();

        // Act
        var response = await _client.GetAsync($"/api/v1/mvc-orders/{orderId}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var payload = await response.Content.ReadFromJsonAsync<OrderDetailsResponse>();
        payload.Should().NotBeNull();
        payload!.OrderId.Should().Be(orderId);
    }
}
