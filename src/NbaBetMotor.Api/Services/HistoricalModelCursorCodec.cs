using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using NbaBetMotor.Application.PlayerCards.Historical;

namespace NbaBetMotor.Api.Services;

public static class HistoricalModelCursorCodec
{
    public const int MaxLength = 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 8 };

    public static string? Encode(HistoricalModelReadCursor? cursor) => cursor is null
        ? null : WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(cursor, Json));

    public static HistoricalModelReadCursor? Decode(string? value)
    {
        if (value is null) return null;
        if (value.Length is < 1 or > MaxLength || value.Any(c => !(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z'
                or >= '0' and <= '9' or '-' or '_')))
            throw new ArgumentException("Geçersiz devam bilgisi.", nameof(value));
        try
        {
            return JsonSerializer.Deserialize<HistoricalModelReadCursor>(WebEncoders.Base64UrlDecode(value), Json)
                ?? throw new ArgumentException("Geçersiz devam bilgisi.", nameof(value));
        }
        catch (Exception exception) when (exception is JsonException or FormatException)
        {
            throw new ArgumentException("Geçersiz devam bilgisi.", nameof(value), exception);
        }
    }
}
