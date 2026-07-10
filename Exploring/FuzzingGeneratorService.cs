using Microsoft.OpenApi.Models;

namespace Accellware.ApiLoadTest.Exploring;

public static class FuzzingGeneratorService
{
    [ThreadStatic]
    private static Random? _random;

    private static Random Rng => _random ??= new Random(Guid.NewGuid().GetHashCode());

    public static object? GenerateValueForParameter(OpenApiParameter parameter, SessionEntityCache entityCache)
    {
        string name = parameter.Name;
        
        if (name.Equals("culture", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("accept-language", StringComparison.OrdinalIgnoreCase))
        {
            return "en";
        }

        if (name.Contains("Id", StringComparison.OrdinalIgnoreCase))
        {
            var cachedId = entityCache.GetRandomEntityId(name);
            if (cachedId is not null)
            {
                return cachedId;
            }
        }

        return GenerateValueForSchema(parameter.Schema, name, entityCache);
    }

    public static Dictionary<string, object> GeneratePayload(OpenApiSchema? requestSchema, SessionEntityCache entityCache)
    {
        var payload = new Dictionary<string, object>();
        if (requestSchema?.Properties is null) return payload;

        foreach (var (propName, propSchema) in requestSchema.Properties)
        {
            var val = GenerateValueForSchema(propSchema, propName, entityCache);
            if (val is not null)
            {
                payload[propName] = val;
            }
        }

        return payload;
    }

    private static object? GenerateValueForSchema(OpenApiSchema? schema, string propertyName, SessionEntityCache entityCache)
    {
        if (schema is null) return null;

        if (propertyName.Equals("culture", StringComparison.OrdinalIgnoreCase) ||
            propertyName.Equals("accept-language", StringComparison.OrdinalIgnoreCase))
        {
            return "en";
        }

        if (propertyName.Contains("Id", StringComparison.OrdinalIgnoreCase))
        {
            var cachedId = entityCache.GetRandomEntityId(propertyName);
            if (cachedId is not null)
            {
                return schema.Type == "integer" && int.TryParse(cachedId, out int intId) ? intId : (object)cachedId;
            }
        }

        return schema.Type switch
        {
            "integer" => Rng.Next(1, 1000),
            "number" => Math.Round(Rng.NextDouble() * 1000.0, 2),
            "boolean" => Rng.Next(2) == 0,
            "string" => schema.Format switch
            {
                "date-time" => DateTime.UtcNow.ToString("O"),
                "uuid" => Guid.NewGuid().ToString(),
                "email" => $"testuser_{Rng.Next(10000)}@example.com",
                _ => $"test_string_{Rng.Next(1000, 9999)}"
            },
            "array" => GenerateArrayValue(schema.Items, propertyName, entityCache),
            "object" => GeneratePayload(schema, entityCache),
            _ => $"test_val_{Rng.Next(100)}"
        };
    }

    private static object? GenerateArrayValue(OpenApiSchema? itemSchema, string propertyName, SessionEntityCache entityCache)
    {
        if (itemSchema is null) return Array.Empty<object>();
        
        int count = Rng.Next(1, 4);
        var list = new List<object>();
        for (int i = 0; i < count; i++)
        {
            var val = GenerateValueForSchema(itemSchema, propertyName, entityCache);
            if (val is not null)
            {
                list.Add(val);
            }
        }
        return list;
    }

    public static string InterpolateUrlPath(string rawPath, SessionEntityCache entityCache)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return rawPath;

        var sb = new System.Text.StringBuilder(rawPath);
        int startIdx = 0;
        while ((startIdx = sb.ToString().IndexOf('{', startIdx)) != -1)
        {
            int endIdx = sb.ToString().IndexOf('}', startIdx);
            if (endIdx != -1)
            {
                string key = sb.ToString().Substring(startIdx + 1, endIdx - startIdx - 1);
                string? replacement = null;

                if (key.Equals("culture", StringComparison.OrdinalIgnoreCase))
                {
                    replacement = "en";
                }
                else
                {
                    replacement = entityCache.GetRandomEntityId(key);
                    if (replacement is null && key.Contains("Id", StringComparison.OrdinalIgnoreCase))
                    {
                        replacement = Rng.Next(1, 1000).ToString();
                    }
                }

                if (replacement is not null)
                {
                    sb.Remove(startIdx, endIdx - startIdx + 1);
                    sb.Insert(startIdx, replacement);
                    startIdx += replacement.Length;
                }
                else
                {
                    startIdx = endIdx + 1;
                }
            }
            else
            {
                break;
            }
        }
        return sb.ToString();
    }
}
