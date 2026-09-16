using System.Text.Json;

namespace WaiCoach.Api.Services;

/// <summary>
/// Graph Communications calling notifications for application-hosted media.
/// Call learner uses ACS CallDisconnected on this API; Join live only forwarded
/// those payloads to the VM worker, so feedback never ran here.
/// </summary>
public static class GraphCallEndedParser
{
    public static bool IsCallEnded(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return IsCallEnded(document.RootElement);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static bool IsCallEnded(JsonElement root)
    {
        if (IsEndedNotification(root))
        {
            return true;
        }

        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in root.EnumerateObject())
            {
                if (IsCallEnded(property.Value))
                {
                    return true;
                }
            }
        }
        else if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                if (IsCallEnded(item))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool IsTerminatedState(string? state)
        => string.Equals(state, "terminated", StringComparison.OrdinalIgnoreCase)
            || string.Equals(state, "terminating", StringComparison.OrdinalIgnoreCase);

    internal static bool IsEndedNotification(JsonElement notification)
    {
        if (notification.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var resource = ReadString(notification, "resourceUrl") ?? ReadString(notification, "resource") ?? string.Empty;
        if (resource.Contains("/participants", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var changeType = ReadString(notification, "changeType");
        var isCallResource = resource.Contains("/calls/", StringComparison.OrdinalIgnoreCase)
            || resource.Contains("/app/calls", StringComparison.OrdinalIgnoreCase);
        if (isCallResource && string.Equals(changeType, "deleted", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!notification.TryGetProperty("resourceData", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var odataType = ReadString(data, "@odata.type") ?? string.Empty;
        if (odataType.Contains("participant", StringComparison.OrdinalIgnoreCase)
            || odataType.Contains("Operation", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return IsTerminatedState(ReadString(data, "state"));
    }

    private static string? ReadString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
