using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using OrderProcessingEngine.Api.Endpoints.Orders;
using OrderProcessingEngine.Application.Common.Interfaces;
using OrderProcessingEngine.Application.Common.Security;
using Xunit;

namespace OrderProcessingEngine.IntegrationTests;

[Collection(IntegrationTestSuite.Name)]
public sealed class EdgeProtectionAndHealthTests(IntegrationTestWebAppFactory factory)
{
    private readonly HttpClient _client = factory.CreateAdminClient();

    [Fact]
    public async Task CreateOrderV2_WithoutIdempotencyKey_ShouldReturn400ProblemDetails()
    {
        // Arrange
        var validRequest = BuildValidRequest();

        // Act: Send valid payload without Idempotency-Key header
        var response = await _client.PostAsJsonAsync("/api/v2/orders", validRequest);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task CreateOrderV2_WhenIdempotencyKeyIsInFlight_ShouldReturn409Conflict()
    {
        // Arrange: Deterministically acquire an InFlight lock directly in Redis (scoped by Admin sub)
        var idempotencyKey = Guid.NewGuid().ToString();
        var scopedKey = $"{IntegrationTestWebAppFactory.DefaultAdminId}:POST:/api/v2/orders:{idempotencyKey}";

        var store = factory.Services.GetRequiredService<IIdempotencyStore>();
        var acquire = await store.TryAcquireAsync(scopedKey, requestHash: null, TimeSpan.FromMinutes(1));
        acquire.Outcome.Should().Be(IdempotencyAcquireOutcome.Acquired);

        try
        {
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v2/orders")
            {
                Content = JsonContent.Create(BuildValidRequest())
            };
            httpRequest.Headers.Add("Idempotency-Key", idempotencyKey);

            // Act
            var response = await _client.SendAsync(httpRequest);

            // Assert
            response.StatusCode.Should().Be(HttpStatusCode.Conflict);
            response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        }
        finally
        {
            await store.ReleaseAsync(scopedKey);
        }
    }

    [Fact]
    public async Task CreateOrderV2_WhenIdempotencyKeyReusedWithDifferentPayload_ShouldReturn422UnprocessableEntity()
    {
        // Arrange: Create an order with a specific Idempotency-Key
        var idempotencyKey = Guid.NewGuid().ToString();
        var originalRequest = BuildValidRequest();

        using var firstHttpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v2/orders")
        {
            Content = JsonContent.Create(originalRequest)
        };
        firstHttpRequest.Headers.Add("Idempotency-Key", idempotencyKey);

        var firstResponse = await _client.SendAsync(firstHttpRequest);
        firstResponse.StatusCode.Should().Be(HttpStatusCode.Created);

        // Act: Reuse the exact same Idempotency-Key with a DIFFERENT payload
        var modifiedRequest = originalRequest with
        {
            City = "Manchester",
            Items = [new(Guid.NewGuid(), Quantity: 5, UnitPrice: 99.00m)]
        };

        using var mismatchedHttpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v2/orders")
        {
            Content = JsonContent.Create(modifiedRequest)
        };
        mismatchedHttpRequest.Headers.Add("Idempotency-Key", idempotencyKey);

        var mismatchedResponse = await _client.SendAsync(mismatchedHttpRequest);

        // Assert: Must reject with 422 Unprocessable Entity (RFC 7807 ProblemDetails)
        mismatchedResponse.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        mismatchedResponse.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");

        var problemBody = await mismatchedResponse.Content.ReadAsStringAsync();
        problemBody.Should().Contain("Idempotency.PayloadMismatch");
    }

    [Fact]
    public async Task RateLimiting_WhenQuotaExceeded_ShouldReturn429WithRetryAfterAndProblemDetails()
    {
        // Arrange: Spin up an isolated TestServer host with strict TokenLimit=2 reusing the same Testcontainers
        using var strictFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:TokenLimit", "2");
            builder.UseSetting("RateLimiting:TokensPerPeriod", "1");
            builder.UseSetting("RateLimiting:ReplenishmentPeriodSeconds", "60");
            builder.UseSetting("RateLimiting:QueueLimit", "0");
        });

        using var strictClient = CreateAuthenticatedStrictClient(strictFactory);

        // Act: First 2 requests consume the bucket; 3rd must be rejected
        var res1 = await strictClient.GetAsync("/api/v2/orders?pageSize=1");
        var res2 = await strictClient.GetAsync("/api/v2/orders?pageSize=1");
        var res3 = await strictClient.GetAsync("/api/v2/orders?pageSize=1");

        // Assert
        res1.StatusCode.Should().Be(HttpStatusCode.OK);
        res2.StatusCode.Should().Be(HttpStatusCode.OK);

