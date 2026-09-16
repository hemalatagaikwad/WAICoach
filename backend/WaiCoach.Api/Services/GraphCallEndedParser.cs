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

    /// <summary>
    /// Graph often encrypts calling payloads, so plaintext <c>state: terminated</c> is missing.
    /// After hang-up the worker can still report Established from the original join, so that
    /// flag is ignored. A live call has ended when Graph says so, or the worker is idle
    /// with LastCallState terminated/terminating.
    /// </summary>
    public static bool ShouldCompleteLiveJoin(
        string? json,
        bool attached,
        bool joining,
        string? lastCallState)
        => IsCallEnded(json) || WorkerShowsLiveCallEnded(attached, joining, lastCallState);

    public static bool WorkerShowsLiveCallEnded(bool attached, bool joining, string? lastCallState)
        => !attached && !joining && IsTerminatedState(lastCallState);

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

        if (IsTerminatedState(ReadString(notification, "state")) && isCallResource)
        {
            return true;
        }

        if (!notification.TryGetProperty("resourceData", out var data))
        {
            return false;
        }

        if (data.ValueKind == JsonValueKind.String)
        {
            var raw = data.GetString();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            try
            {
                using var inner = JsonDocument.Parse(raw);
                if (inner.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return IsCallEnded(inner.RootElement);
                }

                var innerType = ReadString(inner.RootElement, "@odata.type") ?? string.Empty;
                if (innerType.Contains("participant", StringComparison.OrdinalIgnoreCase)
                    || innerType.Contains("Operation", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                return IsTerminatedState(ReadString(inner.RootElement, "state"))
                    || IsCallEnded(inner.RootElement);
            }
            catch (JsonException)
            {
                return false;
            }
        }

        if (data.ValueKind != JsonValueKind.Object)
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
