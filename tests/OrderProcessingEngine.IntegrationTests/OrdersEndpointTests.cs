using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OrderProcessingEngine.Api.Controllers;
using OrderProcessingEngine.Api.Endpoints.Orders;
using OrderProcessingEngine.Application.Orders.Queries.GetOrderById;
using OrderProcessingEngine.Domain.Orders.Enums;
using OrderProcessingEngine.Domain.Orders.ValueObjects;
using OrderProcessingEngine.Infrastructure.Persistence;
using Xunit;

namespace OrderProcessingEngine.IntegrationTests;

[Collection(IntegrationTestSuite.Name)]
public sealed class OrdersEndpointTests(IntegrationTestWebAppFactory factory)
{
    private readonly HttpClient _client = factory.CreateAdminClient();

    [Fact]
    public async Task OrderLifecycle_EndToEnd_ShouldPersist_PublishToRabbitMq_ConsumeInbox_AndInvalidateCache()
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

        // 2. Act: Create order via Minimal API with Idempotency-Key header
        var idempotencyKey = Guid.NewGuid().ToString();
        using var createHttpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v2/orders")
        {
            Content = JsonContent.Create(request)
        };
        createHttpRequest.Headers.Add("Idempotency-Key", idempotencyKey);

        var createResponse = await _client.SendAsync(createHttpRequest);

        // 3. Assert: Validate HTTP 201 Created
        createResponse.StatusCode.Should().Be(HttpStatusCode.Created);

        var createdOrder = await createResponse.Content.ReadFromJsonAsync<CreateOrderResponse>();
        createdOrder.Should().NotBeNull();
        createdOrder!.OrderId.Should().NotBeEmpty();
        createdOrder.Status.Should().Be(OrderStatus.PendingPayment.ToString());

        // Assert: Replaying the exact same Idempotency-Key must return cached 201 without creating a duplicate order
        using var replayHttpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v2/orders")
        {
            Content = JsonContent.Create(request)
        };
        replayHttpRequest.Headers.Add("Idempotency-Key", idempotencyKey);

        var replayResponse = await _client.SendAsync(replayHttpRequest);
        replayResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        replayResponse.Headers.Should().ContainKey("X-Idempotent-Replayed");

        var replayedOrder = await replayResponse.Content.ReadFromJsonAsync<CreateOrderResponse>();
        replayedOrder!.OrderId.Should().Be(createdOrder.OrderId);

        var orderId = new OrderId(createdOrder.OrderId);
        var orderIdString = createdOrder.OrderId.ToString();
        Guid orderCreatedEventId;

        // 4. Assert: Verify PostgreSQL persistence and Outbox messages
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

            var allOutboxMessages = await dbContext.OutboxMessages.ToListAsync();
            var outboxMessages = allOutboxMessages
                .Where(m => m.Content.Contains(orderIdString))
                .ToList();

            outboxMessages.Should().HaveCount(3, "1 OrderCreatedDomainEvent and 2 OrderItemAddedDomainEvents must be generated");

