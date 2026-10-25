using System.Security.Cryptography;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping.Nba;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.Nba;

/// <summary>Retains source evidence before explicit identity resolution and controlled canonical publication.</summary>
public sealed partial class NbaSourceImportService(NbaDbContext db, IGameImportWriter writer) : INbaSourceImportService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] States = ["pending_identity", "conflict", "published", "matched"];

    public async Task<SourceImportSummary> CaptureAsync(ParsedNbaGame source, long snapshotId, long runId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ValidateSource(source);
        var id = await TransactionAsync(async ct =>
        {
            await LockAsync("nba-source-game:" + source.SourceGameId, ct);
            var snapshot = await db.SourceSnapshots.SingleOrDefaultAsync(x => x.SnapshotId == snapshotId, ct)
                ?? throw new SourceImportValidationException("Kaynak snapshot bulunamadı.");
            var run = await db.ScrapeRuns.SingleOrDefaultAsync(x => x.RunId == runId, ct)
                ?? throw new SourceImportValidationException("Kaynak çalışma bulunamadı.");
            if (snapshot.RunId != runId || snapshot.Provider != SourceProviders.Nba || run.Provider != SourceProviders.Nba
                || run.JobType != ScrapeJobTypes.BoxScores || run.Status != ScrapeRunStatuses.Running || snapshot.HttpStatus != 200
                || string.IsNullOrWhiteSpace(snapshot.BodySha256) || string.IsNullOrWhiteSpace(snapshot.RawHtmlPath)
                || !string.IsNullOrWhiteSpace(snapshot.ErrorText) || snapshot.ParserVersion != "nba-next-game-v1" || snapshot.ParserVersion != run.ParserVersion
                || NbaSourceAddress.GameId(NbaSourceAddress.Parse(snapshot.Url)) != source.SourceGameId
                || (run.SeasonEndYear is { } year && year != source.SeasonEndYear))
                throw new SourceImportValidationException("NBA kaynağı, snapshot ve çalışma bilgileri eşleşmiyor.");
            var prior = await db.BoxScoreSourceImports.SingleOrDefaultAsync(x => x.Provider == SourceProviders.Nba && x.SourceSnapshotId == snapshotId, ct);
            if (prior is not null)
            {
                if (prior.ExternalGameId != source.SourceGameId || prior.ContentHash != Hash(source))
                    throw new SourceImportConflictException("Aynı snapshot farklı kaynak verisiyle yeniden kullanılamaz.");
                return prior.ImportId;
            }
            await LockAsync("nba-season:" + source.SeasonEndYear, ct);
            var season = await db.Seasons.SingleOrDefaultAsync(x => x.EndYear == source.SeasonEndYear, ct);
            if (season is null)
            {
                season = new Season { StartYear = checked((short)(source.SeasonEndYear - 1)), EndYear = source.SeasonEndYear,
                    Label = $"{source.SeasonEndYear - 1}-{source.SeasonEndYear % 100:00}" };
                db.Add(season); await db.SaveChangesAsync(ct);
            }
            var item = new BoxScoreSourceImport
            {
                Provider = SourceProviders.Nba, ExternalGameId = source.SourceGameId, SeasonId = season.SeasonId,
                SourceSnapshotId = snapshotId, ParsedNbaGameJson = JsonSerializer.Serialize(source, Json), ContentHash = Hash(source)
            };
            db.Add(item); await db.SaveChangesAsync(ct);
            try { await ReconcileAsync(item, source, false, ct); }
            catch (SourceImportConflictException exception)
            {
                item.Status = "conflict"; item.Reason = exception.Message;
            }
            return item.ImportId;
        }, cancellationToken);
        return (await GetAsync(id, cancellationToken))!.Summary;
    }

    public async Task<SourceImportPage> ListAsync(SourceImportFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.Page < 1 || filter.PageSize is < 1 or > 100 || (long)(filter.Page - 1) * filter.PageSize > int.MaxValue)
            throw new SourceImportValidationException("Sayfa en az 1, sayfa boyutu 1–100 olmalıdır.");
        if (!string.IsNullOrEmpty(filter.Status) && filter.Status != "all" && !States.Contains(filter.Status))
            throw new SourceImportValidationException("Geçersiz kaynak içe aktarım durumu.");
        var query = db.BoxScoreSourceImports.AsNoTracking().Where(x => x.Provider == SourceProviders.Nba);
        if (!string.IsNullOrEmpty(filter.Status) && filter.Status != "all") query = query.Where(x => x.Status == filter.Status);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(x => x.ImportId).Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize).ToArrayAsync(cancellationToken);
        var ids = rows.Select(x => x.SourceSnapshotId).ToArray();
        var snapshots = await db.SourceSnapshots.Where(x => ids.Contains(x.SnapshotId)).ToDictionaryAsync(x => x.SnapshotId, cancellationToken);
        return new(rows.Select(x => Summary(x, Read(x), snapshots[x.SourceSnapshotId])).ToArray(), total, filter.Page, filter.PageSize);
    }

    public async Task<IReadOnlyList<SourceImportSummary>> GetByGameAsync(long gameId, CancellationToken cancellationToken = default)
    {
        var rows = await db.BoxScoreSourceImports.Where(x => x.GameId == gameId && x.Provider == SourceProviders.Nba)
            .OrderByDescending(x => x.ImportId).ToArrayAsync(cancellationToken);
        var ids = rows.Select(x => x.SourceSnapshotId).ToArray();
        var snapshots = await db.SourceSnapshots.Where(x => ids.Contains(x.SnapshotId)).ToDictionaryAsync(x => x.SnapshotId, cancellationToken);
        return rows.Select(x => Summary(x, Read(x), snapshots[x.SourceSnapshotId])).ToArray();
    }

    public async Task<SourceImportDetail?> GetAsync(long importId, CancellationToken cancellationToken = default)
    {
        var item = await db.BoxScoreSourceImports.SingleOrDefaultAsync(x => x.ImportId == importId, cancellationToken);
        if (item is null) return null;
        var source = Read(item);
        var snapshot = await db.SourceSnapshots.SingleAsync(x => x.SnapshotId == item.SourceSnapshotId, cancellationToken);
        var teamMaps = await TeamIdsAsync(item, source, cancellationToken);
        var playerMaps = await PlayerIdsAsync(source, cancellationToken);
        var teams = await db.TeamSeasons.Where(x => x.SeasonId == item.SeasonId).OrderBy(x => x.Name).ThenBy(x => x.TeamSeasonId).ToArrayAsync(cancellationToken);
        var sourcePlayers = SourceTeams(source).SelectMany(x => x.Players).ToArray();
        var candidatePlayers = await db.Players.OrderBy(x => x.PlayerId)
            .Select(x => new { x.PlayerId, x.FullName, x.BrefPlayerId }).ToArrayAsync(cancellationToken);
        var franchises = await db.Franchises.OrderBy(x => x.Name).ThenBy(x => x.FranchiseId)
            .Select(x => new SourceIdentityChoice(x.FranchiseId, x.Name, null)).ToArrayAsync(cancellationToken);
        IReadOnlyList<SourceDifference> differences = [];
        if (item.GameId is { } gameId && teamMaps.Count == 2 && playerMaps.Count == sourcePlayers.Length)
        {
            var game = await db.Games.SingleAsync(x => x.GameId == gameId, cancellationToken);
            var batch = NbaBatchBuilder.Build(source, game, snapshot.SnapshotId, teamMaps, playerMaps);
            differences = (await CompareAsync(batch, cancellationToken)).Differences;
        }
        var approved = item.GameId is { } id && await HasApprovedReviewAsync(id, cancellationToken);
        return new(Summary(item, source, snapshot), source,
            sourcePlayers.Select(p => new SourcePlayerResolution(p.SourcePlayerId, p.FullName,
                playerMaps.TryGetValue(p.SourcePlayerId, out var mapped) ? mapped : null,
                candidatePlayers.Where(x => NameKey(x.FullName) == NameKey(p.FullName) || (playerMaps.TryGetValue(p.SourcePlayerId, out var mappedId) && x.PlayerId == mappedId))
                    .Select(x => new SourceIdentityChoice(x.PlayerId, x.FullName, x.BrefPlayerId)).ToArray())).ToArray(),
            SourceTeams(source).Select(t => new SourceTeamResolution(t.SourceTeamId, TeamName(t),
                teamMaps.TryGetValue(t.SourceTeamId, out var mapped) ? mapped : null,
                teams.Select(x => new SourceIdentityChoice(x.TeamSeasonId, x.Name, x.BrefCode)).ToArray())).ToArray(),
            franchises, differences, approved);
    }

    public async Task<SourceImportDetail> ResolveAsync(long importId, ResolveSourceImportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Players is null || request.Teams is null || string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 2000)
            throw new SourceImportValidationException("Eşleştirme seçimleri ve en fazla 2000 karakterlik gerekçe gereklidir.");
        await TransactionAsync(async ct =>
        {
            var key = await db.BoxScoreSourceImports.Where(x => x.ImportId == importId).Select(x => x.ExternalGameId).SingleOrDefaultAsync(ct)
                ?? throw new KeyNotFoundException("Kaynak içe aktarım bulunamadı.");
            await LockAsync("nba-source-game:" + key, ct);
            var item = await db.BoxScoreSourceImports.AsTracking().SingleAsync(x => x.ImportId == importId, ct);
            if (item.Version != request.Version) throw new SourceImportConflictException("Kaynak incelemesi değişti. Sayfayı yenileyin.");
            var source = Read(item);
            await ApplyMappingsAsync(item, source, request, ct);
            item.Reason = request.Reason.Trim();
            if (item.Status is not ("published" or "matched")) await ReconcileAsync(item, source, request.PublishConflicts, ct);
            else if (request.PublishConflicts) throw new SourceImportValidationException("Yayınlanmış kaynakta yeniden yayınlama istenemez.");
            item.Version++; item.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return item.ImportId;
        }, cancellationToken);
        return (await GetAsync(importId, cancellationToken))!;
    }

    private async Task<T> TransactionAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var result = await operation(ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (DbUpdateConcurrencyException) { throw new SourceImportConflictException("Kaynak incelemesi başka bir işlemde değişti."); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" })
        { throw new SourceImportConflictException("Kaynak kimliği başka bir canonical kayda zaten bağlı."); }
        finally { db.ChangeTracker.Clear(); }
    }

    private Task LockAsync(string key, CancellationToken ct) => db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0));", ct);
    private Task<bool> HasApprovedReviewAsync(long gameId, CancellationToken ct) => db.DataReviewCases.AnyAsync(x => x.GameId == gameId && (x.Status == "approved" || x.KeepsApprovedData), ct);
    private static ParsedNbaGame Read(BoxScoreSourceImport item) => JsonSerializer.Deserialize<ParsedNbaGame>(item.ParsedNbaGameJson, Json)
        ?? throw new InvalidDataException("Kaynak kanıtı okunamadı.");
    private static ParsedNbaTeam[] SourceTeams(ParsedNbaGame source) => [source.AwayTeam, source.HomeTeam];
    private static string NameKey(string value)
    {
        var noSuffix = System.Text.RegularExpressions.Regex.Replace(value.Trim(), @"(?:\s+(?:jr|sr|ii|iii|iv))\.?$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return string.Concat(noSuffix.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c)))
            .Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }
    private static string TeamName(ParsedNbaTeam team) => string.Join(" ", new[] { team.City, team.Name }.Where(x => !string.IsNullOrWhiteSpace(x)));
    private static string Hash(ParsedNbaGame source)
    {
        ParsedNbaTeam Sort(ParsedNbaTeam team) => team with { Players = team.Players.OrderBy(x => x.SourcePlayerId, StringComparer.Ordinal).ToArray(), Periods = team.Periods.OrderBy(x => x.Period).ToArray() };
        var normalized = source with { AwayTeam = Sort(source.AwayTeam), HomeTeam = Sort(source.HomeTeam),
            Warnings = source.Warnings.OrderBy(x => x.SourceTeamId).ThenBy(x => x.SourcePlayerId).ThenBy(x => x.Statistic).ToArray() };
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(normalized, Json)))).ToLowerInvariant();
    }
    private static SourceImportSummary Summary(BoxScoreSourceImport item, ParsedNbaGame source, SourceSnapshot snapshot) =>
        new(item.ImportId, item.Provider, item.ExternalGameId, item.GameId, source.SeasonEndYear, source.GameDate,
            TeamName(source.AwayTeam), TeamName(source.HomeTeam), source.AwayTeam.Score, source.HomeTeam.Score,
            item.Status, item.Version, snapshot.Url, snapshot.FetchedAt, item.Reason);
    private static void ValidateSource(ParsedNbaGame source)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(source.SourceGameId ?? "", "\\A002[0-9]{7}\\z") || source.SeasonEndYear < 1947
            || source.GameType != GameTypes.RegularSeason || source.OvertimeCount is < 0 or > 20)
            throw new SourceImportValidationException("Geçerli bir NBA normal sezon maçı gereklidir.");
        var teams = SourceTeams(source);
        if (teams.Any(x => x is null || string.IsNullOrWhiteSpace(x.SourceTeamId)) || teams.Select(x => x.SourceTeamId).Distinct().Count() != 2)
            throw new SourceImportValidationException("NBA takım kimlikleri geçersiz.");
        var players = teams.SelectMany(x => x.Players).ToArray();
        if (players.Length == 0 || players.Any(x => string.IsNullOrWhiteSpace(x.SourcePlayerId) || string.IsNullOrWhiteSpace(x.FullName))
            || players.Select(x => x.SourcePlayerId).Distinct().Count() != players.Length)
            throw new SourceImportValidationException("NBA oyuncu kimlikleri eksik veya tekrarlı.");
    }
}
