using System.Text.Json;
using CodeScope.Contracts.V1;

namespace CodeScope.Application.Services;

/// <summary>
/// Extracts configuration key structure from JSON config files while redacting sensitive values.
/// </summary>
public static class ConfigInventoryExtractor
{
    private static readonly string[] SensitiveKeys =
        ["password", "secret", "apikey", "api_key", "token", "connectionstring", "credential", "privatekey", "clientsecret"];

    public static IReadOnlyList<ConfigKeyEntryDto> ExtractRedacted(string fileName, string jsonContent)
    {
        var entries = new List<ConfigKeyEntryDto>();
        try
        {
            using var doc = JsonDocument.Parse(jsonContent);
            Walk(fileName, string.Empty, doc.RootElement, entries);
        }
        catch
        {
            // Ignore malformed JSON safely
        }
        return entries;
    }

    private static void Walk(string fileName, string prefix, JsonElement element, List<ConfigKeyEntryDto> entries)
    {
        if (entries.Count >= 200) return;

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    var path = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}:{prop.Name}";
                    Walk(fileName, path, prop.Value, entries);
                }
                break;

            case JsonValueKind.Array:
                var idx = 0;
                foreach (var item in element.EnumerateArray().Take(10))
                {
                    Walk(fileName, $"{prefix}[{idx++}]", item, entries);
                }
                break;

            default:
                var lower = prefix.ToLowerInvariant();
                var isSensitive = SensitiveKeys.Any(k => lower.Contains(k, StringComparison.Ordinal));
                var raw = element.ToString();
                var preview = isSensitive ? "***REDACTED***" : (raw.Length > 48 ? raw[..45] + "..." : raw);
                entries.Add(new ConfigKeyEntryDto(fileName, prefix, preview, isSensitive));
                break;
        }
    }
}
