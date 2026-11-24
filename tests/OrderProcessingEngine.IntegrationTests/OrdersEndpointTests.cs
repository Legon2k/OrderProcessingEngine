using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OrderProcessingEngine.Api.Controllers;
using OrderProcessingEngine.Api.Endpoints.Orders;
using OrderProcessingEngine.Domain.Orders.Enums;
using OrderProcessingEngine.Domain.Orders.ValueObjects;
using OrderProcessingEngine.Infrastructure.Persistence;
using Xunit;

namespace OrderProcessingEngine.IntegrationTests;

public sealed class OrdersEndpointTests(IntegrationTestWebAppFactory factory)
    : IClassFixture<IntegrationTestWebAppFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task CreateOrderV2_WithValidPayload_ShouldPersistOrder_AndGenerateOutboxMessages_AndProcessThem()
    {
        // 1. Arrange: Prepare a valid order creation payload
        var request = new CreateOrderRequest(
            CustomerId: Guid.NewGuid(),
            Street: "Baker Street 221B",
            City: "London",
            PostalCode: "NW1 6XE",
            Country: "United Kingdom",
            Currency: "USD",
            Items:
            [
                new(Guid.NewGuid(), Quantity: 2, UnitPrice: 49.99m),
                new(Guid.NewGuid(), Quantity: 1, UnitPrice: 100.02m)
            ]
        );

        // 2. Act: Send HTTP POST request to create the order
        var response = await _client.PostAsJsonAsync("/api/v2/orders", request);

        // 3. Assert: Validate the HTTP response
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdOrder = await response.Content.ReadFromJsonAsync<CreateOrderResponse>();
        createdOrder.Should().NotBeNull();
        createdOrder!.OrderId.Should().NotBeEmpty();
        createdOrder.Status.Should().Be(OrderStatus.PendingPayment.ToString());

        var orderId = new OrderId(createdOrder.OrderId);
        var orderIdString = createdOrder.OrderId.ToString();

        // 4. Assert: Directly inspect the PostgreSQL database using ApplicationDbContext
        using (var scope = factory.Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var orderInDb = await dbContext.Orders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == orderId);

            orderInDb.Should().NotBeNull();
            orderInDb!.CustomerId.Value.Should().Be(request.CustomerId);
            orderInDb.Status.Should().Be(OrderStatus.PendingPayment);
            orderInDb.Items.Should().HaveCount(2);

            // Read outbox messages and filter in-memory
            var allOutboxMessages = await dbContext.OutboxMessages.ToListAsync();
            var outboxMessages = allOutboxMessages
                .Where(m => m.Content.Contains(orderIdString))
                .ToList();

            // 1 OrderCreatedDomainEvent + 2 OrderItemAddedDomainEvents = 3 total messages
            outboxMessages.Should().HaveCount(3, "1 OrderCreatedDomainEvent and 2 OrderItemAddedDomainEvents must be generated");
        }

        // 5. Assert: Verify the OutboxProcessorBackgroundService consumes and marks messages as processed
        using (var scope = factory.Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var timeout = DateTime.UtcNow.AddSeconds(10);
            var allProcessed = false;

            while (DateTime.UtcNow < timeout)
            {
                var allMessages = await dbContext.OutboxMessages
                    .AsNoTracking()
                    .ToListAsync();

                var messages = allMessages
                    .Where(m => m.Content.Contains(orderIdString))
                    .ToList();

                // Wait until all 3 messages are processed by the background worker
                if (messages.Count == 3 && messages.All(m => m.ProcessedOnUtc != null))
                {
                    allProcessed = true;
                    break;
                }

                await Task.Delay(1000);
            }

            allProcessed.Should().BeTrue("The background outbox worker must process all 3 messages and set ProcessedOnUtc");
        }
    }

    [Fact]
    public async Task CreateOrderV2_WithInvalidPayload_ShouldReturn400ValidationProblemDetails()
    {
        // Arrange: Provide an invalid payload (empty CustomerId and empty Items list)
        var invalidRequest = new CreateOrderRequest(
            CustomerId: Guid.Empty,
            Street: "",
            City: "",
            PostalCode: "",
            Country: "",
            Currency: "USD",
            Items: []
        );

        // Act: Send POST request with invalid payload
        var response = await _client.PostAsJsonAsync("/api/v2/orders", invalidRequest);

        // Assert: Verify RFC 7807 400 Bad Request with validation errors
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var problemDetails = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problemDetails.Should().NotBeNull();
        problemDetails!.Errors.Should().ContainKey("CustomerId");
        problemDetails.Errors.Should().ContainKey("Items");
    }

    [Fact]
    public async Task GetMvcOrderById_ShouldReturn200Ok_WithExpectedPayload()
    {
        // Arrange: Prepare an order identifier for the legacy v1 MVC endpoint
        var orderId = Guid.NewGuid();

        // Act: Request order details via legacy MVC controller
        var response = await _client.GetAsync($"/api/v1/mvc-orders/{orderId}");

        // Assert: Verify 200 OK
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var payload = await response.Content.ReadFromJsonAsync<OrderDetailsResponse>();
        payload.Should().NotBeNull();
        payload!.OrderId.Should().Be(orderId);
    }
}
