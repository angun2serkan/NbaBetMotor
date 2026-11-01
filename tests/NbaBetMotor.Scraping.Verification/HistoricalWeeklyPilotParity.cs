using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Application.PlayerCards.Persistence;

internal static partial class HistoricalWeeklyPilotVerification
{
    private static object RawPrefix(CardInputCapture capture) => new
    {
        observations = capture.Rows.Select(r => r.Game).OrderBy(g => g.PlayerId).ThenBy(g => g.GameDate).ThenBy(g => g.GameId),
        games = capture.GameIds.Order(), players = capture.PlayerIds.Order(),
        exclusions = (capture.ExcludedGames ?? []).OrderBy(g => g.GameId)
    };

    private static void VerifyRawPrefixes(HistoricalCalculationInput input, CardInputCapture frozen,
        HistoricalWeeklyPilotFixture.Fixture fixture, LegacyResult legacy)
    {
        foreach (var day in fixture.Cutoffs)
        {
            var prefix = input.Source.Games.Where(g => g.GameDate < day).ToArray();
            var gameIds = prefix.Select(g => g.GameId).ToHashSet();
            var comparable = new
            {
                observations = input.Observations.Where(g => g.GameDate < day).OrderBy(g => g.PlayerId).ThenBy(g => g.GameDate).ThenBy(g => g.GameId),
                games = prefix.Select(g => g.GameId).Order(),
                players = input.References.Select(r => r.PlayerId).Concat(prefix.SelectMany(g => g.RosterPlayerIds)).Distinct().Order(),
                exclusions = (frozen.ExcludedGames ?? []).Where(g => gameIds.Contains(g.GameId)).OrderBy(g => g.GameId)
            };
            Check(Digest(comparable) == legacy.RawPrefixDigests[day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)],
                $"Frozen daily/source observations, roster universe, catalogue or exclusion evidence differ at {day}.");
        }
    }

    private static void VerifyValues(IReadOnlyList<HistoricalModelPlayerDay> rows, HistoricalCalculationInput input,
        HistoricalWeeklyPilotFixture.Fixture fixture, LegacyResult legacy)
    {
        Check(rows.Count == legacy.Values.Count && rows.Select(r => (r.AsOfDateExclusive, r.PlayerId))
            .SequenceEqual(legacy.Values.Keys.OrderBy(p => p.Day).ThenBy(p => p.Player)),
            "Legacy and historical player/day universes differ or are duplicated.");
        foreach (var row in rows)
        {
            var stored = legacy.Values[(row.AsOfDateExclusive, row.PlayerId)]; var expected = stored.Value;
            Check(row.AnnualCardId == stored.AnnualCardId && row.ReferenceStatus == expected.ReferenceStatus
                && row.ReferenceSeasonEndYear == expected.ReferenceSeasonEndYear && row.Status == expected.Status
                && row.IncludedPlayerGames == expected.Coverage!.IncludedPlayerGames
                && row.ExcludedPlayerGames == expected.Coverage.ExcludedPlayerGames && row.CoverageStatus == expected.Coverage.Status
                && row.DaysSinceLastObservation == expected.DaysSinceLastObservation
                && row.DaysSinceLastParticipation == expected.DaysSinceLastParticipation,
                "Stored reference, quality, participation status or recency differs between production paths.");
            Check(Canonical(row.TeamStints) == Canonical(expected.TeamStints) && Canonical(row.Issues) == Canonical(expected.Issues),
                "Stored team history or explanatory issues differ between production paths.");
            var prefix = input.Source.Games.Where(g => g.GameDate < row.AsOfDateExclusive).ToArray();
            var excluded = prefix.Where(g => g.IsExcluded).ToArray();
            var reconstructed = new CardSeasonCoverage("exclude_pending_reviews_v1", prefix.Length, prefix.Length - excluded.Length,
                excluded.Length, row.IncludedPlayerGames, row.ExcludedPlayerGames ?? throw new InvalidOperationException("The archived legacy benchmark requires known excluded-player membership."),
                excluded.Where(g => g.RosterPlayerIds.Contains(row.PlayerId)).Select(g => g.GameId).Order().ToArray(), row.CoverageStatus);
            Check(Canonical(reconstructed) == Canonical(expected.Coverage), "Stored player coverage plus frozen catalogue does not reconstruct the full legacy coverage.");
            foreach (var size in new[] { 0, 5, 10, 20 })
            {
                var previous = size == 0 ? expected.SeasonToDate : expected.Windows[size]; var actual = row.Windows[size];
                Check(actual.WindowSize == size && actual.HalfLife == previous.HalfLife
                    && actual.GamesObserved == previous.GamesObserved && actual.GamesPlayed == previous.GamesPlayed
                    && actual.GamesParticipationKnown == previous.GamesParticipationKnown
                    && actual.FirstObservedDate == previous.FirstObservedDate && actual.LatestObservedDate == previous.LatestObservedDate
                    && actual.LatestPlayedDate == previous.LatestPlayedDate, "A stored window support or date differs from the legacy value.");
                Check(size == 0 ? actual.PlayedGameIds is null && actual.RosterGameIds is null
                    : actual.PlayedGameIds!.SequenceEqual(previous.PlayedGameIds) && actual.RosterGameIds!.SequenceEqual(previous.RosterGameIds),
                    "Recent played/roster membership differs, or unbounded season membership leaked into the model contract.");
                Check(actual.Participation == previous.Participation && actual.StarterFrequency == previous.StarterFrequency
                    && actual.H2TimeShare == previous.H2TimeShare, "Stored global role ratios differ at exact decimal precision.");
                foreach (var half in new[] { CardScope.H1, CardScope.H2 })
                {
                    var left = actual.Halves[half]; var right = previous.Halves[half];
                    Check(left.Scope == right.Scope && left.Metrics.Count == 20 && Same(left.Metrics, right.Metrics),
                        "One of 20 metric records lost exact decimal/null totals, weights or support.");
                    Check(left.Ratios.Count == 9 && Same(left.Ratios, right.Ratios), "One of nine paired ratio records differs.");
                    Check(left.Shooting.Count == 3 && Same(left.Shooting, right.Shooting), "FT/2P/3P raw, weighted or prior-smoothed shooting differs.");
                    Check(Canonical(left.Issues) == Canonical(right.Issues), "Half-specific quality issues differ.");
                }
            }
            // Differences are not stored in the bounded model contract. Reconstruct them with the existing
            // approved engine over the stored 5/10/20 windows, then compare the full legacy record.
            var converted = row.Windows.Where(p => p.Key != 0).ToDictionary(p => p.Key, p =>
                new CardWindowSummary(p.Key, p.Value.HalfLife, p.Value.GamesObserved, p.Value.GamesPlayed,
                    p.Value.GamesParticipationKnown, p.Value.PlayedGameIds!, p.Value.RosterGameIds!,
                    p.Value.FirstObservedDate, p.Value.LatestObservedDate, p.Value.LatestPlayedDate,
                    p.Value.Participation, p.Value.StarterFrequency, p.Value.Halves, p.Value.H2TimeShare));
            var engine = typeof(DailyStateCalculator).Assembly.GetType("NbaBetMotor.Application.PlayerCards.CardCalculationEngine")!;
            var differences = engine.GetMethod("Differences", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [converted]);
            Check(Canonical(differences) == Canonical(expected.Differences), "The stored windows do not reproduce legacy form/role differences.");
        }
        Check(rows.All(r => r.PlayerId != fixture.Future), "A future-only player leaked into a weekly universe.");
        Check(rows.Where(r => r.PlayerId == fixture.Newcomer).All(r => r.AsOfDateExclusive >= new DateOnly(2024, 1, 4)),
            "The same-day newcomer leaked into an earlier cutoff.");
        Check(rows.Any(r => r.PlayerId == fixture.MissingAnnual && r.ReferenceStatus == "annual_reference_missing")
            && rows.Any(r => r.PlayerId == fixture.Dormant && r.Status == "empty_current_season"),
            "The pilot did not exercise missing-annual and dormant annual-reference players.");
        Check(rows.Any(r => r.Windows[0].Halves[CardScope.H1].Metrics["ast"].MissingGames > 0)
            && rows.Any(r => r.Windows[0].Halves[CardScope.H1].Metrics["stl"].Total == 0m),
            "The pilot did not retain field-specific missing support and real zero values.");
    }

    private static bool Same<T>(IReadOnlyDictionary<string, T> left, IReadOnlyDictionary<string, T> right) =>
        left.Count == right.Count && left.All(p => right.TryGetValue(p.Key, out var value) && EqualityComparer<T>.Default.Equals(p.Value, value));

    private static object Semantics(IEnumerable<HistoricalModelPlayerDay> rows) => rows.Select(r => new
    {
        r.PlayerId, r.AsOfDateExclusive, r.AnnualCardId, r.ReferenceStatus, r.ReferenceSeasonEndYear, r.Status,
        r.IncludedPlayerGames, r.ExcludedPlayerGames, r.CoverageStatus, r.DaysSinceLastObservation,
        r.DaysSinceLastParticipation, r.Windows, r.TeamStints, r.Issues
    });

    private static string Digest(object? value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical(value)))).ToLowerInvariant();
    private static string Canonical(object? value)
    {
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(value));
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream)) Write(document.RootElement, writer);
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    private static void Write(JsonElement value, Utf8JsonWriter writer)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject(); foreach (var property in value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                { writer.WritePropertyName(property.Name); Write(property.Value, writer); } writer.WriteEndObject(); break;
            case JsonValueKind.Array:
                writer.WriteStartArray(); foreach (var item in value.EnumerateArray()) Write(item, writer); writer.WriteEndArray(); break;
            case JsonValueKind.Number:
                writer.WriteRawValue(value.GetDecimal().ToString("G29", CultureInfo.InvariantCulture)); break;
            default: value.WriteTo(writer); break;
        }
    }
}
