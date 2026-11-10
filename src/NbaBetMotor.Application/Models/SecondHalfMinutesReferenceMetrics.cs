using System.Collections.ObjectModel;
using System.Globalization;
using NbaBetMotor.Application.PlayerCards.Historical;

namespace NbaBetMotor.Application.Models;

public sealed record SecondHalfMinutesReferenceGame(long GameId, DateOnly GameDate, string Status, string? ReasonCode,
    string? LabelStatus, int? ScoreRevision, string? TruthHash, string? InputHash, int? OutsidePlayers,
    int? OutsideSeconds, int? ActualSeconds, IReadOnlyList<SecondHalfMinutesReferencePlayer> Players, bool PredictionSaved = false);

public sealed record SecondHalfMinutesReferencePlayer(long TeamSeasonId, long PlayerId, bool? Starter, int? FirstHalfSeconds,
    int HistoryGames, int? ActualSeconds, int? B0, int? B1, int? B2, IReadOnlyDictionary<decimal, int?> B2Sweep);

public sealed record SecondHalfMinutesReferenceWindow(DateOnly FromDate, DateOnly ToDate, int TotalGames, int CommonGames,
    int PredictedGames, int SkippedGames, int OutsideMeasuredGames, int OutsidePlayerAppearances, int OutsideSeconds, int MeasuredActualSeconds,
    IReadOnlyList<SecondHalfMinutesReferenceMethod> Methods, IReadOnlyList<SecondHalfMinutesReferenceSlice> Weeks,
    IReadOnlyList<SecondHalfMinutesReferenceSlice> Groups, IReadOnlyDictionary<string, int> Exclusions);

public sealed record SecondHalfMinutesReferenceMethod(string Id, int ScoredGames, int Players, decimal? MaeSeconds,
    decimal? GameMaeSeconds, decimal? Within120Rate, decimal? BiasSeconds, int? P90Seconds);

public sealed record SecondHalfMinutesReferenceSlice(string Id, int CommonGames,
    IReadOnlyList<SecondHalfMinutesReferenceMethod> Methods);

public sealed record SecondHalfMinutesReferenceWeightMetric(decimal Weight, SecondHalfMinutesReferenceMethod Metric);

public sealed record SecondHalfMinutesReferenceWeightSelection(DateOnly FromDate, DateOnly ToDate, int CommonGames,
    decimal SelectedWeight, IReadOnlyList<SecondHalfMinutesReferenceWeightMetric> Grid);

/// <summary>Pairs complete games across methods before comparing errors. Dates are source game dates.</summary>
public static class SecondHalfMinutesReferenceMetrics
{
    private const int PlayerLimitSeconds = 1440;
    private const int LowHistoryGames = 5;

    private static readonly (string Id, Func<SecondHalfMinutesReferencePlayer, bool> Include)[] Groups =
    [
        ("starter", p => p.Starter == true),
        ("bench", p => p.Starter == false),
        ("starter_unknown", p => p.Starter is null),
        ("h1_zero", p => p.FirstHalfSeconds == 0),
        ("low_history", p => p.HistoryGames < LowHistoryGames)
    ];

    public static SecondHalfMinutesReferenceWindow Summarize(IReadOnlyList<SecondHalfMinutesReferenceGame> games,
        DateOnly from, DateOnly to, decimal? b2Weight = null)
    {
        if (b2Weight is { } weight) ValidateWeight(weight);
        var selected = InWindow(games, from, to);
        int? B2(SecondHalfMinutesReferencePlayer player) => b2Weight is { } chosen
            ? player.B2Sweep.GetValueOrDefault(chosen) : player.B2;

        var exclusions = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var common = new List<SecondHalfMinutesReferenceGame>();
        foreach (var game in selected)
        {
            var reason = Exclusion(game) ?? (game.Players.All(p => IsDuration(B2(p))) ? null : "prediction_missing");
            if (reason is null) common.Add(game);
            else exclusions[reason] = exclusions.GetValueOrDefault(reason) + 1;
        }

        var commonByWeek = common.ToLookup(game => WeekStart(game.GameDate));
        var weeks = selected.Select(game => WeekStart(game.GameDate)).Distinct().Order().Select(week =>
        {
            var matches = commonByWeek[week].ToArray();
            return new SecondHalfMinutesReferenceSlice(week.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                matches.Length, Methods(matches, B2));
        }).ToArray();
        var groups = Groups.Select(group =>
        {
            var matches = common.Select(game => game with { Players = game.Players.Where(group.Include).ToArray() })
                .Where(game => game.Players.Count > 0).ToArray();
            return new SecondHalfMinutesReferenceSlice(group.Id, matches.Length, Methods(matches, B2));
        }).ToArray();

        // Coverage is separate from accuracy: known missed minutes still count on an unscorable prediction.
        var measured = selected.Where(game => game.Status == "completed" && game.LabelStatus != "review_excluded"
            && game.OutsidePlayers is >= 0 && game.OutsideSeconds is >= 0 && game.ActualSeconds is >= 0
            && game.OutsideSeconds <= game.ActualSeconds).ToArray();
        return new(from, to, selected.Length, common.Count, selected.Count(g => g.PredictionSaved || g.InputHash is not null),
            selected.Count(g => g.Status == "skipped"), measured.Length, measured.Sum(g => g.OutsidePlayers!.Value),
            measured.Sum(g => g.OutsideSeconds!.Value), measured.Sum(g => g.ActualSeconds!.Value), Methods(common, B2),
            Array.AsReadOnly(weeks), Array.AsReadOnly(groups), new ReadOnlyDictionary<string, int>(exclusions));
    }

