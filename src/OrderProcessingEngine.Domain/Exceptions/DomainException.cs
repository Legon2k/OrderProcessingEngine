namespace OrderProcessingEngine.Domain.Exceptions;

/// <summary>
/// Base exception for all domain rule violations.
/// </summary>
public abstract class DomainException(string message) : Exception(message);
