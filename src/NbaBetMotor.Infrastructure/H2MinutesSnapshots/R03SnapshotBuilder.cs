using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;
using static NbaBetMotor.Infrastructure.H2MinutesSnapshots.H2SnapshotService;

namespace NbaBetMotor.Infrastructure.H2MinutesSnapshots;

public sealed class R03SnapshotBuilder(NbaDbContext db, IDepthChartLayoutService layouts, NpgsqlDataSource source, TimeProvider clock)
{
    private sealed record Position(string PositionCode, int Rank);
    private sealed record Placement(long PlayerId, string PositionCode, int Rank);
    private sealed record Chart(long TeamSeasonId, string? TeamName, long? SourceVersionId, long? BaseSourceVersionId,
        long? RevisionId, string Kind, Placement[] Placements);
    private sealed record Identity(long TeamSeasonId, long PlayerId);
    private sealed record Coverage(long? ReviewId, int? ReviewVersion, Identity[] Candidates, IReadOnlyList<R03UnlistedPlayer> UnlistedRoster);
    private sealed record FrozenPlayer(long PlayerId, string PlayerName, long TeamSeasonId, int? H1Seconds, string InputHash, JsonElement Input);

    // Keep the advisory lock on the processing connection so a failed session also rolls back its write transaction.
    public async Task<bool> ProcessNextAsync(CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await using var claim = new NpgsqlCommand("select pg_try_advisory_lock(186872682, 13)", connection);
        if (await claim.ExecuteScalarAsync(ct) is not true) return false;
        try
        {
            var run = await db.H2SnapshotRuns.Where(r => r.Status == "queued" || r.Status == "running")
                .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).FirstOrDefaultAsync(ct);
            if (run is null) return false;
            try
            {
                var active = await db.H2SnapshotRuns.Where(r => r.Id == run.Id && (r.Status == "queued" || r.Status == "running"))
                    .ExecuteUpdateAsync(set => set.SetProperty(r => r.Status, "running"), ct);
                if (active == 0) return true;
                await using var progress = await source.OpenConnectionAsync(ct);
                if (!await db.H2SnapshotGames.AnyAsync(g => g.RunId == run.Id, ct))
                    await FreezeInputs(run, progress, ct);
                await FreezeTargets(run, progress, ct);
            }
            catch (SnapshotCancelledException) { }
            catch (Exception exception) when (!ct.IsCancellationRequested)
            {
                // A user can retry with a new request; never publish a partially built manifest.
                var message = exception is InvalidDataException or H2MinutesStudyValidationException ? exception.Message
                    : $"Çalışma tamamlanamadı ({exception.GetType().Name}).";
                await db.H2SnapshotRuns.Where(r => r.Id == run.Id && r.Status == "running")
                    .ExecuteUpdateAsync(set => set.SetProperty(r => r.Status, "failed")
                        .SetProperty(r => r.CompletedAt, clock.GetUtcNow()).SetProperty(r => r.Error, message), ct);
                throw;
            }
            return true;
        }
        finally
        {
            if (connection.State == ConnectionState.Open)
            {
                await using var release = new NpgsqlCommand("select pg_advisory_unlock(186872682, 13)", connection);
                await release.ExecuteScalarAsync(CancellationToken.None);
            }
        }
    }

    private async Task FreezeInputs(H2SnapshotRun run, NpgsqlConnection progress, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var all = new List<R03Game>();
        foreach (var year in H2MinutesStudyProtocol.Current.SeasonEndYears)
            all.AddRange(await R03GameSource.ReadCatalogueAsync(db, year, ct));
        var exclusions = all.Where(g => g.ExclusionReason != null).Select(g => g.GameId).ToArray();
        var selected = all.Where(g => !run.GameId.HasValue || g.GameId == run.GameId).ToArray();
        if (selected.Length == 0) throw new InvalidDataException("Seçilen kapsamda maç bulunamadı.");
        int done = 0;
        await Progress(progress, run.Id, done, selected.Length, ct);
        foreach (var season in selected.GroupBy(g => g.SeasonEndYear))
        {
            var cards = await R03CardSource.LoadAsync(db, season.Key, exclusions, ct);
            var charts = await ReadCharts(season, ct);
            foreach (var batch in season.OrderBy(g => g.GameDate).ThenBy(g => g.GameId).GroupBy(g => g.GameDate).Chunk(8))
            {
                var members = batch.SelectMany(g => g).Where(g => g.ExclusionReason == null).Select(g => g.GameId).ToArray();
                var halftime = await R03GameSource.ReadInputsAsync(db, members, ct);
                foreach (var day in batch)
                {
                    var ids = day.Where(g => g.ExclusionReason == null).SelectMany(g => halftime[g.GameId].Players).Select(p => p.PlayerId).Distinct().ToArray();
                    var dayCards = await cards.ReadDayAsync(day.Key, ids, ct);
                    foreach (var game in day)
                    {
                        var row = new H2SnapshotGame { RunId = run.Id, GameId = game.GameId, GameDate = game.GameDate, SeasonEndYear = season.Key,
                            HomeTeam = game.HomeTeam, AwayTeam = game.AwayTeam, ExclusionReason = game.ExclusionReason };
                        if (game.ExclusionReason == null)
                            await FreezeGame(game, row, halftime[game.GameId], dayCards, charts, ct);
                        else row.CoverageJson = Encode(new Coverage(game.ReviewId, game.ReviewVersion, [], []));
                        db.H2SnapshotGames.Add(row);
                    }
                    await db.SaveChangesAsync(ct);
                    db.ChangeTracker.Clear();
                    done += day.Count();
                }
                await Progress(progress, run.Id, done, selected.Length, ct);
            }
        }
        await tx.CommitAsync(ct);
    }

    private async Task<Dictionary<long, Chart>> ReadCharts(IEnumerable<R03Game> games, CancellationToken ct)
    {
        var result = new Dictionary<long, Chart>();
        foreach (var id in games.SelectMany(g => new[] { g.HomeTeamSeasonId, g.AwayTeamSeasonId }).OfType<long>().Distinct().Order())
        {
            try
            {
                var chart = await layouts.GetAsync(id, ct);
                var places = chart.Cards.OrderBy(c => c.PositionCode, StringComparer.Ordinal).ThenBy(c => c.Order).ThenBy(c => c.PlayerId)
                    .Select(c => new Placement(c.PlayerId, c.PositionCode, c.Order)).ToArray();
                result[id] = new(id, chart.Team.TeamName, chart.CurrentSourceVersionId, chart.BaseSourceVersionId, chart.LayoutRevisionId, chart.Mode, places);
            }
            catch (KeyNotFoundException) { result[id] = new(id, null, null, null, null, "missing", []); }
        }
        return result;
    }

    private async Task FreezeGame(R03Game game, H2SnapshotGame row, R03HalftimeGame half,
        IReadOnlyDictionary<long, R03CardInput> cards, Dictionary<long, Chart> charts, CancellationToken ct)
    {
        var teams = new[] { game.HomeTeamSeasonId, game.AwayTeamSeasonId }.OfType<long>().Select(id => charts[id]).ToArray();
        var players = new List<FrozenPlayer>();
        foreach (var p in half.Players.OrderBy(p => p.TeamSeasonId).ThenBy(p => p.PlayerId))
        {
            var chart = teams.SingleOrDefault(t => t.TeamSeasonId == p.TeamSeasonId);
            var positions = chart?.Placements.Where(c => c.PlayerId == p.PlayerId).Select(c => new Position(c.PositionCode, c.Rank)).ToArray() ?? [];
            var input = JsonSerializer.SerializeToElement(new { game.GameId, game.GameDate, game.SeasonEndYear, halftime = p, card = cards[p.PlayerId],
                teamScore = half.TeamScores.SingleOrDefault(t => t.TeamSeasonId == p.TeamSeasonId), depthPositions = positions,
                depthSourceVersionId = chart?.SourceVersionId, depthRevisionId = chart?.RevisionId }, Json);
            players.Add(new(p.PlayerId, p.PlayerName, p.TeamSeasonId, p.H1.SecondsPlayed, Hash(input.GetRawText()), input));
        }
        var payload = Encode(new { version = "h2-snapshot-v1", eligibleRosterVersion = H2SnapshotReport.CurrentRoster,
            game.GameId, game.GameDate, game.SeasonEndYear, game.HomeTeamSeasonId,
            game.AwayTeamSeasonId, depthCharts = teams, teamScores = half.TeamScores, quarterSources = half.QuarterSources, players });
        var hash = Hash(payload);
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO ml.h2_snapshot_inputs(hash,payload) VALUES ({hash},{payload}) ON CONFLICT DO NOTHING", ct);
        row.InputHash = hash;
        row.PlayerCount = players.Count;
        row.ZeroH1Count = players.Count(p => p.H1Seconds == 0);
        row.CoverageJson = Encode(new Coverage(game.ReviewId, game.ReviewVersion, players.Select(p => new Identity(p.TeamSeasonId, p.PlayerId)).ToArray(), half.UnlistedRoster));
    }

    private async Task FreezeTargets(H2SnapshotRun run, NpgsqlConnection progress, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var games = await db.H2SnapshotGames.Where(g => g.RunId == run.Id).OrderBy(g => g.GameDate).ThenBy(g => g.GameId).ToArrayAsync(ct);
        var done = 0;
        foreach (var batch in games.Chunk(100))
        {
            var ids = batch.Where(g => g.InputHash != null).Select(g => g.GameId).ToArray();
            var targets = await R03GameSource.ReadTargetsAsync(db, ids, ct);
            foreach (var row in batch.Where(r => r.InputHash != null))
            {
                var coverage = JsonSerializer.Deserialize<Coverage>(row.CoverageJson, Json)!;
                var labels = coverage.Candidates.Select(p =>
                {
                    if (targets.TryGetValue((row.GameId, p.PlayerId), out var target) && target.TeamSeasonId == p.TeamSeasonId) return target;
                    return new R03Target(row.GameId, p.TeamSeasonId, p.PlayerId, null, null, null, null, ["missing_h2_seconds"]);
                }).ToArray();
                var payload = Encode(labels);
                var hash = Hash(payload);
                await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO ml.h2_snapshot_targets(hash,payload) VALUES ({hash},{payload}) ON CONFLICT DO NOTHING", ct);
                row.TargetHash = hash;
                row.ValidTargetCount = labels.Count(t => t.H2Seconds.HasValue);
                await db.H2SnapshotGames.Where(g => g.RunId == row.RunId && g.GameId == row.GameId)
                    .ExecuteUpdateAsync(s => s.SetProperty(g => g.TargetHash, hash).SetProperty(g => g.ValidTargetCount, row.ValidTargetCount), ct);
            }
            done += batch.Length;
            await Progress(progress, run.Id, done, games.Length, ct);
        }
        // A queued run can resume here after an upgrade. Record the roster version actually frozen by FreezeInputs.
        var sampleHash = games.FirstOrDefault(g => g.InputHash != null)?.InputHash;
        var rosterVersion = H2SnapshotReport.CurrentRoster;
        if (sampleHash != null)
        {
            var sample = await db.H2SnapshotInputs.Where(x => x.Hash == sampleHash).Select(x => x.Payload).SingleAsync(ct);
            using var document = JsonDocument.Parse(sample);
            rosterVersion = document.RootElement.TryGetProperty("eligibleRosterVersion", out var version)
                ? version.GetString() ?? H2SnapshotReport.LegacyRoster : H2SnapshotReport.LegacyRoster;
        }
        var report = Report(run, games, rosterVersion);
        // Commit labels before publishing; replay of this phase is idempotent after a process restart.
        await tx.CommitAsync(ct);
        var completed = await db.H2SnapshotRuns.Where(r => r.Id == run.Id && r.Status == "running").ExecuteUpdateAsync(s =>
            s.SetProperty(r => r.Status, "completed").SetProperty(r => r.ReportJson, Encode(report))
                .SetProperty(r => r.CompletedAt, clock.GetUtcNow()).SetProperty(r => r.ProcessedGames, games.Length), ct);
        if (completed == 0) throw new SnapshotCancelledException();
    }

    private static H2SnapshotReport Report(H2SnapshotRun run, H2SnapshotGame[] games, string rosterVersion)
    {
        static string Digest(IEnumerable<H2SnapshotGame> rows, bool labels) => Hash(Encode(rows.OrderBy(g => g.GameId)
            .Select(g => new { g.GameId, g.ExclusionReason, hash = labels ? g.TargetHash : g.InputHash })));
        var seasons = games.GroupBy(g => g.SeasonEndYear).OrderBy(g => g.Key).Select(group =>
        {
            var members = group.Where(g => g.ExclusionReason == null && g.GameDate >= H2MinutesStudyProtocol.Current.ScoredFromDate).ToArray();
            var history = group.Where(g => g.ExclusionReason == null && g.GameDate < H2MinutesStudyProtocol.Current.ScoredFromDate).ToArray();
            return new H2SnapshotSeason(group.Key, members.Length, group.Count(g => g.ExclusionReason != null), members.Sum(g => g.PlayerCount),
                members.Sum(g => g.ZeroH1Count), members.Sum(g => g.ValidTargetCount), members.Sum(g => g.PlayerCount - g.ValidTargetCount),
                history.Length, history.Sum(g => g.PlayerCount), Digest(group, false), Digest(group, true));
        }).ToArray();
        return new(run.Id, run.Title, run.CreatedAt, run.Scope, Digest(games, false), Digest(games, true), seasons,
            ["Kapsam tarihi 1 Ocak 2023. Önceki aynı sezon maçları eğitim geçmişinde yer alır.",
             "H1 adaylığı Q1 veya Q2 kadro satırından gelir. Arşivlenmiş çeyrek listelerindeki uygun yedeklerin o çeyrekteki 0:00 süresi korunur. Eksik süreler boş değer taşır.",
             "Gerçekleşen hedef normal sürede Q3+Q4 saniyesidir. Devre girdileri hedef okunmadan önce kalıcılaşır.",
             "Depth chart pozisyon ve öncelikleri düzenlenmiş sezon genelini temsil eder. Kullanılan kaynak ve düzen sürümleri maça sabitlenmiştir.",
             "4073 ve 4300 numaralı maçlar ile review gerektiren maçlar kapsamdan ve kart geçmişinden çıkarılır."])
            { EligibleRosterVersion = rosterVersion };
    }

    private static async Task Progress(NpgsqlConnection connection, Guid id, int done, int total, CancellationToken ct)
    {
        await using var update = new NpgsqlCommand("UPDATE ml.h2_snapshot_runs SET processed_games=$1,total_games=$2 WHERE id=$3 AND status='running'", connection);
        update.Parameters.Add(new NpgsqlParameter<int> { TypedValue = done });
        update.Parameters.Add(new NpgsqlParameter<int> { TypedValue = total });
        update.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        if (await update.ExecuteNonQueryAsync(ct) == 0) throw new SnapshotCancelledException();
    }

    private sealed class SnapshotCancelledException : Exception;
}
