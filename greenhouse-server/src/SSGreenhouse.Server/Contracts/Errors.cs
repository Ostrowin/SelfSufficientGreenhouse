namespace SSGreenhouse.Server.Contracts;

/// <summary>
/// Standard error response format.
/// </summary>
public record ApiError(
    string Code,
    string Message,
    string? Detail = null,
    Dictionary<string, string[]>? ValidationErrors = null)
{
    public int HttpStatus { get; init; } = 400;
}

/// <summary>
/// Validation error container.
/// </summary>
public record ValidationErrorResponse(
    string Code = "VALIDATION_FAILED",
    string Message = "One or more validation errors occurred.",
    Dictionary<string, string[]>? Errors = null)
{
    public int HttpStatus { get; init; } = 400;
}

public static class ApiResults
{
    public static IResult BadRequest(string code, string message, string? detail = null)
    {
        return Results.Json(new ApiError(code, message, detail) { HttpStatus = StatusCodes.Status400BadRequest },
            statusCode: StatusCodes.Status400BadRequest);
    }

    public static IResult Validation(Dictionary<string, string[]> errors)
    {
        return Results.Json(new ValidationErrorResponse(Errors: errors) { HttpStatus = StatusCodes.Status400BadRequest },
            statusCode: StatusCodes.Status400BadRequest);
    }

    public static IResult NotFound(string code, string message, string? detail = null)
    {
        return Results.Json(new ApiError(code, message, detail) { HttpStatus = StatusCodes.Status404NotFound },
            statusCode: StatusCodes.Status404NotFound);
    }

    public static IResult Conflict(string code, string message, string? detail = null)
    {
        return Results.Json(new ApiError(code, message, detail) { HttpStatus = StatusCodes.Status409Conflict },
            statusCode: StatusCodes.Status409Conflict);
    }

    public static IResult InternalServerError(string traceId)
    {
        return Results.Json(new ApiError(
                "INTERNAL_ERROR",
                "An unexpected error occurred.",
                $"TraceId: {traceId}") { HttpStatus = StatusCodes.Status500InternalServerError },
            statusCode: StatusCodes.Status500InternalServerError);
    }
}
