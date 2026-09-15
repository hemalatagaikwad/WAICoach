using System.Text.Json;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

public sealed class TeamsJoinInfo
{
    public string ThreadId { get; init; } = string.Empty;
    public string MessageId { get; init; } = "0";
    public string? OrganizerId { get; init; }
    public string? TenantId { get; init; }
}

public static class TeamsJoinUrlParser
{
    public static bool TryParse(string? url, out TeamsJoinInfo info)
    {
        info = new TeamsJoinInfo();
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var host = uri.Host.ToLowerInvariant();
        if (!host.Contains("teams.microsoft.com", StringComparison.Ordinal)
            && !host.Contains("teams.live.com", StringComparison.Ordinal))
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

        TryReadContext(uri.Query, out var tenantId, out var organizerId);
        info = new TeamsJoinInfo
        {
            ThreadId = threadId,
            MessageId = string.IsNullOrWhiteSpace(messageId) ? "0" : messageId,
            OrganizerId = organizerId,
            TenantId = tenantId
        };
        return !string.IsNullOrWhiteSpace(threadId) && !string.IsNullOrWhiteSpace(organizerId);
    }

    private static void TryReadContext(string query, out string? tenantId, out string? organizerId)
    {
        tenantId = null;
        organizerId = null;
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
                foreach (var property in doc.RootElement.EnumerateObject())
                {
                    if (property.Name.Equals("Tid", StringComparison.OrdinalIgnoreCase)
                        || property.Name.Equals("tenantId", StringComparison.OrdinalIgnoreCase))
                    {
                        tenantId = property.Value.GetString();
                    }

                    if (property.Name.Equals("Oid", StringComparison.OrdinalIgnoreCase)
                        || property.Name.Equals("organizerId", StringComparison.OrdinalIgnoreCase))
                    {
                        organizerId = property.Value.GetString();
                    }
                }
            }
            catch (JsonException)
            {
            }

            return;
        }
    }

    internal static string UnescapeUntilJson(string value)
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
}
