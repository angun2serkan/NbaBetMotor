using System.Globalization;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Reviews;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Application.Scraping.Nba;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.Nba;

public sealed partial class NbaSourceImportService
{
    private readonly record struct DatasetKey(long Team, short Scope, string Dataset);
    private sealed record Comparison(IReadOnlyList<SourceDifference> Differences, HashSet<DatasetKey> WriteGroups, bool StructuralConflict);
    private static readonly string[] BasicFields = ["SecondsPlayed", "Fgm", "Fga", "Fg3m", "Fg3a", "Ftm", "Fta", "Orb", "Drb", "Trb", "Ast", "Stl", "Blk", "Tov", "Pf", "Pts"];

    private async Task ReconcileAsync(BoxScoreSourceImport item, ParsedNbaGame source, bool publishConflicts, CancellationToken ct)
    {
        var teams = await TeamIdsAsync(item, source, ct);
        var players = await PlayerIdsAsync(source, ct);
        var complete = teams.Count == 2 && players.Count == SourceTeams(source).Sum(x => x.Players.Count);
        if (teams.Count != 2)
        {
            if (publishConflicts) throw new SourceImportValidationException("Yayınlamadan önce tüm kimlikler açıkça eşleştirilmelidir.");
            item.Status = "pending_identity"; return;
        }
        // Validate the complete source before creating any canonical game.
        if (complete)
        {
            var provisional = new Game { GameId = 1, SeasonId = item.SeasonId };
            var provisionalBatch = NbaBatchBuilder.Build(source, provisional, item.SourceSnapshotId, teams, players);
            var snapshot = await db.SourceSnapshots.SingleAsync(x => x.SnapshotId == item.SourceSnapshotId, ct);
            GameImportValidator.Validate(new ScrapeRunContext(snapshot.RunId, item.SeasonId, source.SeasonEndYear,
                ScrapeRunModes.Manual, snapshot.ParserVersion, null, null, Provider: SourceProviders.Nba), provisionalBatch);
            var issues = ReviewRules.Find(provisionalBatch, true);
            if (issues.Count > 0)
            {
                if (publishConflicts) throw new SourceImportValidationException("Kaynak istatistikleri tutarlılık kontrollerini geçmedi.");
                item.Status = "conflict"; item.Reason = "NBA kaynak istatistikleri tutarlılık kontrolü gerektiriyor: " + string.Join(", ", issues.Select(x => x.Code).Distinct());
                return;
            }
        }
        var game = await FindGameAsync(item, source, teams, complete, ct);
        if (game is not null)
        {
            if (item.GameId is { } bound && bound != game.GameId) throw new SourceImportConflictException("Kaynak incelemesinin canonical maçı değiştirilemez.");
            item.GameId = game.GameId;
        }
        if (!complete)
        {
            if (publishConflicts) throw new SourceImportValidationException("Yayınlamadan önce tüm oyuncular açıkça eşleştirilmelidir.");
            item.Status = "pending_identity"; return;
        }
        if (game is null) throw new SourceImportConflictException("Canonical maç kimliği çözümlenemedi.");
        var batch = NbaBatchBuilder.Build(source, game, item.SourceSnapshotId, teams, players);
        var comparison = await CompareAsync(batch, ct);
        var approved = await HasApprovedReviewAsync(game.GameId, ct);
        var currentReview = await db.DataReviewCases.AnyAsync(x => x.GameId == game.GameId && x.IsCurrent, ct);
        if (publishConflicts && approved) throw new SourceImportConflictException("Onaylanmış manuel inceleme bulunan maçın verileri NBA kaynağıyla değiştirilemez.");
        if (comparison.StructuralConflict)
        {
            if (publishConflicts) throw new SourceImportConflictException("Bu yayın bilinen alanları veya türetilmiş istatistikleri geçersiz kılabilir; mevcut canonical veri korunuyor.");
            item.Status = "conflict"; item.Reason ??= comparison.Differences.Any(x => x.Field == "protectedSourceOrDerivedValues")
                ? "NBA yayını bilinen kaynak alanlarını silebilir veya mevcut Game Score/gelişmiş/periyot istatistiklerini geçersiz kılabilir; canonical veri korundu."
                : "NBA kaynağı ile mevcut maçın takım, katılım veya periyot yapısı uyuşmuyor."; return;
        }
        if (comparison.Differences.Count > 0 && !publishConflicts)
        {
            item.Status = "conflict"; item.Reason ??= "NBA kaynak değerleri mevcut canonical veriden farklı; açık yayın kararı bekleniyor."; return;
        }
        if (comparison.WriteGroups.Count == 0)
        {
            item.Status = "matched"; item.UpdatedAt = DateTimeOffset.UtcNow; return;
        }
        if (approved || currentReview)
        {
            item.Status = "conflict"; item.Reason ??= "Mevcut veri incelemesi korunuyor; NBA kaynak gözlemi canonical veriyi değiştirmedi."; return;
        }
        var selected = SelectGroups(batch, comparison.WriteGroups);
        // Some legacy SQL repositories clear the tracker. Flush pending identity/reason
        // inside this transaction, then restore tracking before recording the outcome.
        await db.SaveChangesAsync(ct);
        await writer.SaveAsync(selected, ct);
        if (db.Entry(item).State == EntityState.Detached) db.Attach(item);
        item.Status = "published"; item.PublishedAt = DateTimeOffset.UtcNow; item.UpdatedAt = item.PublishedAt.Value;
        await db.SaveChangesAsync(ct);
    }

