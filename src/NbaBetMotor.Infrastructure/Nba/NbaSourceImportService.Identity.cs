using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Scraping.Nba;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.Nba;

public sealed partial class NbaSourceImportService
{
    private async Task<Dictionary<string, long>> TeamIdsAsync(BoxScoreSourceImport item, ParsedNbaGame source, CancellationToken ct)
    {
        var ids = SourceTeams(source).Select(x => x.SourceTeamId).ToArray();
        return await db.TeamSeasonExternalIds.Where(x => x.Provider == SourceProviders.Nba && x.SeasonId == item.SeasonId && ids.Contains(x.ExternalId))
            .ToDictionaryAsync(x => x.ExternalId, x => x.TeamSeasonId, ct);
    }
    private async Task<Dictionary<string, long>> PlayerIdsAsync(ParsedNbaGame source, CancellationToken ct)
    {
        var ids = SourceTeams(source).SelectMany(x => x.Players).Select(x => x.SourcePlayerId).ToArray();
        return await db.PlayerExternalIds.Where(x => x.Provider == SourceProviders.Nba && ids.Contains(x.ExternalId))
            .ToDictionaryAsync(x => x.ExternalId, x => x.PlayerId, ct);
    }

    private async Task ApplyMappingsAsync(BoxScoreSourceImport item, ParsedNbaGame source, ResolveSourceImportRequest request, CancellationToken ct)
    {
        var sourceTeams = SourceTeams(source).ToDictionary(x => x.SourceTeamId);
        var sourcePlayers = SourceTeams(source).SelectMany(x => x.Players).ToDictionary(x => x.SourcePlayerId);
        if (request.Teams.Any(x => x is null || !sourceTeams.ContainsKey(x.SourceTeamId))
            || request.Teams.Select(x => x.SourceTeamId).Distinct().Count() != request.Teams.Count
            || request.Players.Any(x => x is null || !sourcePlayers.ContainsKey(x.SourcePlayerId))
            || request.Players.Select(x => x.SourcePlayerId).Distinct().Count() != request.Players.Count)
            throw new SourceImportValidationException("Eşleştirmeler yalnız bu kaynakta bulunan benzersiz kimlikleri içerebilir.");
        foreach (var choice in request.Teams.OrderBy(x => x.SourceTeamId, StringComparer.Ordinal))
        {
            if ((choice.TeamSeasonId is > 0) == (choice.FranchiseId is > 0)
                || choice.TeamSeasonId is <= 0 || choice.FranchiseId is <= 0)
                throw new SourceImportValidationException("Takım için mevcut sezon takımı veya franchise seçilmelidir.");
            await LockAsync($"source-identity:nba:team:{item.SeasonId}:{choice.SourceTeamId}", ct);
            var known = await db.TeamSeasonExternalIds.SingleOrDefaultAsync(x => x.Provider == SourceProviders.Nba
                && x.SeasonId == item.SeasonId && x.ExternalId == choice.SourceTeamId, ct);
            TeamSeason team;
            if (choice.TeamSeasonId is { } teamId)
                team = await db.TeamSeasons.SingleOrDefaultAsync(x => x.TeamSeasonId == teamId && x.SeasonId == item.SeasonId, ct)
                    ?? throw new SourceImportValidationException("Seçilen takım kaynak sezonuna ait değil.");
            else
            {
                var franchise = await db.Franchises.SingleOrDefaultAsync(x => x.FranchiseId == choice.FranchiseId, ct)
                    ?? throw new SourceImportValidationException("Seçilen franchise bulunamadı.");
                // The canonical season/franchise unique constraint prevents a second season team.
                await LockAsync($"canonical-team:{item.SeasonId}:{franchise.FranchiseId}", ct);
                team = await db.TeamSeasons.SingleOrDefaultAsync(x => x.SeasonId == item.SeasonId && x.FranchiseId == franchise.FranchiseId, ct)
                    ?? new TeamSeason { SeasonId = item.SeasonId, FranchiseId = franchise.FranchiseId,
                        Name = TeamName(sourceTeams[choice.SourceTeamId]), City = sourceTeams[choice.SourceTeamId].City };
                if (team.TeamSeasonId == 0) { db.Add(team); await db.SaveChangesAsync(ct); }
            }
            if (known is not null && known.TeamSeasonId != team.TeamSeasonId)
                throw new SourceImportConflictException("Doğrulanmış NBA takım kimliği başka bir takıma yeniden bağlanamaz.");
            if (known is null)
            {
                if (await db.TeamSeasonExternalIds.AnyAsync(x => x.Provider == SourceProviders.Nba && x.SeasonId == item.SeasonId
                    && x.TeamSeasonId == team.TeamSeasonId && x.ExternalId != choice.SourceTeamId, ct))
                    throw new SourceImportConflictException("Seçilen sezon takımının farklı bir NBA kimliği var.");
                db.Add(new TeamSeasonExternalId { Provider = SourceProviders.Nba, SeasonId = item.SeasonId,
                    ExternalId = choice.SourceTeamId, TeamSeasonId = team.TeamSeasonId });
                await db.SaveChangesAsync(ct);
            }
        }
        foreach (var choice in request.Players.OrderBy(x => x.SourcePlayerId, StringComparer.Ordinal))
        {
            if (choice.PlayerId is <= 0 || (choice.CreateNew && choice.PlayerId is not null))
                throw new SourceImportValidationException("Oyuncu için mevcut kimlik veya açık yeni oyuncu seçimi gerekir.");
            await LockAsync("source-identity:nba:player:" + choice.SourcePlayerId, ct);
            var known = await db.PlayerExternalIds.SingleOrDefaultAsync(x => x.Provider == SourceProviders.Nba && x.ExternalId == choice.SourcePlayerId, ct);
            Player player;
            if (known is not null)
            {
                if (choice.CreateNew || (choice.PlayerId is { } selected && selected != known.PlayerId))
                    throw new SourceImportConflictException("Doğrulanmış NBA oyuncu kimliği başka bir oyuncuya yeniden bağlanamaz.");
                player = await db.Players.AsTracking().SingleAsync(x => x.PlayerId == known.PlayerId, ct);
            }
            else if (choice.PlayerId is { } playerId)
                player = await db.Players.AsTracking().SingleOrDefaultAsync(x => x.PlayerId == playerId, ct)
                    ?? throw new SourceImportValidationException("Seçilen oyuncu bulunamadı.");
            else if (choice.CreateNew)
            {
                player = new Player { FullName = sourcePlayers[choice.SourcePlayerId].FullName };
                db.Add(player); await db.SaveChangesAsync(ct);
            }
            else throw new SourceImportValidationException("Çözümlenmemiş oyuncu için açık eşleştirme veya yeni oyuncu seçimi gerekir.");
            if (known is null)
            {
                if (await db.PlayerExternalIds.AnyAsync(x => x.Provider == SourceProviders.Nba && x.PlayerId == player.PlayerId, ct))
                    throw new SourceImportConflictException("Seçilen oyuncunun farklı bir NBA kimliği var.");
                db.Add(new PlayerExternalId { Provider = SourceProviders.Nba, ExternalId = choice.SourcePlayerId, PlayerId = player.PlayerId });
            }
            if (!string.IsNullOrWhiteSpace(choice.BrefPlayerId))
                await AttachBrefAliasAsync(player, choice.BrefPlayerId.Trim(), ct);
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task AttachBrefAliasAsync(Player player, string alias, CancellationToken ct)
    {
        if (!Regex.IsMatch(alias, "\\A[a-z][a-z0-9]{1,31}\\z", RegexOptions.CultureInvariant))
            throw new SourceImportValidationException("Basketball Reference oyuncu kimliği geçersiz.");
        if (player.BrefPlayerId is not null && player.BrefPlayerId != alias)
            throw new SourceImportConflictException("Oyuncunun mevcut Basketball Reference kimliği değiştirilemez.");
        await LockAsync("source-identity:basketball_reference:player:" + alias, ct);
        var known = await db.PlayerExternalIds.SingleOrDefaultAsync(x => x.Provider == SourceProviders.BasketballReference && x.ExternalId == alias, ct);
        if ((known is not null && known.PlayerId != player.PlayerId)
            || await db.Players.AnyAsync(x => x.BrefPlayerId == alias && x.PlayerId != player.PlayerId, ct))
            throw new SourceImportConflictException("Basketball Reference kimliği başka bir oyuncuya bağlı.");
        player.BrefPlayerId = alias;
        // The database trigger atomically maintains the BRef alias when this legacy field is attached.
    }

    private async Task<Game?> FindGameAsync(BoxScoreSourceImport item, ParsedNbaGame source,
        IReadOnlyDictionary<string, long> teams, bool create, CancellationToken ct)
    {
        var away = teams[source.AwayTeam.SourceTeamId]; var home = teams[source.HomeTeam.SourceTeamId];
        if (away == home) throw new SourceImportValidationException("Ev sahibi ve deplasman takımı aynı olamaz.");
        var key = FormattableString.Invariant($"canonical-game:{item.SeasonId}:{away}:{home}:{source.GameDate:yyyy-MM-dd}");
        await LockAsync(key, ct);
        var alias = await db.GameExternalIds.SingleOrDefaultAsync(x => x.Provider == SourceProviders.Nba && x.ExternalId == source.SourceGameId, ct);
        Game? game;
        if (alias is not null)
        {
            game = await db.Games.SingleAsync(x => x.GameId == alias.GameId, ct);
            if (game.SeasonId != item.SeasonId)
                throw new SourceImportConflictException("NBA maç kimliği başka bir sezona bağlı.");
        }
        else
        {
            var matches = await db.Games.Where(x => x.SeasonId == item.SeasonId && x.GameDate == source.GameDate
                && (x.ScheduledStartAt == null || x.ScheduledStartAt == source.ScheduledStartAt)
                && db.GameTeams.Any(t => t.GameId == x.GameId && t.Side == GameSides.Away && t.TeamSeasonId == away)
                && db.GameTeams.Any(t => t.GameId == x.GameId && t.Side == GameSides.Home && t.TeamSeasonId == home))
                .OrderBy(x => x.GameId).Take(2).ToArrayAsync(ct);
            if (matches.Length > 1) throw new SourceImportConflictException("Birden fazla canonical maç adayı bulundu; otomatik bağlama yapılamaz.");
            game = matches.SingleOrDefault();
            if (game is null && await db.Games.AnyAsync(x => x.SeasonId == item.SeasonId && x.GameDate == source.GameDate
                && db.GameTeams.Any(t => t.GameId == x.GameId && t.Side == GameSides.Away && t.TeamSeasonId == away)
                && db.GameTeams.Any(t => t.GameId == x.GameId && t.Side == GameSides.Home && t.TeamSeasonId == home), ct))
                throw new SourceImportConflictException("Aynı gün ve takımlar için mevcut maçın başlama saati farklı. Yeni canonical maç oluşturulmadı.");
            if (game is null && create)
            {
                game = new Game { SeasonId = item.SeasonId, GameDate = source.GameDate, ScheduledStartAt = source.ScheduledStartAt,
                    Status = GameStatuses.Final, GameType = GameTypes.RegularSeason, CountsTowardRegularSeason = true,
                    OvertimeCount = source.OvertimeCount, Attendance = source.Attendance, ElapsedSeconds = source.ElapsedSeconds,
                    NeutralSite = source.NeutralSite };
                db.Add(game); await db.SaveChangesAsync(ct);
                db.AddRange(new GameTeam { GameId = game.GameId, SeasonId = game.SeasonId, TeamSeasonId = away, Side = GameSides.Away },
                    new GameTeam { GameId = game.GameId, SeasonId = game.SeasonId, TeamSeasonId = home, Side = GameSides.Home });
                await db.SaveChangesAsync(ct);
            }
            if (game is not null)
            {
                if (await db.GameExternalIds.AnyAsync(x => x.Provider == SourceProviders.Nba && x.GameId == game.GameId, ct))
                    throw new SourceImportConflictException("Canonical maçın farklı bir NBA kimliği var.");
                db.Add(new GameExternalId { Provider = SourceProviders.Nba, ExternalId = source.SourceGameId, GameId = game.GameId });
                await db.SaveChangesAsync(ct);
            }
        }
        if (game is not null)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({game.GameId});", ct);
            // Re-read after the same lock used by the Basketball Reference writer.
            game = await db.Games.SingleAsync(x => x.GameId == game.GameId, ct);
        }
        return game;
    }
}
