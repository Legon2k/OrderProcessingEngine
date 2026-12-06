using Xunit;

namespace OrderProcessingEngine.IntegrationTests;

[CollectionDefinition(Name)]
public sealed class IntegrationTestSuite : ICollectionFixture<IntegrationTestWebAppFactory>
{
    public const string Name = "IntegrationTests";
}
