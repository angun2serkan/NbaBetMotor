using System.Text.Json;
using NbaBetMotor.Application.Models;
using static NbaBetMotor.Infrastructure.H2MinutesSnapshots.H2SnapshotService;

namespace NbaBetMotor.Infrastructure.H2RoleAnalysis;

public sealed partial class R04Source
{
    private R04Game ParseGame(Entry row, string input, string target, string coverage)
    {
        using var inputDoc = JsonDocument.Parse(input);
        using var targetDoc = JsonDocument.Parse(target);
        using var coverageDoc = JsonDocument.Parse(coverage);
        var root = inputDoc.RootElement;
        var index = coverageDoc.RootElement;
        var rosterVersion = root.TryGetProperty("eligibleRosterVersion", out var version) ? version.GetString() : H2SnapshotReport.LegacyRoster;
        if (root.GetProperty("version").GetString() != "h2-snapshot-v1" || !MatchesGame(root, row)
            || rosterVersion != Report.EligibleRosterVersion)
            throw InvalidGame(row);

        var targets = targetDoc.RootElement.EnumerateArray().ToDictionary(t => t.GetProperty("playerId").GetInt64());
        var charts = root.GetProperty("depthCharts").Deserialize<R04SourceChart[]>(Json) ?? throw InvalidGame(row);
        var byTeam = charts.ToDictionary(c => c.TeamSeasonId);
        var players = new List<R04SourcePlayer>();
        foreach (var frozen in root.GetProperty("players").EnumerateArray())
        {
            var id = frozen.GetProperty("playerId").GetInt64();
            var team = frozen.GetProperty("teamSeasonId").GetInt64();
            var detail = frozen.GetProperty("input");
            var half = detail.GetProperty("halftime");
            var h1 = frozen.GetProperty("h1Seconds").Deserialize<int?>();
            if (!MatchesGame(detail, row) || half.GetProperty("gameId").GetInt64() != row.GameId
                || half.GetProperty("playerId").GetInt64() != id || half.GetProperty("teamSeasonId").GetInt64() != team
                || h1 != half.GetProperty("h1").GetProperty("secondsPlayed").Deserialize<int?>()
                || !targets.Remove(id, out var label) || label.GetProperty("gameId").GetInt64() != row.GameId
                || label.GetProperty("teamSeasonId").GetInt64() != team)
                throw InvalidGame(row);
            var h2 = label.GetProperty("h2Seconds").Deserialize<int?>();
            var q3 = label.GetProperty("q3Seconds").Deserialize<int?>();
            var q4 = label.GetProperty("q4Seconds").Deserialize<int?>();
            if (q3 + q4 != h2 || q3 is < 0 or > 720 || q4 is < 0 or > 720 || h1 is < 0 or > 1440)
                throw InvalidGame(row);
            var positions = detail.GetProperty("depthPositions").EnumerateArray().Select(p => new R04SourcePlacement(id,
                p.GetProperty("positionCode").GetString()!, p.GetProperty("rank").GetInt32())).ToArray();
            var chart = byTeam.GetValueOrDefault(team);
            if (!(chart?.Placements.Where(p => p.PlayerId == id) ?? []).SequenceEqual(positions))
                throw InvalidGame(row);
            players.Add(new(id, frozen.GetProperty("playerName").GetString()!, team,
                half.GetProperty("isStarter").Deserialize<bool?>(), h1, h2, ReadCard(detail.GetProperty("card"), row), positions));
        }
        var candidates = index.GetProperty("candidates").EnumerateArray()
            .Select(p => (Team: p.GetProperty("teamSeasonId").GetInt64(), Player: p.GetProperty("playerId").GetInt64())).ToArray();
        var unlisted = index.GetProperty("unlistedRoster").Deserialize<R04SourceRoster[]>(Json) ?? throw InvalidGame(row);
        if (targets.Count != 0 || players.Count != row.PlayerCount || players.Count(p => p.H2Seconds.HasValue) != row.ValidTargetCount
            || players.Count(p => p.H1Seconds == 0) != row.ZeroH1Count || !candidates.SequenceEqual(players.Select(p => (p.TeamSeasonId, p.PlayerId)))
            || unlisted.Any(u => candidates.Contains((u.TeamSeasonId, u.PlayerId)))) throw InvalidGame(row);
        return new(row.GameId, row.SeasonEndYear, row.GameDate, row.GameDate >= H2MinutesStudyProtocol.Current.ScoredFromDate, null,
            root.GetProperty("homeTeamSeasonId").Deserialize<long?>(), root.GetProperty("awayTeamSeasonId").Deserialize<long?>(),
            row.HomeTeam, row.AwayTeam, charts, players.ToArray(), unlisted);
    }

    private static bool MatchesGame(JsonElement e, Entry row) => e.GetProperty("gameId").GetInt64() == row.GameId
        && e.GetProperty("seasonEndYear").GetInt32() == row.SeasonEndYear && e.GetProperty("gameDate").Deserialize<DateOnly>() == row.GameDate;

    private static InvalidDataException InvalidGame(Entry row) => new($"R03 maç #{row.GameId} kaynak kimliği, oyuncu, süre veya kapsam doğrulaması başarısız.");

    private static R04SourceCard ReadCard(JsonElement card, Entry game)
    {
        var cutoff = card.GetProperty("asOfDateExclusive").Deserialize<DateOnly>();
        var windows = card.GetProperty("windows").EnumerateArray().Select(Window).ToArray();
        var prior = card.GetProperty("annual");
        var annual = prior.ValueKind == JsonValueKind.Null ? null : Window(prior);
        if (cutoff != game.GameDate || !windows.Select(w => w.Size).SequenceEqual(new[] { 0, 5, 10, 20 })
            || windows.Any(w => w.LatestObservedDate >= cutoff) || annual?.LatestObservedDate >= cutoff)
            throw InvalidGame(game);
        return new(card.GetProperty("source").GetString()!, cutoff, annual, windows);
    }

    private static R04SourceWindow Window(JsonElement w)
    {
        var h1 = w.GetProperty("h1");
        var h2 = w.GetProperty("h2");
        return new(w.GetProperty("size").GetInt32(), w.GetProperty("gamesObserved").GetInt32(), w.GetProperty("gamesPlayed").GetInt32(),
            w.GetProperty("latestObservedDate").Deserialize<DateOnly?>(), h1.GetProperty("secondsPerGame").Deserialize<decimal?>(),
            h1.GetProperty("validGames").GetInt32(), h1.GetProperty("missingGames").GetInt32(),
            h2.GetProperty("secondsPerGame").Deserialize<decimal?>(), h2.GetProperty("validGames").GetInt32(),
            h2.GetProperty("missingGames").GetInt32(), h1.GetProperty("weightedSecondsPerGame").Deserialize<decimal?>(),
            h2.GetProperty("weightedSecondsPerGame").Deserialize<decimal?>());
    }
}
