namespace NbaBetMotor.Application.PlayerCards.Historical;

/// <summary>Frozen source semantics; legacy publications are never reinterpreted using the new policy.</summary>
public static class HistoricalExclusionPolicy
{
    public const string Legacy = "retain_review_rosters_v1";
    public const string Full = "exclude_review_games_v2";
    public const string LegacyContract = "historical-player-day-v1";
    public const string FullContract = "historical-player-day-v2";

    public static bool IsSupported(string policy) => policy is Legacy or Full;
    public static string Contract(string policy) => policy switch
    {
        Legacy => LegacyContract,
        Full => FullContract,
        _ => throw new ArgumentException("Unsupported historical exclusion policy.", nameof(policy))
    };

    // Stored v2 zero means no excluded roster was attributed, not proof that this player was absent.
    public static int? ExcludedPlayerGames(string contract, string coverageStatus, int storedCount) =>
        contract == FullContract && coverageStatus == "review_games_excluded" ? null : storedCount;
}
