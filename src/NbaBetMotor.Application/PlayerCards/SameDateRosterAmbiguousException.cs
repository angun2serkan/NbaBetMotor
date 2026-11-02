using System.Globalization;

namespace NbaBetMotor.Application.PlayerCards;

/// <summary>A same-date group whose roster order cannot be resolved without changing numeric results.</summary>
public sealed class SameDateRosterAmbiguousException : ArgumentException
{
    public const string ErrorCode = "daily_same_date_roster_ambiguous";

    public SameDateRosterAmbiguousException(long playerId, DateOnly gameDate, IEnumerable<long> gameIds)
        : base(string.Create(CultureInfo.InvariantCulture,
            $"Multiple games on one player/source date have no unambiguous recency order. Oyuncu {playerId}, tarih {gameDate:yyyy-MM-dd}: aynı gün kayıtları desteklenen eşdeğer inactive koşullarını sağlamıyor."))
    {
        PlayerId = playerId;
        GameDate = gameDate;
        GameIds = Array.AsReadOnly(gameIds.Distinct().Order().ToArray());
    }

    public string Code => ErrorCode;
    public long PlayerId { get; }
    public DateOnly GameDate { get; }
    public IReadOnlyList<long> GameIds { get; }
}
