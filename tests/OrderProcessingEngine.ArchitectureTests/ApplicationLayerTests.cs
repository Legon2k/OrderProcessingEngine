using System.Reflection;
using AwesomeAssertions;
using NetArchTest.Rules;
using OrderProcessingEngine.Application.Common.Interfaces;
using Xunit;

namespace OrderProcessingEngine.ArchitectureTests;

public sealed class ApplicationLayerTests
{
    private static readonly Assembly ApplicationAssembly = typeof(IApplicationDbContext).Assembly;

    [Fact]
    public void Application_ShouldNotDependOnInfrastructureApiOrConcreteDrivers()
    {
        // Act
        var result = Types.InAssembly(ApplicationAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "OrderProcessingEngine.Infrastructure",
                "OrderProcessingEngine.Api",
                "Npgsql",
                "StackExchange.Redis",
                "MassTransit")
            .GetResult();

        // Assert
        result.IsSuccessful.Should().BeTrue(
            "Application layer must depend only on Domain and clean abstractions, not infrastructure drivers");
    }
}
