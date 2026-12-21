using AwesomeAssertions;
using NetArchTest.Rules;

namespace OrderProcessingEngine.ArchitectureTests;

public sealed class LayerDependencyTests
{
    private static readonly string DomainNamespace = typeof(Domain.Exceptions.DomainException).Assembly.GetName().Name!;
    private static readonly string ApplicationNamespace = typeof(Application.IApplicationMarker).Assembly.GetName().Name!;
    private static readonly string InfrastructureNamespace = typeof(Infrastructure.IInfrastructureMarker).Assembly.GetName().Name!;
    private static readonly string ApiNamespace = typeof(Program).Assembly.GetName().Name!;

    [Fact]
    public void Domain_ShouldNot_HaveDependencyOnOtherProjects()
    {
        // Arrange
        var domainAssembly = typeof(Domain.Exceptions.DomainException).Assembly;

        // Act
        var result = Types.InAssembly(domainAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(ApplicationNamespace, InfrastructureNamespace, ApiNamespace)
            .GetResult();

        // Assert
        result.IsSuccessful.Should().BeTrue("Domain layer must not depend on external application layers.");
    }

    [Fact]
    public void Application_ShouldNot_HaveDependencyOnInfrastructureOrApi()
    {
        // Arrange
        var appAssembly = typeof(Application.IApplicationMarker).Assembly;

        // Act
        var result = Types.InAssembly(appAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(InfrastructureNamespace, ApiNamespace)
            .GetResult();

        // Assert
        result.IsSuccessful.Should().BeTrue("Application layer must not depend on Infrastructure or Presentation layers.");
    }
}
