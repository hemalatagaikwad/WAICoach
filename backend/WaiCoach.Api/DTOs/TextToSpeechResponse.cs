namespace WaiCoach.Api.DTOs;

public class TextToSpeechResponse
{
    public string ContentType { get; set; } = "audio/mpeg";
    public string AudioBase64 { get; set; } = string.Empty;
    public int ByteLength { get; set; }
}
