namespace Accellware.ApiLoadTest.Exploring;

public sealed class SessionEntityCache
{
    private readonly Dictionary<string, List<string>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private readonly Random _random = new();

    public void StoreEntityId(string key, string id)
    {
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(id)) return;

        lock (_lock)
        {
            if (!_cache.TryGetValue(key, out var list))
            {
                list = new List<string>(100);
                _cache[key] = list;
            }

            list.Add(id);

            if (list.Count > 100)
            {
                list.RemoveAt(0); // Bounded memory per NFR-2
            }
        }
    }

    public string? GetRandomEntityId(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;

        lock (_lock)
        {
            if (_cache.TryGetValue(key, out var list) && list.Count > 0)
            {
                int index = _random.Next(list.Count);
                return list[index];
            }
        }

        return null;
    }
    public void ExtractAndCacheFromResponse(string responseJsonBody)
    {
        if (string.IsNullOrWhiteSpace(responseJsonBody)) return;

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(responseJsonBody);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) return;

            string[] targetKeys = { "id", "userId", "orderId", "clientId", "announceId", "categoryId" };
            foreach (var key in targetKeys)
            {
                if (doc.RootElement.TryGetProperty(key, out var val))
                {
                    if (val.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        StoreEntityId(key, val.GetString()!);
                    }
                    else if (val.ValueKind == System.Text.Json.JsonValueKind.Number)
                    {
                        StoreEntityId(key, val.GetRawText());
                    }
                }
            }
        }
        catch
        {
            // Ignore JSON parsing errors silently during auto-extraction
        }
    }
}
