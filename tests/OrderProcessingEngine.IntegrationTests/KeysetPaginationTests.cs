using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using OrderProcessingEngine.Api.Endpoints.Orders;
using OrderProcessingEngine.Application.Orders.Queries.GetOrders;
using OrderProcessingEngine.Domain.Orders.Enums;
using Xunit;

namespace OrderProcessingEngine.IntegrationTests;

[Collection(IntegrationTestSuite.Name)]
public sealed class KeysetPaginationTests(IntegrationTestWebAppFactory factory)
{
    private readonly HttpClient _client = factory.CreateAdminClient();

    [Fact]
    public async Task GetOrdersV2_KeysetPagination_ShouldWalkAllPagesWithoutDuplicates_AndSupportStatusFilter()
    {
        // Arrange: Create 5 orders (mark 2 as Paid, leave 3 as PendingPayment)
        var createdOrderIds = new List<Guid>();
        var paidOrderIds = new HashSet<Guid>();

        for (var i = 0; i < 5; i++)
        {
            var orderId = await CreateOrderAsync();
            createdOrderIds.Add(orderId);

            if (i < 2)
            {
                var payRes = await _client.PostAsync($"/api/v2/orders/{orderId}/pay", null);
                payRes.StatusCode.Should().Be(HttpStatusCode.NoContent);
                paidOrderIds.Add(orderId);
            }
        }

        // Act 1: Walk through all pages using pageSize=2 and Base64Url nextCursor
        var collectedOrders = new List<OrderSummaryResponse>();
        string? cursor = null;
        var pagesFetched = 0;

        while (pagesFetched < 50) // Safety guard
        {
            var url = cursor is null
                ? "/api/v2/orders?pageSize=2"
                : $"/api/v2/orders?pageSize=2&cursor={Uri.EscapeDataString(cursor)}";

            var response = await _client.GetAsync(url);
            response.StatusCode.Should().Be(HttpStatusCode.OK);

            var page = await response.Content.ReadFromJsonAsync<PagedOrdersResponse>();
            page.Should().NotBeNull();
            collectedOrders.AddRange(page!.Items);
            pagesFetched++;

            if (!page.HasNextPage)
            {
                page.NextCursor.Should().BeNull();
                break;
            }

            page.NextCursor.Should().NotBeNullOrWhiteSpace();
            cursor = page.NextCursor;
        }

        // Assert 1: All 5 orders present, zero duplicates, strict descending (CreatedAtUtc, Id) order
        var collectedIds = collectedOrders.Select(o => o.Id).ToList();
        collectedIds.Should().OnlyHaveUniqueItems("keyset pagination must never return duplicate rows across pages");
        collectedIds.Should().Contain(createdOrderIds);

        for (var i = 1; i < collectedOrders.Count; i++)
        {
            var prev = collectedOrders[i - 1];
            var curr = collectedOrders[i];
            var isDescending = prev.CreatedAtUtc > curr.CreatedAtUtc ||
                               (prev.CreatedAtUtc == curr.CreatedAtUtc && prev.Id.CompareTo(curr.Id) > 0);
            isDescending.Should().BeTrue("orders must be strictly sorted by (CreatedAtUtc DESC, Id DESC)");
        }

        // Act 2: Filter strictly by status=Paid
        var paidResponse = await _client.GetAsync("/api/v2/orders?pageSize=50&status=Paid");
        paidResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var paidPage = await paidResponse.Content.ReadFromJsonAsync<PagedOrdersResponse>();
        paidPage.Should().NotBeNull();
        paidPage!.Items.Should().OnlyContain(o => o.Status == OrderStatus.Paid.ToString());
        paidPage.Items.Select(o => o.Id).Should().Contain(paidOrderIds);
    }

    [Fact]
    public async Task GetOrdersV2_WithMalformedCursor_ShouldReturn400ProblemDetails()
    {
        // Act
        var response = await _client.GetAsync("/api/v2/orders?cursor=tampered-invalid-cursor");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
    }

    private async Task<Guid> CreateOrderAsync()
    {
        var request = new CreateOrderRequest(
            CustomerId: Guid.NewGuid(),
            Street: "Baker Street 221B",
            City: "London",
            PostalCode: "NW1 6XE",
            Country: "United Kingdom",
            Currency: "USD",
            Items: [new(Guid.NewGuid(), Quantity: 1, UnitPrice: 25.00m)]);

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
