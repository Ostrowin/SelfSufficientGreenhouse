using System.Text.Json;

namespace SSGreenhouse.Server.Contracts;

/// <summary>
/// Common validation and error handling utilities.
/// </summary>
public static class ValidationHelpers
{
    public static void AddRequired(Dictionary<string, string[]> errors, string fieldName, string? value)
    {
        var (isValid, error) = ValidateRequired(value, fieldName);
        if (!isValid)
            errors[fieldName] = [error!];
    }

    public static void AddLength(Dictionary<string, string[]> errors, string fieldName, string? value, int minLength = 1, int maxLength = 500)
    {
        var (isValid, error) = ValidateLength(value, fieldName, minLength, maxLength);
        if (!isValid)
            errors[fieldName] = [error!];
    }

    public static void AddRange(Dictionary<string, string[]> errors, string fieldName, double value, double minValue, double maxValue)
    {
        var (isValid, error) = ValidateRange(value, minValue, maxValue, fieldName);
        if (!isValid)
            errors[fieldName] = [error!];
    }

    /// <summary>
    /// Validate that a string is not null or empty.
    /// </summary>
    public static (bool IsValid, string? Error) ValidateRequired(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
            return (false, $"{fieldName} is required");
        return (true, null);
    }

    /// <summary>
    /// Validate that a string is within a reasonable length.
    /// </summary>
    public static (bool IsValid, string? Error) ValidateLength(string? value, string fieldName, int minLength = 1, int maxLength = 500)
    {
        if (value == null)
            return (true, null); // null is allowed (optional field)

        if (value.Length < minLength || value.Length > maxLength)
            return (false, $"{fieldName} must be between {minLength} and {maxLength} characters");

        return (true, null);
    }

    /// <summary>
    /// Validate that a JsonElement can be parsed (not null or invalid).
    /// </summary>
    public static (bool IsValid, string? Error) ValidateJsonPayload(JsonElement? payload, string fieldName = "Payload")
    {
        if (payload == null)
            return (false, $"{fieldName} is required");

        if (payload.Value.ValueKind == JsonValueKind.Null || payload.Value.ValueKind == JsonValueKind.Undefined)
            return (false, $"{fieldName} is invalid");

        return (true, null);
    }

    /// <summary>
    /// Validate that a collection is not empty.
    /// </summary>
    public static (bool IsValid, string? Error) ValidateNotEmpty<T>(ICollection<T>? collection, string fieldName)
    {
        if (collection == null || collection.Count == 0)
            return (false, $"{fieldName} cannot be empty");

        return (true, null);
    }

    /// <summary>
    /// Validate ISO-8601 timestamp format.
    /// </summary>
    public static (bool IsValid, string? Error) ValidateTimestamp(string? timestamp, string fieldName = "Timestamp")
    {
        if (string.IsNullOrWhiteSpace(timestamp))
            return (false, $"{fieldName} is required");

        if (!DateTimeOffset.TryParse(timestamp, out _))
            return (false, $"{fieldName} must be a valid ISO-8601 datetime");

        return (true, null);
    }

    /// <summary>
    /// Validate a number is within range.
    /// </summary>
    public static (bool IsValid, string? Error) ValidateRange(double value, double minValue, double maxValue, string fieldName)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return (false, $"{fieldName} must be a finite number");

        if (value < minValue || value > maxValue)
            return (false, $"{fieldName} must be between {minValue} and {maxValue}");

        return (true, null);
    }

    /// <summary>
    /// Create a standardized error response.
    /// </summary>
    public static ApiError CreateError(string code, string message, string? detail = null, int httpStatus = 400)
    {
        return new ApiError(code, message, detail) { HttpStatus = httpStatus };
    }

    /// <summary>
    /// Create a validation error response.
    /// </summary>
    public static ValidationErrorResponse CreateValidationError(Dictionary<string, string[]> errors)
    {
        return new ValidationErrorResponse(Errors: errors) { HttpStatus = 400 };
    }
}
