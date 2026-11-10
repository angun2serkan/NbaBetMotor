using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.Models;

internal sealed class SecondHalfMinutesReplay(NbaDbContext db, ISecondHalfMinutesHalftimeReader halftime,
    ISecondHalfMinutesActualsReader actuals) : ISecondHalfMinutesReplay
{
    internal const string InputVersion = "halftime-input-v1";
    private const string PredictorVersion = "copy-h1-seconds-v1";

    public async Task<SecondHalfMinutesReplayResult> RunAsync(long gameId, long datasetId, string expectedManifestHash,
        CancellationToken cancellationToken)
    {
        var prediction = await CaptureAsync(gameId, datasetId, expectedManifestHash, cancellationToken);
        var observed = await actuals.ReadForReplayAsync(prediction.Input, cancellationToken);
        return new(prediction, observed, Score(prediction.Players, observed));
    }

    public async Task<SecondHalfMinutesReplayPrediction> CaptureAsync(long gameId, long datasetId, string expectedManifestHash,
        CancellationToken cancellationToken)
    {
        var input = Freeze(await halftime.ReadAsync(gameId, datasetId, expectedManifestHash, cancellationToken));
        var evidence = await db.Games.AsNoTracking().Where(g => g.GameId == input.GameId && g.GameDate == input.GameDate)
            .Select(g => new
            {
                g.ScheduledStartAt,
                ObservedAt = (from tracked in db.HalftimeGames.AsNoTracking()
                    join observation in db.HalftimeObservations.AsNoTracking() on tracked.NbaGameId equals observation.NbaGameId
                    where tracked.GameId == g.GameId && observation.StatisticsJson != null
                    orderby observation.ObservedAtUtc
                    select (DateTimeOffset?)observation.ObservedAtUtc).FirstOrDefault()
            }).TagWith("SecondHalfMinutes/replayBoundaries").SingleOrDefaultAsync(cancellationToken)
            ?? throw new HistoricalReadConflictException("historical_game_date_mismatch", "Maç tarihi sabit devre girdisiyle eşleşmiyor.");

        // The archive can prove the period boundary, not the event's wall-clock time.
        var boundaries = new SecondHalfMinutesReplayBoundaries(input.GameDate, evidence.ScheduledStartAt?.ToUniversalTime(),
            ActualStartAtUtc: null, PregameCutoff: "source_day_start", HalftimeCutoffPeriod: 2, Q2EndedAtUtc: null,
            NativeHalftimeObservedAtUtc: evidence.ObservedAt?.ToUniversalTime());
        var predictions = input.Teams.SelectMany(team => team.Players.Where(p => p.IsCandidate)
            .Select(p => new SecondHalfMinutesReplayPlayerPrediction(team.TeamSeasonId, p.PlayerId, p.Seconds)))
            .ToImmutableArray();
        return new("historical_reconstruction", InputVersion, Hash(input), PredictorVersion, boundaries, input, predictions);
    }

    private static SecondHalfMinutesHalftimeInput Freeze(SecondHalfMinutesHalftimeInput input) => input with
    {
        Warnings = input.Warnings.Order(StringComparer.Ordinal).ToImmutableArray(),
        Teams = input.Teams.OrderBy(t => t.Side, StringComparer.Ordinal).Select(team => team with
        {
            Quarters = team.Quarters.OrderBy(q => q.Quarter).ToImmutableArray(),
            Players = team.Players.OrderBy(p => p.PlayerId).Select(player => player with
            {
                Card = player.Card is { } card ? card with
                {
                    Windows = card.Windows.OrderBy(w => w.WindowSize).ToImmutableArray()
                } : null
            }).ToImmutableArray()
        }).ToImmutableArray()
    };

    private static string Hash(SecondHalfMinutesHalftimeInput input)
    {
        // Display names and evidence timestamps can be corrected without changing the model features.
        var features = new
        {
            InputVersion, input.GameId, input.GameDate, input.SeasonEndYear, input.DatasetId, input.ManifestHash,
            input.ReferencePublicationId, input.ProfileVersion, input.AwayScore, input.HomeScore, input.ScoreDifference,
            input.Warnings,
            Teams = input.Teams.Select(team => new
            {
                team.TeamSeasonId, team.Side, team.Quarters,
                Players = team.Players.Select(p => new
                {
                    p.PlayerId, p.IsCandidate, p.RosterSource, p.Availability, p.Played, p.Seconds, p.Points,
                    p.Fouls, p.Starter, p.Card
                })
            })
        };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(features))).ToLowerInvariant();
    }

    internal static SecondHalfMinutesReplayScore Score(IReadOnlyList<SecondHalfMinutesReplayPlayerPrediction> predictions,
        SecondHalfMinutesActuals observed)
    {
        var truth = observed.Teams.SelectMany(team => team.Players.Select(p => (team.TeamSeasonId, p.PlayerId, p.SecondsPlayed)))
            .ToDictionary(p => (p.TeamSeasonId, p.PlayerId), p => p.SecondsPlayed);
        var players = predictions.Select(p =>
        {
            var actual = truth.GetValueOrDefault((p.TeamSeasonId, p.PlayerId));
            int? error = p.PredictedSeconds is { } prediction && actual is { } seconds ? Math.Abs(prediction - seconds) : null;
            return new SecondHalfMinutesReplayPlayerScore(p.TeamSeasonId, p.PlayerId, p.PredictedSeconds, actual, error);
        }).ToArray();
        var scored = players.Count(p => p.AbsoluteErrorSeconds.HasValue);
        var complete = observed.Status == "valid" && scored > 0 && scored == players.Length;
        return new(complete ? "scored" : scored > 0 ? "partial" : "unscored", scored,
            complete ? players.Average(p => (decimal?)p.AbsoluteErrorSeconds) : null, players);
    }
}
