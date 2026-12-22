namespace WebApi.Errors;

public class DomainException : Exception
{
    public int StatusCode { get; }

    public string? Reason { get; }

    public DomainException(int statusCode, string title, string? reason = null)
        : base(title)
    {
        StatusCode = statusCode;
        Reason = reason;
    }

    public static DomainException BadRequest(string title = "Bad request", string? reason = null)
    {
        return new DomainException(StatusCodes.Status400BadRequest, title, reason);
    }

    public static DomainException NotFound(string title = "Not found")
    {
        return new DomainException(StatusCodes.Status404NotFound, title);
    }

    public static DomainException Conflict(string reason, string title = "Conflict")
    {
        return new DomainException(StatusCodes.Status409Conflict, title, reason);
    }
}
