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
        // Arrange: действительно НЕВАЛИДНЫЙ payload (пустой Guid и пустой список позиций)
        var invalidRequest = new CreateOrderRequest(
            CustomerId: Guid.Empty, // <- Невалидный CustomerId
            Street: "Baker Street 221B",
            City: "London",
            PostalCode: "NW1 6XE",
            Country: "United Kingdom",
            Currency: "USD",
            Items: [] // <- Невалидно: пустой список позиций
        );

        // Act
        var response = await _client.PostAsJsonAsync("/api/v2/orders", invalidRequest);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var problemDetails = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problemDetails.Should().NotBeNull();
        problemDetails!.Errors.Should().ContainKey("CustomerId");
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
