using System.Collections.Concurrent;

namespace WaiCoach.Api.Services;

public class CallAudioCache
{
    private readonly ConcurrentDictionary<string, (byte[] Bytes, string ContentType, DateTime Expires)> _items = new();

    public string Store(byte[] audio, string contentType, TimeSpan? ttl = null)
    {
        var id = Guid.NewGuid().ToString("N");
        _items[id] = (audio, contentType, DateTime.UtcNow.Add(ttl ?? TimeSpan.FromMinutes(10)));
        return id;
    }

    public bool TryGet(string id, out byte[] audio, out string contentType)
    {
        audio = [];
        contentType = "audio/mpeg";
        if (!_items.TryGetValue(id, out var item) || item.Expires < DateTime.UtcNow)
        {
            _items.TryRemove(id, out _);
            return false;
        }

        audio = item.Bytes;
        contentType = item.ContentType;
        return true;
    }
}