    private async Task<Comparison> CompareAsync(GameImportBatch batch, CancellationToken ct)
    {
        var gameId = batch.Game.GameId;
        var differences = new List<SourceDifference>(); var groups = new HashSet<DatasetKey>(); var structural = false;
        var oldGame = await db.Games.SingleAsync(x => x.GameId == gameId, ct);
        if (oldGame.GameDate != batch.Game.GameDate || (oldGame.ScheduledStartAt is { } oldStart && oldStart != batch.Game.ScheduledStartAt)
            || (oldGame.OvertimeCount is { } overtime && overtime != batch.Game.OvertimeCount)
            || oldGame.GameType != GameTypes.RegularSeason || !oldGame.CountsTowardRegularSeason)
        {
            structural = true;
            differences.Add(new("game", 0, 0, null, "scheduleOrPeriods", $"{oldGame.GameDate}/{oldGame.ScheduledStartAt:o}/{oldGame.OvertimeCount}/{oldGame.GameType}",
                $"{batch.Game.GameDate}/{batch.Game.ScheduledStartAt:o}/{batch.Game.OvertimeCount}/{batch.Game.GameType}"));
        }
        var oldTeams = await db.GameTeams.Where(x => x.GameId == gameId).ToArrayAsync(ct);
        foreach (var team in batch.GameTeams)
        {
            var existing = oldTeams.SingleOrDefault(x => x.Side == team.Side);
            if (existing is null || existing.TeamSeasonId != team.TeamSeasonId)
            {
                structural = true; differences.Add(new("game_teams", 0, team.TeamSeasonId, null, "side", existing?.TeamSeasonId.ToString(), team.TeamSeasonId.ToString()));
            }
            else if (existing.ReportedScore is not null && existing.ReportedScore != team.ReportedScore)
            {
                differences.Add(new("game_teams", 0, team.TeamSeasonId, null, "reportedScore", Value(existing.ReportedScore), Value(team.ReportedScore)));
                groups.Add(new(team.TeamSeasonId, 0, BoxScoreDatasets.TeamBasic));
            }
        }
        var oldScopes = await db.GameScopes.Where(x => x.GameId == gameId).ToArrayAsync(ct);
        if (oldScopes.Any(x => !batch.GameScopes.Any(n => n.ScopeNo == x.ScopeNo)
            || (x.DurationSeconds is not null && batch.GameScopes.Any(n => n.ScopeNo == x.ScopeNo && n.DurationSeconds != x.DurationSeconds))))
        {
            structural = true; differences.Add(new("game_scopes", 0, 0, null, "periods", string.Join(",", oldScopes.Select(x => x.ScopeNo)), string.Join(",", batch.GameScopes.Select(x => x.ScopeNo))));
        }
        var oldPlayers = await db.GamePlayers.Where(x => x.GameId == gameId).ToDictionaryAsync(x => x.PlayerId, ct);
        foreach (var player in batch.GamePlayers)
        {
            if (!oldPlayers.TryGetValue(player.PlayerId, out var existing)) continue;
            if (existing.TeamSeasonId != player.TeamSeasonId || (existing.ParticipationStatus != ParticipationStatuses.Unknown
                && existing.ParticipationStatus != player.ParticipationStatus))
            {
                structural = true; differences.Add(new("game_players", 0, player.TeamSeasonId, player.PlayerId, "participation",
                    $"{existing.TeamSeasonId}:{existing.ParticipationStatus}", $"{player.TeamSeasonId}:{player.ParticipationStatus}"));
            }
            if (existing.IsStarter is not null && player.IsStarter is not null && existing.IsStarter != player.IsStarter)
            {
                differences.Add(new("game_players", 0, player.TeamSeasonId, player.PlayerId, "isStarter", Value(existing.IsStarter), Value(player.IsStarter)));
                groups.Add(new(player.TeamSeasonId, 0, BoxScoreDatasets.PlayerBasic));
            }
        }
        var oldTeamFacts = await db.TeamBoxScores.IgnoreQueryFilters().Where(x => x.GameId == gameId && x.ScopeNo == 0).ToDictionaryAsync(x => x.TeamSeasonId, ct);
        foreach (var incoming in batch.TeamBoxScores)
        {
            var key = new DatasetKey(incoming.TeamSeasonId, incoming.ScopeNo, BoxScoreDatasets.TeamBasic);
            if (!oldTeamFacts.TryGetValue(incoming.TeamSeasonId, out var existing)) groups.Add(key);
            else CompareValues(existing, incoming, key, null, BasicFields);
        }
        var oldFacts = await db.PlayerBoxScores.IgnoreQueryFilters().Where(x => x.GameId == gameId && x.ScopeNo == 0).ToArrayAsync(ct);
        foreach (var team in batch.GameTeams)
        {
            var key = new DatasetKey(team.TeamSeasonId, 0, BoxScoreDatasets.PlayerBasic);
            var previous = oldFacts.Where(x => x.TeamSeasonId == team.TeamSeasonId).ToDictionary(x => x.PlayerId);
            var incoming = batch.PlayerBoxScores.Where(x => x.TeamSeasonId == team.TeamSeasonId).ToArray();
            if (previous.Count == 0) groups.Add(key);
            else
            {
                foreach (var row in incoming)
                {
                    if (previous.TryGetValue(row.PlayerId, out var old)) CompareValues(old, row, key, row.PlayerId, [.. BasicFields, "PlusMinus"]);
                    else
                    {
                        differences.Add(new(BoxScoreDatasets.PlayerBasic, 0, team.TeamSeasonId, row.PlayerId, "row", null, "present")); groups.Add(key);
                    }
                }
                foreach (var extra in previous.Values.Where(x => !incoming.Any(n => n.PlayerId == x.PlayerId)))
                {
                    // Retained period rows and advanced facts may still reference this player.
                    structural = true; differences.Add(new(BoxScoreDatasets.PlayerBasic, 0, team.TeamSeasonId, extra.PlayerId, "row", "present", null));
                }
            }
        }
        var oldLines = await db.LineScores.Where(x => x.GameId == gameId).ToDictionaryAsync(x => (x.TeamSeasonId, x.ScopeNo), ct);
        foreach (var incoming in batch.LineScores)
        {
            var key = new DatasetKey(incoming.TeamSeasonId, incoming.ScopeNo, BoxScoreDatasets.LineScore);
            if (!oldLines.TryGetValue((incoming.TeamSeasonId, incoming.ScopeNo), out var existing)) groups.Add(key);
            else if (existing.Pts != incoming.Pts)
            {
                differences.Add(new(BoxScoreDatasets.LineScore, incoming.ScopeNo, incoming.TeamSeasonId, null, "pts", Value(existing.Pts), Value(incoming.Pts))); groups.Add(key);
            }
        }
        // A canonical fact row has one snapshot. Do not manufacture mixed-source provenance
        // or retain derived statistics after replacing the inputs they describe.
        var advancedTeams = await db.TeamBoxScoreAdvanced.IgnoreQueryFilters().Where(x => x.GameId == gameId && x.ScopeNo == 0)
            .Select(x => x.TeamSeasonId).ToArrayAsync(ct);
        var advancedPlayers = await db.PlayerBoxScoreAdvanced.IgnoreQueryFilters().Where(x => x.GameId == gameId && x.ScopeNo == 0)
            .Select(x => x.PlayerId).ToArrayAsync(ct);
        foreach (var row in batch.TeamBoxScores.Where(x => groups.Contains(new(x.TeamSeasonId, x.ScopeNo, BoxScoreDatasets.TeamBasic))))
            if (oldTeamFacts.TryGetValue(row.TeamSeasonId, out var old)
                && (WouldEraseKnown(old, row, BasicFields) || advancedTeams.Contains(row.TeamSeasonId)))
                Unsafe(BoxScoreDatasets.TeamBasic, row.TeamSeasonId, null);
        foreach (var row in batch.PlayerBoxScores.Where(x => groups.Contains(new(x.TeamSeasonId, x.ScopeNo, BoxScoreDatasets.PlayerBasic))))
        {
            var old = oldFacts.SingleOrDefault(x => x.PlayerId == row.PlayerId);
            if (old is not null && (WouldEraseKnown(old, row, [.. BasicFields, "PlusMinus"])
                || old.GameScore is not null || advancedPlayers.Contains(row.PlayerId)))
                Unsafe(BoxScoreDatasets.PlayerBasic, row.TeamSeasonId, row.PlayerId);
        }
        var selectedLines = batch.LineScores.Where(x => groups.Contains(new(x.TeamSeasonId, x.ScopeNo, BoxScoreDatasets.LineScore))).ToArray();
        if (selectedLines.Length > 0)
        {
            var periodFacts = await db.TeamBoxScores.IgnoreQueryFilters().Where(x => x.GameId == gameId && x.ScopeNo > 0).ToArrayAsync(ct);
            foreach (var line in selectedLines)
                if (periodFacts.Any(x => x.TeamSeasonId == line.TeamSeasonId && x.ScopeNo == line.ScopeNo && x.Pts is not null && x.Pts != line.Pts))
                    Unsafe(BoxScoreDatasets.LineScore, line.TeamSeasonId, null);
        }
        return new(differences, groups, structural);

        void Unsafe(string dataset, long team, long? player)
        {
            structural = true;
            differences.Add(new(dataset, 0, team, player, "protectedSourceOrDerivedValues", "known canonical values / derived statistics", "replacement would lose provenance or invalidate derived values"));
        }
        void CompareValues(object existing, object incoming, DatasetKey key, long? playerId, string[] fields)
        {
            foreach (var field in fields)
            {
                var property = incoming.GetType().GetProperty(field)!;
                var before = property.GetValue(existing); var after = property.GetValue(incoming);
                // Missing values are unknown. They neither equal zero nor authorize deleting known values.
                if (before is not null && after is not null && !Equals(before, after))
                {
                    differences.Add(new(key.Dataset, key.Scope, key.Team, playerId, char.ToLowerInvariant(field[0]) + field[1..], Value(before), Value(after)));
                    groups.Add(key);
                }
            }
        }
    }

