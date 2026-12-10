namespace ChristSays.Core.Common;

/// <summary>An error that is safe to show to the app, with an HTTP status.</summary>
public sealed class AppException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;

    public static AppException BadRequest(string code, string message) => new(400, code, message);
    public static AppException Unauthorized(string message = "Sign in again.") => new(401, "unauthorized", message);
    public static AppException NotFound(string message = "Not found.") => new(404, "not_found", message);
    public static AppException Conflict(string code, string message) => new(409, code, message);
}
