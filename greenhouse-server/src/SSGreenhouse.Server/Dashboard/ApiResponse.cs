namespace SSGreenhouse.Server.Dashboard;

/// <summary>
/// Uniform result wrapper for dashboard API reads. Keeps every call's outcome
/// explicit (success / server error / no connection) so components render the
/// right state instead of throwing. Mirrors the server's <c>ApiError</c> shape.
/// </summary>
public record ApiResponse<T>(
    bool IsSuccess,
    T? Data,
    string? ErrorMessage = null,
    int? StatusCode = null,
    bool IsConnectionError = false)
{
    public static ApiResponse<T> Ok(T data) => new(true, data);

    /// <summary>Server responded, but with an error status (parsed <c>ApiError</c> message).</summary>
    public static ApiResponse<T> Fail(string message, int? statusCode = null) =>
        new(false, default, message, statusCode);

    /// <summary>No response at all — server unreachable / offline. Message comes localized from the caller.</summary>
    public static ApiResponse<T> NoConnection(string message) =>
        new(false, default, message, null, IsConnectionError: true);
}