    private static bool WouldEraseKnown(object existing, object incoming, string[] fields) => fields.Any(field =>
        incoming.GetType().GetProperty(field)!.GetValue(existing) is not null && incoming.GetType().GetProperty(field)!.GetValue(incoming) is null);

    private static string? Value(object? value) => value is IFormattable f ? f.ToString(null, CultureInfo.InvariantCulture) : value?.ToString();
    private static GameImportBatch SelectGroups(GameImportBatch batch, HashSet<DatasetKey> groups) => new()
    {
        Provider = batch.Provider, SourceGameId = batch.SourceGameId, Game = batch.Game, SourceSnapshotId = batch.SourceSnapshotId,
        GameTeams = batch.GameTeams, GameScopes = batch.GameScopes, GamePlayers = batch.GamePlayers,
        TeamBoxScores = batch.TeamBoxScores.Where(x => groups.Contains(new(x.TeamSeasonId, x.ScopeNo, BoxScoreDatasets.TeamBasic))).ToArray(),
        PlayerBoxScores = batch.PlayerBoxScores.Where(x => groups.Contains(new(x.TeamSeasonId, x.ScopeNo, BoxScoreDatasets.PlayerBasic))).ToArray(),
        LineScores = batch.LineScores.Where(x => groups.Contains(new(x.TeamSeasonId, x.ScopeNo, BoxScoreDatasets.LineScore))).ToArray(),
        Coverage = batch.Coverage.Where(x => x.State != BoxScoreCoverageStates.Available || groups.Contains(new(x.TeamSeasonId, x.ScopeNo, x.Dataset))).ToArray(),
        Warnings = batch.Warnings.Where(x => groups.Contains(new(x.TeamSeasonId, x.ScopeNo, x.Dataset))).ToArray()
    };
}
