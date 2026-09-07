using System.Text.Json;
using WaiCoach.Api.DTOs;

namespace WaiCoach.Api.Services;

public static class TeamsMeetingUrls
{
    public static bool IsNativeTeamsJoinUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var parsed))
        {
            return false;
        }

        var host = parsed.Host.ToLowerInvariant();
        var isTeamsHost = host.Contains("teams.microsoft.com", StringComparison.Ordinal)
            || host.Contains("teams.live.com", StringComparison.Ordinal);
        if (!isTeamsHost)
        {
            return false;
        }

        return !parsed.AbsolutePath.Contains("/l/entity/", StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryParseJoinInfo(string? url, out TeamsMeetingJoinInfo info)
    {
        info = new TeamsMeetingJoinInfo();
        if (!IsNativeTeamsJoinUrl(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var joinIndex = Array.FindIndex(segments, s => s.Equals("meetup-join", StringComparison.OrdinalIgnoreCase));
        if (joinIndex < 0 || joinIndex + 1 >= segments.Length)
        {
            return false;
        }

        var threadId = Uri.UnescapeDataString(segments[joinIndex + 1]);
        var messageId = joinIndex + 2 < segments.Length
            ? Uri.UnescapeDataString(segments[joinIndex + 2])
            : "0";

        if (string.IsNullOrWhiteSpace(threadId))
        {
            return false;
        }

        TryReadContext(uri.Query, out var tenantId, out var organizerId);

        info = new TeamsMeetingJoinInfo
        {
            JoinUrl = url,
            ThreadId = threadId,
            MessageId = string.IsNullOrWhiteSpace(messageId) ? "0" : messageId,
            OrganizerId = organizerId,
            OrganizerTenantId = tenantId
        };
        return true;
    }

    private static void TryReadContext(string query, out string? tenantId, out string? organizerId)
    {
        tenantId = null;
        organizerId = null;
        if (string.IsNullOrWhiteSpace(query))
        {
            return;
        }

        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var key = Uri.UnescapeDataString(part[..eq]);
            if (!key.Equals("context", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var json = UnescapeUntilJson(part[(eq + 1)..]);
            try
            {
                using var doc = JsonDocument.Parse(json);
                tenantId = ReadIgnoreCase(doc.RootElement, "Tid") ?? ReadIgnoreCase(doc.RootElement, "tenantId");
                organizerId = ReadIgnoreCase(doc.RootElement, "Oid") ?? ReadIgnoreCase(doc.RootElement, "organizerId");
            }
            catch (JsonException)
            {
                // Join URL is still usable for thread id even without context.
            }

            return;
        }
    }

    private static string UnescapeUntilJson(string value)
    {
        var current = value;
        for (var i = 0; i < 4; i++)
        {
            if (current.TrimStart().StartsWith('{'))
            {
                return current;
            }

            current = Uri.UnescapeDataString(current);
        }

        return current;
    }

    private static string? ReadIgnoreCase(JsonElement element, string name)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.String)
            {
                return property.Value.GetString();
            }
        }

        return null;
    }
}
