using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace WaiCoach.Api.Services;

public static class CallMediaWebSocketHandler
{
    public static async Task AcceptAsync(HttpContext context, IMeetingVoiceCallService voiceCalls)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        if (!Guid.TryParse(context.Request.Query["meetingId"], out var meetingId))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var buffer = new byte[64 * 1024];
        var json = new StringBuilder();

        while (socket.State == WebSocketState.Open)
        {
            var result = await socket.ReceiveAsync(buffer, context.RequestAborted);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, string.Empty, context.RequestAborted);
                break;
            }

            json.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
            if (!result.EndOfMessage)
            {
                continue;
            }

            var payload = json.ToString();
            json.Clear();

            if (TryReadPcm(payload, out var pcm))
            {
                await voiceCalls.HandleMediaAudioAsync(meetingId, pcm, context.RequestAborted);
            }
        }
    }

    private static bool TryReadPcm(string payload, out byte[] pcm)
    {
        pcm = [];
        if (string.IsNullOrWhiteSpace(payload))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (!TryGetPropertyIgnoreCase(root, "audioData", out var audioData)
                && !TryGetPropertyIgnoreCase(root, "AudioData", out audioData))
            {
                return false;
            }

            if (audioData.ValueKind == JsonValueKind.Object
                && TryGetPropertyIgnoreCase(audioData, "silent", out var silent)
                && silent.ValueKind == JsonValueKind.True)
            {
                return false;
            }

            if (!TryGetPropertyIgnoreCase(audioData, "data", out var data)
                && !TryGetPropertyIgnoreCase(audioData, "Data", out data))
            {
                return false;
            }

            var encoded = data.GetString();
            if (string.IsNullOrWhiteSpace(encoded))
            {
                return false;
            }

            pcm = Convert.FromBase64String(encoded);
            return pcm.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement element, string name, out JsonElement value)
    {
        if (element.TryGetProperty(name, out value))
        {
            return true;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}
