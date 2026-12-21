using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OrderProcessingEngine.Api.Endpoints.Orders;
using OrderProcessingEngine.Application.Orders.Queries.GetOrderById;
using OrderProcessingEngine.Domain.Orders.Enums;
using OrderProcessingEngine.Infrastructure.Persistence;
using Xunit;

namespace OrderProcessingEngine.IntegrationTests;

[Collection(IntegrationTestSuite.Name)]
public sealed class OrderMutationsTests(IntegrationTestWebAppFactory factory)
{
    private readonly HttpClient _client = factory.CreateAdminClient();

    [Fact]
    public async Task AddOrderItemV2_WhenPending_ShouldAddItem_InvalidateCache_AndRejectAfterPaid()
    {
        // Arrange: Create an order with 1 item ($50) and warm HybridCache
        var orderId = await CreateOrderAsync(unitPrice: 50.00m, quantity: 1);

        var initialOrder = await _client.GetFromJsonAsync<OrderResponse>($"/api/v2/orders/{orderId}");
        initialOrder.Should().NotBeNull();
        initialOrder!.TotalAmount.Should().Be(50.00m);
        initialOrder.Items.Should().HaveCount(1);

        // Act 1: Add a second item ($25 x 2 = $50)
        var addItemRequest = new AddOrderItemRequest(Guid.NewGuid(), UnitPrice: 25.00m, Currency: "USD", Quantity: 2);
        var addResponse = await _client.PostAsJsonAsync($"/api/v2/orders/{orderId}/items", addItemRequest);

        // Assert 1: Item added and cached read model invalidated
        addResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var updatedOrder = await _client.GetFromJsonAsync<OrderResponse>($"/api/v2/orders/{orderId}");
        updatedOrder.Should().NotBeNull();
        updatedOrder!.TotalAmount.Should().Be(100.00m);
        updatedOrder.Items.Should().HaveCount(2);

        // Act 2: Pay order, then attempt to add another item (must violate domain invariant)
        var payResponse = await _client.PostAsync($"/api/v2/orders/{orderId}/pay", null);
        payResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var addAfterPayResponse = await _client.PostAsJsonAsync(
            $"/api/v2/orders/{orderId}/items",
            new AddOrderItemRequest(Guid.NewGuid(), UnitPrice: 10.00m, Currency: "USD", Quantity: 1));

        // Assert 2: Rejected with 409 Conflict
        addAfterPayResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task CancelOrderV2_ShouldCancelOrder_InvalidateCache_ProcessOutbox_AndRejectDoubleCancel()
    {
        // Arrange: Create an order and warm HybridCache
        var orderId = await CreateOrderAsync(unitPrice: 75.00m, quantity: 1);

        var initialOrder = await _client.GetFromJsonAsync<OrderResponse>($"/api/v2/orders/{orderId}");
        initialOrder!.Status.Should().Be(OrderStatus.PendingPayment.ToString());

        // Act 1: Cancel the order
        var cancelResponse = await _client.PostAsJsonAsync(
            $"/api/v2/orders/{orderId}/cancel",
            new CancelOrderRequest("Customer changed their mind"));

        // Assert 1: 204 No Content and cache invalidated to "Cancelled"
        cancelResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var cancelledOrder = await _client.GetFromJsonAsync<OrderResponse>($"/api/v2/orders/{orderId}");
        cancelledOrder.Should().NotBeNull();
        cancelledOrder!.Status.Should().Be(OrderStatus.Cancelled.ToString());

        // Assert 2: OrderCancelledDomainEvent recorded and processed in Outbox
        var orderIdStr = orderId.ToString();
        var timeout = DateTime.UtcNow.AddSeconds(10);
        var cancelledEventProcessed = false;

        while (DateTime.UtcNow < timeout)
        {
            using var scope = factory.Services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var allMessages = await dbContext.OutboxMessages.AsNoTracking().ToListAsync();
            var cancelEvent = allMessages.FirstOrDefault(m =>
                m.Type.Contains("OrderCancelledDomainEvent") &&
                m.Content.Contains(orderIdStr));

            if (cancelEvent is { ProcessedOnUtc: not null, IsDeadLettered: false })
            {
                cancelledEventProcessed = true;
                break;
            }

            await Task.Delay(500);
        }

        cancelledEventProcessed.Should().BeTrue("OrderCancelledDomainEvent must be published to RabbitMQ by the Outbox worker");

        // Act & Assert 3: Cancelling an already cancelled order must return 409 Conflict
        var secondCancelResponse = await _client.PostAsJsonAsync(
            $"/api/v2/orders/{orderId}/cancel",
            new CancelOrderRequest("Duplicate cancellation attempt"));

        secondCancelResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    private async Task<Guid> CreateOrderAsync(decimal unitPrice, int quantity)
    {
        var request = new CreateOrderRequest(
            CustomerId: Guid.NewGuid(),
            Street: "Baker Street 221B",
            City: "London",
            PostalCode: "NW1 6XE",
            Country: "United Kingdom",
            Currency: "USD",
            Items: [new(Guid.NewGuid(), Quantity: quantity, UnitPrice: unitPrice)]);

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v2/orders")
        {
            Content = JsonContent.Create(request)
        };
        httpRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var response = await _client.SendAsync(httpRequest);
        response.StatusCode.Should().Be(HttpStatusCode.Created);

        var body = await response.Content.ReadFromJsonAsync<CreateOrderResponse>();
        return body!.OrderId;
    }
}
