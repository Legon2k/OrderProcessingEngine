using System.Diagnostics.CodeAnalysis;

namespace OrderProcessingEngine.Application.Common.Results;

public enum ErrorType
{
    Failure = 1,
    Validation = 2,
    NotFound = 3,
    Conflict = 4,
    Forbidden = 5
}

[SuppressMessage("Naming", "CA1716:Identifiers should not match keywords",
    Justification = "Standard Result pattern idiom in modern C#")]
public readonly record struct Error(
    string Code,
    string Description,
    ErrorType Type,
    IReadOnlyDictionary<string, string[]>? ValidationErrors = null)
{
    public static readonly Error None = new(string.Empty, string.Empty, ErrorType.Failure);
    public static readonly Error NullValue = new("General.NullValue", "The specified result value is null.", ErrorType.Failure);

    public static Error Failure(string code, string description) => new(code, description, ErrorType.Failure);
    public static Error Validation(string code, string description) => new(code, description, ErrorType.Validation);

    public static Error Validation(
        string code,
        string description,
        IReadOnlyDictionary<string, string[]> validationErrors) =>
        new(code, description, ErrorType.Validation, validationErrors);

    public static Error NotFound(string code, string description) => new(code, description, ErrorType.NotFound);
    public static Error Forbidden(string code, string description) => new(code, description, ErrorType.Forbidden);
    public static Error Conflict(string code, string description) => new(code, description, ErrorType.Conflict);
}
