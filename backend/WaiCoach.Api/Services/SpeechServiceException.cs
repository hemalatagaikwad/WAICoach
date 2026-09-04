namespace WaiCoach.Api.Services;

public class SpeechServiceException : Exception
{
    public int? StatusCode { get; }

    public SpeechServiceException(string message, int? statusCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
    }
}
