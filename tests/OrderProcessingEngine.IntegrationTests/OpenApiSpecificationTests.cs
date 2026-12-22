using System.Net;
using System.Text.Json;
using AwesomeAssertions;
using Xunit;

namespace OrderProcessingEngine.IntegrationTests;

[Collection(IntegrationTestSuite.Name)]
public sealed class OpenApiSpecificationTests(IntegrationTestWebAppFactory factory)
{
    private readonly HttpClient _client = factory.CreateAnonymousClient();

    [Fact]
    public async Task OpenApiDocument_ShouldExposeBearerSecurityScheme_AndMapStronglyTypedIdsAsUuidStrings()
    {
        // Act
        var response = await _client.GetAsync("/openapi/v1.json");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;

        // 1. Verify Bearer security scheme is present for Scalar UI
        root.GetProperty("components")
            .GetProperty("securitySchemes")
            .TryGetProperty("Bearer", out _)
            .Should().BeTrue();

        // 2. Verify OrderId route parameter on GET /api/v2/orders/{id} renders as string(uuid), not object{value}
        var getOrderOperation = root
            .GetProperty("paths")
            .GetProperty("/api/v2/orders/{id}")
            .GetProperty("get");

        var idParam = getOrderOperation
            .GetProperty("parameters")
            .EnumerateArray()
            .First(p => p.GetProperty("name").GetString() == "id");

        var schema = idParam.GetProperty("schema");
        if (schema.TryGetProperty("$ref", out var refElement))
        {
            var schemaName = refElement.GetString()!.Split('/').Last();
            schema = root.GetProperty("components").GetProperty("schemas").GetProperty(schemaName);
        }

        schema.GetProperty("type").GetString().Should().Be("string");
        schema.GetProperty("format").GetString().Should().Be("uuid");
        schema.TryGetProperty("properties", out _).Should().BeFalse();
    }
}
