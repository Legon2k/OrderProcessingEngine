using OrderProcessingEngine.Domain.Exceptions;

namespace OrderProcessingEngine.Domain.Orders.ValueObjects;

public sealed record Address
{
    public string Street { get; }
    public string City { get; }
    public string PostalCode { get; }
    public string Country { get; }

    public Address(string street, string city, string postalCode, string country)
    {
        if (string.IsNullOrWhiteSpace(street)) throw new DomainRuleViolationException("Street cannot be empty.");
        if (string.IsNullOrWhiteSpace(city)) throw new DomainRuleViolationException("City cannot be empty.");
        if (string.IsNullOrWhiteSpace(postalCode)) throw new DomainRuleViolationException("Postal code cannot be empty.");
        if (string.IsNullOrWhiteSpace(country)) throw new DomainRuleViolationException("Country cannot be empty.");

        Street = street.Trim();
        City = city.Trim();
        PostalCode = postalCode.Trim();
        Country = country.Trim();
    }
}
