namespace InternetEvidence.Core.Errors;

/// <summary>Error codes defined in docs/BRIDGE-CONTRACT.md §1.</summary>
public static class ErrorCodes
{
    public const string InvalidParams = "invalid_params";
    public const string NotFound = "not_found";
    public const string NotAllowed = "not_allowed";
    public const string Conflict = "conflict";
    public const string IoError = "io_error";
    public const string Internal = "internal";
}

/// <summary>An expected, user-facing failure that maps 1:1 to a bridge error response.</summary>
public sealed class AppException(string code, string message, string? field = null) : Exception(message)
{
    public string Code { get; } = code;
    public string? Field { get; } = field;

    public static AppException Invalid(string field, string message) => new(ErrorCodes.InvalidParams, message, field);
    public static AppException NotFound(string message, string? field = null) => new(ErrorCodes.NotFound, message, field);
    public static AppException NotAllowed(string message, string? field = null) => new(ErrorCodes.NotAllowed, message, field);
}
