using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NbaBetMotor.Infrastructure.PlayerCards;

/// <summary>Canonical JSON for semantic identities; timestamps are deliberately excluded by the caller.</summary>
internal static class CardStorageJson
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    internal static string Write<T>(T value) => Canonicalize(JsonSerializer.Serialize(value, Options));
    internal static T Read<T>(string json) => JsonSerializer.Deserialize<T>(Canonicalize(json), Options)
        ?? throw new InvalidOperationException("Stored card JSON was null.");
    internal static string Hash<T>(T value) => HashText(Write(value));
    internal static string HashText(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    internal static readonly string MissingAnnualHash = HashText("annual_reference_missing");

    internal static string Canonicalize(string json)
    {
        using var document = JsonDocument.Parse(json);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) WriteElement(writer, document.RootElement);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteElement(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                var properties = element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).ToArray();
                if (properties.Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != properties.Length)
                    throw new ArgumentException("Duplicate JSON properties are not canonical input.");
                foreach (var property in properties)
                {
                    writer.WritePropertyName(property.Name);
                    WriteElement(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray()) WriteElement(writer, item);
                writer.WriteEndArray();
                break;
            case JsonValueKind.Number:
                writer.WriteRawValue(element.GetDecimal().ToString("G29", CultureInfo.InvariantCulture));
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }
}