    public static SecondHalfMinutesReferenceWeightSelection SelectWeight(IReadOnlyList<SecondHalfMinutesReferenceGame> games,
        DateOnly from, DateOnly to, IReadOnlyList<decimal> weights)
    {
        ArgumentNullException.ThrowIfNull(weights);
        if (weights.Count == 0 || weights.Distinct().Count() != weights.Count)
            throw new ArgumentException("B2 ağırlık adayları boş veya tekrarlı olamaz.", nameof(weights));
        foreach (var weight in weights) ValidateWeight(weight);

        var common = InWindow(games, from, to).Where(game => Exclusion(game) is null
            && game.Players.All(player => weights.All(weight => IsDuration(player.B2Sweep.GetValueOrDefault(weight)))))
            .ToArray();
        if (common.Length == 0)
            throw new HistoricalReadConflictException("second_half_reference_no_common_games",
                "Seçim döneminde bütün referans ve B2 ağırlıkları için ortak, eksiksiz maç bulunamadı.");

        var grid = weights.Order().Select(weight => new SecondHalfMinutesReferenceWeightMetric(weight,
            Method("B2", common, player => player.B2Sweep[weight]))).ToArray();
        var selected = grid.OrderBy(result => result.Metric.MaeSeconds)
            .ThenBy(result => Math.Abs(result.Weight - .5m)).ThenBy(result => result.Weight).First();
        return new(from, to, common.Length, selected.Weight, Array.AsReadOnly(grid));
    }

    private static SecondHalfMinutesReferenceGame[] InWindow(IReadOnlyList<SecondHalfMinutesReferenceGame> games, DateOnly from, DateOnly to)
    {
        ArgumentNullException.ThrowIfNull(games);
        if (from > to) throw new ArgumentException("Referans aralığının başlangıcı bitişten sonra olamaz.", nameof(from));
        var selected = games.Where(game => game.GameDate >= from && game.GameDate <= to)
            .OrderBy(game => game.GameDate).ThenBy(game => game.GameId).ToArray();
        if (selected.Select(game => game.GameId).Distinct().Count() != selected.Length)
            throw new ArgumentException("Aynı maç referans aralığında birden fazla kez yer alıyor.", nameof(games));
        return selected;
    }

    private static string? Exclusion(SecondHalfMinutesReferenceGame game)
    {
        if (game.Status != "completed") return game.ReasonCode ?? $"game_{game.Status}";
        if (game.LabelStatus != "valid") return game.ReasonCode ?? $"label_{game.LabelStatus ?? "missing"}";
        if (game.ScoreRevision is not > 0 || string.IsNullOrEmpty(game.TruthHash) || string.IsNullOrEmpty(game.InputHash))
            return "score_provenance_missing";
        if (game.Players.Count == 0) return "candidate_roster_empty";
        if (game.Players.Select(p => (p.TeamSeasonId, p.PlayerId)).Distinct().Count() != game.Players.Count)
            return "candidate_roster_conflict";
        if (game.Players.Any(p => !IsDuration(p.ActualSeconds))) return "candidate_actual_missing";
        if (game.Players.Any(p => !IsDuration(p.B0) || !IsDuration(p.B1))) return "prediction_missing";
        return null;
    }

    private static IReadOnlyList<SecondHalfMinutesReferenceMethod> Methods(IReadOnlyList<SecondHalfMinutesReferenceGame> games,
        Func<SecondHalfMinutesReferencePlayer, int?> b2) => Array.AsReadOnly(new[]
    {
        Method("B0", games, p => p.B0), Method("B1", games, p => p.B1), Method("B2", games, b2)
    });

    private static SecondHalfMinutesReferenceMethod Method(string id, IReadOnlyList<SecondHalfMinutesReferenceGame> games,
        Func<SecondHalfMinutesReferencePlayer, int?> prediction)
    {
        if (games.Count == 0) return new(id, 0, 0, null, null, null, null, null);
        var errors = new List<int>();
        long absoluteSum = 0;
        long signedSum = 0;
        var within = 0;
        decimal gameMeanSum = 0;
        foreach (var game in games)
        {
            var gameSum = 0;
            foreach (var player in game.Players)
            {
                var signed = prediction(player)!.Value - player.ActualSeconds!.Value;
                var absolute = Math.Abs(signed);
                errors.Add(absolute);
                gameSum += absolute;
                signedSum += signed;
                if (absolute <= 120) within++;
            }
            absoluteSum += gameSum;
            gameMeanSum += (decimal)gameSum / game.Players.Count;
        }
        errors.Sort();
        var count = errors.Count;
        var p90Index = (int)((9L * count + 9) / 10) - 1;
        return new(id, games.Count, count, (decimal)absoluteSum / count, gameMeanSum / games.Count,
            (decimal)within / count, (decimal)signedSum / count, errors[p90Index]);
    }

    private static bool IsDuration(int? seconds) => seconds is >= 0 and <= PlayerLimitSeconds;

    private static DateOnly WeekStart(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    private static void ValidateWeight(decimal weight)
    {
        if (weight is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(weight), "B2 ağırlığı 0 ile 1 arasında olmalı.");
    }
}
