namespace OrderProcessingEngine.Domain.Exceptions;

/// <summary>
/// Thrown when an aggregate root or entity cannot be found by its identifier.
/// </summary>
public sealed class EntityNotFoundException(string entityName, object key)
    : DomainException($"Entity '{entityName}' with identifier '{key}' was not found.");
