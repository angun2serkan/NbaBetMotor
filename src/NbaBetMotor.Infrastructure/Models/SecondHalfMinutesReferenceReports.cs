using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.PlayerCards;

namespace NbaBetMotor.Infrastructure.Models;

internal sealed class SecondHalfMinutesReferenceReports(NbaDbContext db, ISecondHalfMinutesRuns runs,
    ISecondHalfMinutesPreflight preflight) : ISecondHalfMinutesReferenceReports
{
    private const string Version = "reference-v1";
    private static readonly DateOnly OpeningEnd = new(2023, 10, 30);
    private static readonly DateOnly SelectionEnd = new(2025, 1, 15);
    private static readonly decimal[] Grid = [0m, .25m, .5m, .75m, 1m];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly IReadOnlyDictionary<decimal, int?> EmptySweep = new Dictionary<decimal, int?>();

    public async Task<SecondHalfMinutesReferenceRunReport> ReadRunAsync(Guid runId, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", token);
        var run = await runs.ReadAsync(runId, token);
        var season = SecondHalfMinutesReferenceSeason.ForYear(run.Definition.SeasonEndYear);
        var cohort = await ReadCohortAsync([runId], season, run.FromDate, run.ToDate, sweep: false, fullWindow: false, token);
        await transaction.CommitAsync(token);
        return RunReport(cohort, season, run.FromDate, run.ToDate);
    }

    public async Task<SecondHalfMinutesReferenceWeightSelection> SelectAsync(SelectSecondHalfMinutesReferenceWeight request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        var season = SecondHalfMinutesReferenceSeason.Validation;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", token);
        var early = await ReadCohortAsync(request.RunIds, season, season.FromDate, SelectionEnd, sweep: true, fullWindow: true, token);
        await transaction.CommitAsync(token);
        return SecondHalfMinutesReferenceMetrics.SelectWeight(early.Games, season.FromDate, SelectionEnd, Grid);
    }

    public async Task<SecondHalfMinutesReferenceReport> BuildAsync(BuildSecondHalfMinutesReferenceReport request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        var pilotSeason = SecondHalfMinutesReferenceSeason.Pilot;
        var validationSeason = SecondHalfMinutesReferenceSeason.Validation;
        var lateStart = SelectionEnd.AddDays(1);
        var evidence = await preflight.ReadAsync(validationSeason.EndYear, token);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", token);
        var opening = await ReadCohortAsync([request.OpeningRunId], pilotSeason, pilotSeason.FromDate, OpeningEnd, false, true, token);
        var pilot = await ReadCohortAsync(request.PilotRunIds, pilotSeason, pilotSeason.FromDate, pilotSeason.ToDate, false, true, token);
        var early = await ReadCohortAsync(request.ValidationSelectionRunIds, validationSeason, validationSeason.FromDate,
            SelectionEnd, true, true, token);
        var selection = SecondHalfMinutesReferenceMetrics.SelectWeight(early.Games, validationSeason.FromDate, SelectionEnd, Grid);
        var late = await ReadCohortAsync(request.ValidationComparisonRunIds, validationSeason, lateStart,
            validationSeason.ToDate, false, true, token);
        if (late.Weight != selection.SelectedWeight || late.FirstCreatedAt < early.LastCompletedAt)
            throw Conflict("second_half_reference_weight_not_locked", "Karşılaştırma koşuları seçimden sonra, seçilen sabit B2 ağırlığıyla açılmalı.");
        await transaction.CommitAsync(token);

        var lateWindow = SecondHalfMinutesReferenceMetrics.Summarize(late.Games, lateStart, validationSeason.ToDate);
        var strongest = lateWindow.Methods.Where(m => m.MaeSeconds.HasValue)
            .OrderBy(m => m.MaeSeconds).ThenBy(m => m.Id, StringComparer.Ordinal).FirstOrDefault()
            ?? throw Conflict("second_half_reference_no_common_games", "Karşılaştırma döneminde ortak, eksiksiz maç bulunamadı.");
        var captured = lateWindow.MeasuredActualSeconds == 0 ? 0m : 1m - (decimal)lateWindow.OutsideSeconds / lateWindow.MeasuredActualSeconds;
        var acceptance = new SecondHalfMinutesReferenceAcceptance(.05m,
            FloorWithSlack((decimal)strongest.ScoredGames / lateWindow.TotalGames), FloorWithSlack(captured),
            15, 100, ["starter", "bench", "h1_zero", "low_history"], .95m, .80m, .05m);
        var preflightSummary = new SecondHalfMinutesValidationPreflight(evidence.Games.Count,
            evidence.Games.Count(g => g.ReconstructionPreflightReady), evidence.Games.Count(g => g.ReviewExcluded),
            evidence.Games.SelectMany(g => g.ReasonCodes).GroupBy(reason => reason, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count()));

        return new(Version, RunReport(opening, pilotSeason, pilotSeason.FromDate, OpeningEnd),
            RunReport(pilot, pilotSeason, pilotSeason.FromDate, pilotSeason.ToDate),
            new(early.RunIds.Concat(late.RunIds).ToArray(), validationSeason.DatasetId, validationSeason.ManifestHash,
                CohortHash(early.Games.Concat(late.Games)), preflightSummary, selection, lateWindow), strongest.Id, acceptance);
    }

    public SecondHalfMinutesReferenceReport ReadPublished(string? version)
    {
        if (version is not (null or Version)) throw new KeyNotFoundException("İstenen referans raporu sürümü bulunamadı.");
        using var stream = typeof(SecondHalfMinutesReferenceReports).Assembly.GetManifestResourceStream("SecondHalfMinutesReferenceV1.json")
            ?? throw new KeyNotFoundException("Yayımlanmış referans raporu bulunamadı.");
        return JsonSerializer.Deserialize<SecondHalfMinutesReferenceReport>(stream, Json)
            ?? throw new InvalidOperationException("Yayımlanmış referans raporu okunamadı.");
    }

    private async Task<Cohort> ReadCohortAsync(IReadOnlyList<Guid>? ids, SecondHalfMinutesReferenceSeason season,
        DateOnly from, DateOnly to, bool sweep, bool fullWindow, CancellationToken token)
    {
        if (ids is null || ids.Count is < 1 or > 32 || ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Count)
            throw new ArgumentException("1–32 farklı tamamlanmış koşu kimliği girin.", nameof(ids));
        var headers = new List<SecondHalfMinutesRunSummary>();
        foreach (var id in ids) headers.Add(await runs.ReadAsync(id, token));
        var definition = headers[0].Definition;
        if (headers.Any(run => run.Status != "completed" || run.FromDate < from || run.ToDate > to
                || run.Definition.SeasonEndYear != season.EndYear || run.Definition.DatasetId != season.DatasetId
                || run.Definition.ManifestHash != season.ManifestHash || run.Definition.SourceId != definition.SourceId
                || run.Definition.Mode != definition.Mode || run.Definition.InputVersion != definition.InputVersion
                || run.Definition.LabelVersion != definition.LabelVersion || run.Definition.ScoringVersion != definition.ScoringVersion
                || run.Definition.BaselineSettings != definition.BaselineSettings))
            throw Conflict("second_half_reference_runs_incompatible", "Koşular tamamlanmış, aynı sabit sürüm ve ağırlıkla çalışmış ve istenen dönemin içinde olmalı.");
        var runIds = ids.ToArray();
        var rows = from game in db.SecondHalfMinutesRunGames.AsNoTracking()
                   where runIds.Contains(game.RunId)
                   from score in db.SecondHalfMinutesRunScores.AsNoTracking().Where(s => s.RunId == game.RunId && s.GameId == game.GameId)
                       .Where(s => !fullWindow || s.Revision == 1)
                       .OrderByDescending(s => s.Revision).Take(1).DefaultIfEmpty()
                   orderby game.GameDate, game.GameId
                   select new StoredGame(game.GameId, game.GameDate, game.Status, game.ErrorCode, game.PredictionJson,
                       (int?)score.Revision, score.TruthHash, score.ScoreJson);
        var games = new List<SecondHalfMinutesReferenceGame>();
        await foreach (var row in rows.AsAsyncEnumerable().WithCancellation(token))
            games.Add(Project(row, season, definition.BaselineSettings.B2FirstHalfWeight, sweep));
        if (games.Count != headers.Sum(run => run.TotalGames) || games.Select(g => g.GameId).Distinct().Count() != games.Count)
            throw Conflict("second_half_reference_duplicate_games", "Koşu maçları eksik veya birden fazla kez seçilmiş.");

        if (fullWindow)
        {
            var expected = await db.HistoricalCardSourceGames.AsNoTracking()
                .Where(g => g.SourceId == definition.SourceId && g.GameDate >= from && g.GameDate <= to)
                .OrderBy(g => g.GameDate).ThenBy(g => g.GameId).Select(g => new { g.GameId, g.GameDate }).ToArrayAsync(token);
            if (!games.Select(g => (g.GameId, g.GameDate)).SequenceEqual(expected.Select(g => (g.GameId, g.GameDate))))
                throw Conflict("second_half_reference_incomplete_window", "Koşular sabit maç kataloğunun seçilen dönemini tam olarak karşılamıyor.");
        }

        return new(headers.OrderBy(run => run.FromDate).ThenBy(run => run.RunId).Select(run => run.RunId).ToArray(), games,
            definition.BaselineSettings.B2FirstHalfWeight, headers.Min(run => run.CreatedAt), headers.Max(run => run.CompletedAt)!.Value);
    }

    private static SecondHalfMinutesReferenceGame Project(StoredGame row, SecondHalfMinutesReferenceSeason season, decimal weight, bool sweep)
    {
        if (row.PredictionJson is null || row.ScoreJson is null)
            return new(row.GameId, row.GameDate, row.Status, row.ErrorCode, null, row.Revision, row.TruthHash, null,
                null, null, null, [], row.PredictionJson is not null);
        var prediction = JsonSerializer.Deserialize<SecondHalfMinutesBaselinePrediction>(row.PredictionJson, Json)!;
        var actuals = JsonSerializer.Deserialize<SecondHalfMinutesBaselineEvaluation>(row.ScoreJson, Json)!.Actuals;
        var input = prediction.Capture.Input;
        if (input.GameId != row.GameId || input.GameDate != row.GameDate || input.DatasetId != season.DatasetId
            || input.ManifestHash != season.ManifestHash || actuals.GameId != row.GameId || actuals.GameDate != row.GameDate
            || actuals.DatasetId != season.DatasetId || actuals.ManifestHash != season.ManifestHash
            || prediction.Settings.B2FirstHalfWeight != weight)
            return new(row.GameId, row.GameDate, row.Status, "prediction_truth_mismatch", actuals.Status,
                row.Revision, row.TruthHash, null, null, null, null, [], true);

        var b0 = Players(prediction, "B0");
        var b1 = Players(prediction, "B1");
        var b2 = Players(prediction, "B2");
        var actual = actuals.Teams.SelectMany(team => team.Players.Where(p => p.IsCandidate == true)
            .Select(p => (Key: (team.TeamSeasonId, p.PlayerId), p.SecondsPlayed))).ToDictionary(p => p.Key, p => p.SecondsPlayed);
        var players = new List<SecondHalfMinutesReferencePlayer>();
        foreach (var team in input.Teams)
        {
            var candidates = team.Players.Where(p => p.IsCandidate).ToArray();
            var weights = sweep ? Sweep(team.TeamSeasonId, candidates, b0, b1) : null;
            foreach (var player in candidates)
            {
                var key = (team.TeamSeasonId, player.PlayerId);
                var first = b0.GetValueOrDefault(key);
                var history = b1.GetValueOrDefault(key);
                var blended = b2.GetValueOrDefault(key);
                players.Add(new(team.TeamSeasonId, player.PlayerId, player.Starter, player.Seconds, history?.HistoricalGames ?? 0,
                    actual.GetValueOrDefault(key), first?.PredictedSeconds, history?.PredictedSeconds, blended?.PredictedSeconds,
                    weights?.ToDictionary(item => item.Key, item => item.Value?.GetValueOrDefault(player.PlayerId)) ?? EmptySweep));
            }
        }
        var measured = actuals.Status == "valid" && actuals.Teams.Count == 2 && actuals.Teams.All(team =>
            team.OutsideCandidatePlayerCount.HasValue && team.OutsideCandidateSeconds.HasValue && team.Players.All(p => p.SecondsPlayed.HasValue));
        var reason = row.ErrorCode ?? actuals.ReasonCodes.FirstOrDefault();
        return new(row.GameId, row.GameDate, row.Status, reason, actuals.Status, row.Revision, row.TruthHash,
            prediction.Capture.InputHash, measured ? actuals.Teams.Sum(t => t.OutsideCandidatePlayerCount!.Value) : null,
            measured ? actuals.Teams.Sum(t => t.OutsideCandidateSeconds!.Value) : null,
            measured ? actuals.Teams.SelectMany(t => t.Players).Sum(p => p.SecondsPlayed!.Value) : null, players);
    }

    private static Dictionary<(long Team, long Player), SecondHalfMinutesBaselinePlayer> Players(
        SecondHalfMinutesBaselinePrediction prediction, string id) => prediction.Baselines.Single(b => b.Id == id).Teams
        .SelectMany(team => team.Players.Where(p => p.IsCandidate).Select(p => (Key: (team.TeamSeasonId, p.PlayerId), Player: p)))
        .ToDictionary(p => p.Key, p => p.Player);

    private static Dictionary<decimal, IReadOnlyDictionary<long, int>?> Sweep(long team,
        SecondHalfMinutesHalftimePlayer[] candidates, IReadOnlyDictionary<(long, long), SecondHalfMinutesBaselinePlayer> b0,
        IReadOnlyDictionary<(long, long), SecondHalfMinutesBaselinePlayer> b1) => Grid.ToDictionary(weight => weight, weight =>
        {
            var raw = new Dictionary<long, decimal>();
            foreach (var p in candidates)
            {
                var key = (team, p.PlayerId);
                if (!b0.TryGetValue(key, out var first) || !b1.TryGetValue(key, out var history)) return null;
                var seconds = SecondHalfMinutesBaselines.BlendSeconds(p.Seconds, first.RawSeconds, history.RawSeconds, history.Source, weight);
                if (seconds is null) return null;
                raw.Add(p.PlayerId, seconds.Value);
            }
            return SecondHalfMinutesAllocation.Allocate(raw);
        });

    private static SecondHalfMinutesReferenceRunReport RunReport(Cohort cohort, SecondHalfMinutesReferenceSeason season, DateOnly from, DateOnly to) =>
        new(cohort.RunIds.Length == 1 ? cohort.RunIds[0] : null, cohort.RunIds, season.EndYear, season.DatasetId, season.ManifestHash,
            cohort.Weight, CohortHash(cohort.Games), SecondHalfMinutesReferenceMetrics.Summarize(cohort.Games, from, to));

    private static string CohortHash(IEnumerable<SecondHalfMinutesReferenceGame> games) => CardStorageJson.Hash(games
        .OrderBy(g => g.GameDate).ThenBy(g => g.GameId).Select(g => new { g.GameId, g.GameDate, g.Status, g.ReasonCode,
            g.ScoreRevision, g.TruthHash, g.InputHash }));
    private static decimal FloorWithSlack(decimal rate) => Math.Max(0m, decimal.Floor(rate * 100m) - 1m) / 100m;
    private static HistoricalReadConflictException Conflict(string code, string message) => new(code, message);
    private sealed record StoredGame(long GameId, DateOnly GameDate, string Status, string? ErrorCode,
        string? PredictionJson, int? Revision, string? TruthHash, string? ScoreJson);
    private sealed record Cohort(Guid[] RunIds, List<SecondHalfMinutesReferenceGame> Games, decimal Weight,
        DateTimeOffset FirstCreatedAt, DateTimeOffset LastCompletedAt);
}
