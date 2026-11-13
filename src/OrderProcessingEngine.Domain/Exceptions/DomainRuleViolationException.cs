namespace OrderProcessingEngine.Domain.Exceptions;

public class DomainRuleViolationException : DomainException
{
    public DomainRuleViolationException(string message) : base(message) { }
}
