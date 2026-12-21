using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using OrderProcessingEngine.Api.Endpoints.Orders;
using OrderProcessingEngine.Application.Orders.Queries.GetOrderById;
using OrderProcessingEngine.Application.Orders.Queries.GetOrders;
using Xunit;

namespace OrderProcessingEngine.IntegrationTests;

[Collection(IntegrationTestSuite.Name)]
public sealed class AuthorizationTests(IntegrationTestWebAppFactory factory)
{
    [Fact]
    public async Task OrdersEndpoints_WithoutToken_ShouldReturn401ProblemDetails()
    {
        // Arrange
        using var anonymousClient = factory.CreateAnonymousClient();

        // Act
        var listResponse = await anonymousClient.GetAsync("/api/v2/orders");
        var getResponse = await anonymousClient.GetAsync($"/api/v2/orders/{Guid.NewGuid()}");

        // Assert
        listResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        listResponse.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");

        getResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        getResponse.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task Customer_CannotCreateOrderForAnotherCustomer_ShouldReturn403Forbidden()
    {
        // Arrange
        var aliceId = Guid.NewGuid();
        var bobId = Guid.NewGuid();
        using var aliceClient = factory.CreateCustomerClient(aliceId, "alice");

        var spoofedRequest = BuildOrderRequest(customerId: bobId);
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v2/orders")
        {
            Content = JsonContent.Create(spoofedRequest)
        };
        httpRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        // Act
        var response = await aliceClient.SendAsync(httpRequest);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task Customer_CanOnlyAccessOwnOrders_WhileOtherCustomerGets403_AndAdminGetsFullAccess()
    {
        // Arrange: Alice creates an order; Bob creates his own order
        var aliceId = Guid.NewGuid();
        var bobId = Guid.NewGuid();

        using var aliceClient = factory.CreateCustomerClient(aliceId, "alice");
        using var bobClient = factory.CreateCustomerClient(bobId, "bob");
        using var adminClient = factory.CreateAdminClient();

        var aliceOrderId = await CreateOrderAsync(aliceClient, aliceId);
        var bobOrderId = await CreateOrderAsync(bobClient, bobId);

        // 1. Owner (Alice) CAN read her own order
        var aliceReadOwn = await aliceClient.GetAsync($"/api/v2/orders/{aliceOrderId}");
        aliceReadOwn.StatusCode.Should().Be(HttpStatusCode.OK);
        var aliceOrder = await aliceReadOwn.Content.ReadFromJsonAsync<OrderResponse>();
        aliceOrder!.CustomerId.Should().Be(aliceId);

        // 2. Another customer (Bob) gets 403 Forbidden on read, add-item, pay, and cancel of Alice's order
        var bobReadAlice = await bobClient.GetAsync($"/api/v2/orders/{aliceOrderId}");
        bobReadAlice.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        bobReadAlice.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");

        var bobPayAlice = await bobClient.PostAsync($"/api/v2/orders/{aliceOrderId}/pay", null);
        bobPayAlice.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var bobCancelAlice = await bobClient.PostAsJsonAsync(
            $"/api/v2/orders/{aliceOrderId}/cancel",
            new CancelOrderRequest("Unauthorized cancel"));
        bobCancelAlice.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var bobAddItemAlice = await bobClient.PostAsJsonAsync(
            $"/api/v2/orders/{aliceOrderId}/items",
            new AddOrderItemRequest(Guid.NewGuid(), 10m, "USD", 1));
        bobAddItemAlice.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Dapper Keyset Pagination automatically isolates Alice's list to ONLY Alice's orders
        var aliceListRes = await aliceClient.GetAsync("/api/v2/orders?pageSize=50");
        aliceListRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var alicePage = await aliceListRes.Content.ReadFromJsonAsync<PagedOrdersResponse>();
        alicePage!.Items.Should().OnlyContain(o => o.CustomerId == aliceId);
        alicePage.Items.Select(o => o.Id).Should().Contain(aliceOrderId);
        alicePage.Items.Select(o => o.Id).Should().NotContain(bobOrderId);

        // 4. Admin CAN read and pay Alice's order and sees both Alice's and Bob's orders in Dapper list
        var adminReadAlice = await adminClient.GetAsync($"/api/v2/orders/{aliceOrderId}");
        adminReadAlice.StatusCode.Should().Be(HttpStatusCode.OK);

        var adminPayAlice = await adminClient.PostAsync($"/api/v2/orders/{aliceOrderId}/pay", null);
        adminPayAlice.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var adminListRes = await adminClient.GetAsync("/api/v2/orders?pageSize=100");
        adminListRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var adminPage = await adminListRes.Content.ReadFromJsonAsync<PagedOrdersResponse>();
        adminPage!.Items.Select(o => o.Id).Should().Contain([aliceOrderId, bobOrderId]);
    }

    private static async Task<Guid> CreateOrderAsync(HttpClient client, Guid customerId)
    {
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v2/orders")
        {
            Content = JsonContent.Create(BuildOrderRequest(customerId))
        };
        httpRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var response = await client.SendAsync(httpRequest);
        response.StatusCode.Should().Be(HttpStatusCode.Created);

        var body = await response.Content.ReadFromJsonAsync<CreateOrderResponse>();
        return body!.OrderId;
    }

    private static CreateOrderRequest BuildOrderRequest(Guid customerId) => new(
        CustomerId: customerId,
        Street: "Baker Street 221B",
        City: "London",
        PostalCode: "NW1 6XE",
        Country: "United Kingdom",
        Currency: "USD",
        Items: [new(Guid.NewGuid(), Quantity: 1, UnitPrice: 40.00m)]);
}