            orderCreatedEventId = outboxMessages
                .Single(m => m.Type.Contains("OrderCreatedDomainEvent"))
                .Id;
        }

        // 5. Assert: Wait for Outbox Worker -> RabbitMQ -> Inbox Consumer full asynchronous pipeline
        using (var scope = factory.Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var timeout = DateTime.UtcNow.AddSeconds(15);
            var outboxAndInboxCompleted = false;

            while (DateTime.UtcNow < timeout)
            {
                var allMessages = await dbContext.OutboxMessages
                    .AsNoTracking()
                    .ToListAsync();

                var outboxProcessed = allMessages
                    .Where(m => m.Content.Contains(orderIdString))
                    .All(m => m.ProcessedOnUtc != null);

                var inboxRecorded = await dbContext.InboxMessages
                    .AsNoTracking()
                    .AnyAsync(m => m.Id == orderCreatedEventId);

                if (outboxProcessed && inboxRecorded)
                {
                    outboxAndInboxCompleted = true;
                    break;
                }

                await Task.Delay(500);
            }

            outboxAndInboxCompleted.Should().BeTrue(
                "Outbox worker must publish to RabbitMQ and Inbox consumer must record the EventId in inbox_messages");
        }

        // 6. Act & Assert: Read Order (populates HybridCache L1 + Redis L2)
        var getBeforePayResponse = await _client.GetAsync($"/api/v2/orders/{createdOrder.OrderId}");
        getBeforePayResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var orderBeforePay = await getBeforePayResponse.Content.ReadFromJsonAsync<OrderResponse>();
        orderBeforePay.Should().NotBeNull();
        orderBeforePay!.Status.Should().Be(OrderStatus.PendingPayment.ToString());
        orderBeforePay.TotalAmount.Should().Be(200.00m);

        // 7. Act & Assert: Pay Order (must invalidate HybridCache by tag)
        var payResponse = await _client.PostAsync($"/api/v2/orders/{createdOrder.OrderId}/pay", null);
        payResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // 8. Act & Assert: Read Order again (must return fresh "Paid" status, proving cache invalidation worked)
        var getAfterPayResponse = await _client.GetAsync($"/api/v2/orders/{createdOrder.OrderId}");
        getAfterPayResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var orderAfterPay = await getAfterPayResponse.Content.ReadFromJsonAsync<OrderResponse>();
        orderAfterPay.Should().NotBeNull();
        orderAfterPay!.Status.Should().Be(OrderStatus.Paid.ToString());
    }

    [Fact]
    public async Task CreateOrderV2_WithInvalidPayload_ShouldReturn400ValidationProblemDetails()
    {
        // Arrange: Include Idempotency-Key so the request reaches MediatR ValidationBehavior (single source of truth)
        var invalidRequest = new CreateOrderRequest(
            CustomerId: Guid.Empty,
            Street: "",
            City: "",
            PostalCode: "",
            Country: "",
            Currency: "USD",
            Items: []
        );

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v2/orders")
        {
            Content = JsonContent.Create(invalidRequest)
        };
        httpRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        // Act
        var response = await _client.SendAsync(httpRequest);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");

        var problemDetails = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problemDetails.Should().NotBeNull();
        problemDetails!.Errors.Should().ContainKey("CustomerId");
        problemDetails.Errors.Should().ContainKey("Items");
    }

    [Fact]
    public async Task MvcOrdersV1_CreateAndGetById_ShouldShareCqrsAndAuth_WithDeprecationHeaders()
    {
        // Arrange: Anonymous call to legacy v1 endpoint must be rejected with 401
        using var anonymousClient = factory.CreateAnonymousClient();
        var unauthResponse = await anonymousClient.GetAsync($"/api/v1/mvc-orders/{Guid.NewGuid()}");
        unauthResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Arrange: Alice creates an order via legacy v1 MVC controller; Bob tries to read it
        var aliceId = Guid.NewGuid();
        var bobId = Guid.NewGuid();
        using var aliceClient = factory.CreateCustomerClient(aliceId, "alice-v1");
        using var bobClient = factory.CreateCustomerClient(bobId, "bob-v1");

        var mvcRequest = new CreateOrderMvcRequest(
            CustomerId: aliceId,
            Street: "Baker Street 221B",
            City: "London",
            PostalCode: "NW1 6XE",
            Country: "United Kingdom",
            Currency: "USD",
            Items: [new(Guid.NewGuid(), Quantity: 2, UnitPrice: 62.50m)]);

        // Act 1: Alice creates order via v1
        var createResponse = await aliceClient.PostAsJsonAsync("/api/v1/mvc-orders", mvcRequest);

        // Assert 1: 201 Created with deprecation headers
        createResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        createResponse.Headers.GetValues("Deprecation").Should().Contain("true");

        var created = await createResponse.Content.ReadFromJsonAsync<CreateOrderMvcResponse>();
        created.Should().NotBeNull();
        created!.OrderId.Should().NotBeEmpty();

        // Act 2: Alice reads her own order via v1
        var getResponse = await aliceClient.GetAsync($"/api/v1/mvc-orders/{created.OrderId}");

        // Assert 2: 200 OK with mapped v1 OrderDetailsResponse & RFC 8594 headers
        getResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        getResponse.Headers.GetValues("Deprecation").Should().Contain("true");
        getResponse.Headers.GetValues("Link").Should().Contain(v => v.Contains($"/api/v2/orders/{created.OrderId}"));

        var payload = await getResponse.Content.ReadFromJsonAsync<OrderDetailsResponse>();
        payload.Should().NotBeNull();
        payload!.OrderId.Should().Be(created.OrderId);
        payload.CustomerId.Should().Be(aliceId);
        payload.TotalAmount.Should().Be(125.00m);
        payload.Status.Should().Be(OrderStatus.PendingPayment.ToString());

        // Act & Assert 3: Bob gets 403 Forbidden trying to read Alice's order via v1
        var bobResponse = await bobClient.GetAsync($"/api/v1/mvc-orders/{created.OrderId}");
        bobResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