        res3.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        res3.Headers.Should().ContainKey("Retry-After");
        res3.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task RateLimiting_BehindTrustedKubernetesIngress_ShouldPartitionByRealClientIp()
    {
        // Arrange: Simulate requests arriving via a trusted K8s Ingress pod IP (10.42.0.15 in 10.0.0.0/8)
        using var strictFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:TokenLimit", "2");
            builder.UseSetting("RateLimiting:TokensPerPeriod", "1");
            builder.UseSetting("RateLimiting:ReplenishmentPeriodSeconds", "60");
            builder.UseSetting("RateLimiting:QueueLimit", "0");

            builder.ConfigureServices(services =>
            {
                services.AddTransient<IStartupFilter>(_ => new FakeRemoteIpStartupFilter(IPAddress.Parse("10.42.0.15")));
            });
        });

        using var strictClient = CreateAuthenticatedStrictClient(strictFactory);

        // Act: Client A (198.51.100.10) exhausts its own bucket of 2 requests
        var a1 = await SendWithForwardedForAsync(strictClient, "198.51.100.10");
        var a2 = await SendWithForwardedForAsync(strictClient, "198.51.100.10");
        var a3 = await SendWithForwardedForAsync(strictClient, "198.51.100.10");

        // Client B (198.51.100.20) arrives through the SAME Ingress IP 10.42.0.15
        var b1 = await SendWithForwardedForAsync(strictClient, "198.51.100.20");

        // Assert: Client A is throttled, while Client B retains its independent bucket
        a1.StatusCode.Should().Be(HttpStatusCode.OK);
        a2.StatusCode.Should().Be(HttpStatusCode.OK);
        a3.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        b1.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task RateLimiting_FromUntrustedProxy_ShouldIgnoreSpoofedXForwardedForHeader()
    {
        // Arrange: Simulate direct traffic from an untrusted public IP (203.0.113.99, outside KnownIPNetworks)
        using var strictFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:TokenLimit", "2");
            builder.UseSetting("RateLimiting:TokensPerPeriod", "1");
            builder.UseSetting("RateLimiting:ReplenishmentPeriodSeconds", "60");
            builder.UseSetting("RateLimiting:QueueLimit", "0");

            builder.ConfigureServices(services =>
            {
                services.AddTransient<IStartupFilter>(_ => new FakeRemoteIpStartupFilter(IPAddress.Parse("203.0.113.99")));
            });
        });

        using var strictClient = CreateAuthenticatedStrictClient(strictFactory);

        // Act: Attacker rotates fake X-Forwarded-For values trying to bypass rate limiting
        var r1 = await SendWithForwardedForAsync(strictClient, "198.51.100.1");
        var r2 = await SendWithForwardedForAsync(strictClient, "198.51.100.2");
        var r3 = await SendWithForwardedForAsync(strictClient, "198.51.100.3");

        // Assert: Spoofed headers are ignored; all 3 requests share the 203.0.113.99 bucket
        r1.StatusCode.Should().Be(HttpStatusCode.OK);
        r2.StatusCode.Should().Be(HttpStatusCode.OK);
        r3.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task HealthProbes_LiveAndReady_ShouldReturnHealthyJsonWithAllDependencies()
    {
        // Act
        var liveRes = await _client.GetAsync("/health/live");
        var readyRes = await _client.GetAsync("/health/ready");

        // Assert Liveness
        liveRes.StatusCode.Should().Be(HttpStatusCode.OK);
        using var liveDoc = JsonDocument.Parse(await liveRes.Content.ReadAsStringAsync());
        liveDoc.RootElement.GetProperty("status").GetString().Should().Be("Healthy");
        liveDoc.RootElement.GetProperty("checks").GetArrayLength().Should().Be(0);

        // Assert Readiness (PostgreSQL, Redis, MassTransit RabbitMQ bus)
        readyRes.StatusCode.Should().Be(HttpStatusCode.OK);
        using var readyDoc = JsonDocument.Parse(await readyRes.Content.ReadAsStringAsync());
        readyDoc.RootElement.GetProperty("status").GetString().Should().Be("Healthy");

        var checkNames = readyDoc.RootElement
            .GetProperty("checks")
            .EnumerateArray()
            .Select(c => c.GetProperty("name").GetString())
            .ToList();

        checkNames.Should().Contain(["postgresql", "redis", "masstransit-bus"]);
    }

    private static HttpClient CreateAuthenticatedStrictClient(
        Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> strictFactory)
    {
        var strictClient = strictFactory.CreateClient();
        var adminToken = TestJwtTokenGenerator.GenerateToken(
            IntegrationTestWebAppFactory.DefaultAdminId,
            "test-admin",
            AppRoles.Admin);

        strictClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        return strictClient;
    }

    private static async Task<HttpResponseMessage> SendWithForwardedForAsync(HttpClient client, string forwardedIp)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v2/orders?pageSize=1");
        request.Headers.Add("X-Forwarded-For", forwardedIp);
        return await client.SendAsync(request);
    }

    private static CreateOrderRequest BuildValidRequest() => new(
        CustomerId: Guid.NewGuid(),
        Street: "Baker Street 221B",
        City: "London",
        PostalCode: "NW1 6XE",
        Country: "United Kingdom",
        Currency: "USD",
        Items: [new(Guid.NewGuid(), Quantity: 1, UnitPrice: 50.00m)]);

    private sealed class FakeRemoteIpStartupFilter(IPAddress remoteIp) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nxt) =>
            {
                context.Connection.RemoteIpAddress = remoteIp;
                await nxt();
            });

            next(app);
        };
    }
}
