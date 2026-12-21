using AwesomeAssertions;
using FluentValidation;
using FluentValidation.Results;
using MediatR;
using OrderProcessingEngine.Application.Common.Behaviors;
using OrderProcessingEngine.Application.Common.Messaging;
using OrderProcessingEngine.Application.Common.Results;
using Xunit;

namespace OrderProcessingEngine.Application.UnitTests.Common.Behaviors;

public sealed class ValidationBehaviorTests
{
    // Тестовая фиктивная команда
    public sealed record TestCommand(string Name) : ICommand<Guid>;

    // Валидатор для тестовой команды
    public sealed class TestCommandValidator : AbstractValidator<TestCommand>
    {
        public TestCommandValidator()
        {
            RuleFor(x => x.Name).NotEmpty().WithMessage("Name is required.");
        }
    }

    [Fact]
    public async Task Handle_WhenValidationFails_ShouldReturnFailureResultWithoutCallingNext()
    {
        // Arrange
        var validators = new List<IValidator<TestCommand>> { new TestCommandValidator() };
        var behavior = new ValidationBehavior<TestCommand, Result<Guid>>(validators);
        var invalidCommand = new TestCommand(string.Empty); // Невалидное имя

        var nextCalled = false;
        RequestHandlerDelegate<Result<Guid>> next = () =>
        {
            nextCalled = true;
            return Task.FromResult(Result.Success(Guid.NewGuid()));
        };

        // Act
        var result = await behavior.Handle(invalidCommand, next, CancellationToken.None);

        // Assert
        nextCalled.Should().BeFalse("хэндлер не должен вызываться при ошибках валидации");
        result.IsFailure.Should().BeTrue();
        result.Error.Type.Should().Be(ErrorType.Validation);
        result.Error.Description.Should().Contain("Name: Name is required.");
    }

    [Fact]
    public async Task Handle_WhenValidationSucceeds_ShouldCallNextAndReturnSuccess()
    {
        // Arrange
        var validators = new List<IValidator<TestCommand>> { new TestCommandValidator() };
        var behavior = new ValidationBehavior<TestCommand, Result<Guid>>(validators);
        var validCommand = new TestCommand("Valid Name");

        var expectedGuid = Guid.NewGuid();
        var nextCalled = false;
        RequestHandlerDelegate<Result<Guid>> next = () =>
        {
            nextCalled = true;
            return Task.FromResult(Result.Success(expectedGuid));
        };

        // Act
        var result = await behavior.Handle(validCommand, next, CancellationToken.None);

        // Assert
        nextCalled.Should().BeTrue();
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(expectedGuid);
    }
}
