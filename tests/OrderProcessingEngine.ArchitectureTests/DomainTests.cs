using AwesomeAssertions;
using NetArchTest.Rules;
using OrderProcessingEngine.Domain.Common;
using Xunit;

namespace OrderProcessingEngine.ArchitectureTests;

public sealed class DomainTests
{
    private static readonly System.Reflection.Assembly DomainAssembly = typeof(IDomainEvent).Assembly;

    [Fact]
    public void Domain_ShouldNotHaveDependencyOnOtherProjects()
    {
        // Act
        var result = Types.InAssembly(DomainAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "OrderProcessingEngine.Application",
                "OrderProcessingEngine.Infrastructure",
                "OrderProcessingEngine.Api",
                "Microsoft.EntityFrameworkCore")
            .GetResult();

        // Assert
        result.IsSuccessful.Should().BeTrue();
    }

    [Fact]
    public void DomainEvents_ShouldBeSealedAndImplementIDomainEvent()
    {
        // Act
        var result = Types.InAssembly(DomainAssembly)
            .That()
            .ImplementInterface(typeof(IDomainEvent))
            .Should()
            .BeSealed()
            .GetResult();

        // Assert
        result.IsSuccessful.Should().BeTrue();
    }
}
