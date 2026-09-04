namespace WaiCoach.Api.Services;

public class ClaudeApiException : Exception
{
    public int? StatusCode { get; }

    public ClaudeApiException(string message, int? statusCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
    }
}
