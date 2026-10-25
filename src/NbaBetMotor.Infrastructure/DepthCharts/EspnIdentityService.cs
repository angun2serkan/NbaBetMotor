using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.DepthCharts;

/// <summary>ESPN identities are separate from NBA and BRef identities, even when their numeric values coincide.</summary>
public sealed class EspnIdentityService(NbaDbContext db) : IEspnIdentityService
{
    public async Task<EspnIdentityReport> InspectAsync(short seasonEndYear, EspnTeamIdentity team,
        IReadOnlyList<EspnPlayerIdentity> players, CancellationToken cancellationToken = default)
    {
        ValidateSource(seasonEndYear, team, players);
        var season = await RequireSeasonAsync(cancellationToken);
        return await InspectAsync(season.SeasonId, team, players, cancellationToken);
    }

    public async Task<EspnIdentityReport> BindAsync(short seasonEndYear, EspnTeamIdentity team,
        IReadOnlyList<EspnPlayerIdentity> players, EspnIdentityBindings bindings, CancellationToken cancellationToken = default)
    {
        ValidateSource(seasonEndYear, team, players);
        ArgumentNullException.ThrowIfNull(bindings);
        if (string.IsNullOrWhiteSpace(bindings.Reason) || bindings.Reason.Trim().Length is < 5 or > 2000)
            throw new EspnIdentityValidationException("ESPN kimlik doğrulaması için 5–2000 karakterlik bir açıklama gerekir.");
        if (bindings.Players is null || bindings.TeamSeasonId is <= 0
            || bindings.Players.Any(x => x is null || !players.Any(p => p.EspnAthleteId == x.EspnAthleteId))
            || bindings.Players.Select(x => x.EspnAthleteId).Distinct(StringComparer.Ordinal).Count() != bindings.Players.Count)
            throw new EspnIdentityValidationException("Yalnız kaynak chart'ta bulunan benzersiz oyuncu kimlikleri eşleştirilebilir.");

        var ownsTransaction = db.Database.CurrentTransaction is null;
        var originalTracked = db.ChangeTracker.Entries().Select(x => x.Entity).ToHashSet(ReferenceEqualityComparer.Instance);
        await using var transaction = ownsTransaction ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        var savepoint = ownsTransaction ? null : "espn_identity_" + Guid.NewGuid().ToString("N");
        if (savepoint is not null) await db.Database.CurrentTransaction!.CreateSavepointAsync(savepoint, cancellationToken);
        try
        {
            var season = await RequireSeasonAsync(cancellationToken);
            await LockAsync($"source-identity:espn:team:{season.SeasonId}:{team.EspnTeamId}", cancellationToken);
            var report = await InspectAsync(season.SeasonId, team, players, cancellationToken);
            var targetTeamId = bindings.TeamSeasonId ?? report.TeamSeasonId
                ?? throw new EspnIdentityValidationException("ESPN takımı mevcut 2026–27 sezon takımıyla açıkça eşleştirilmelidir.");
            if (report.TeamIsBound && report.TeamSeasonId != targetTeamId)
                throw new EspnIdentityConflictException("Doğrulanmış ESPN takım kimliği başka bir takıma bağlanamaz.");
            if (!report.TeamCandidates.Any(x => x.TeamSeasonId == targetTeamId))
                throw new EspnIdentityValidationException("Seçilen takımın sezonu, doğrulanmış kodu ve adı ESPN takımıyla eşleşmiyor.");
            await LockAsync($"source-identity:espn:canonical-team:{season.SeasonId}:{targetTeamId}", cancellationToken);
            if (!report.TeamIsBound)
            {
                if (await db.TeamSeasonExternalIds.AnyAsync(x => x.Provider == SourceProviders.Espn
                    && x.SeasonId == season.SeasonId && x.TeamSeasonId == targetTeamId, cancellationToken))
                    throw new EspnIdentityConflictException("Seçilen takımın farklı bir ESPN kimliği var.");
                db.Add(new TeamSeasonExternalId { Provider = SourceProviders.Espn, SeasonId = season.SeasonId,
                    ExternalId = team.EspnTeamId, TeamSeasonId = targetTeamId });
                await db.SaveChangesAsync(cancellationToken);
            }
            foreach (var binding in bindings.Players.OrderBy(x => x.EspnAthleteId, StringComparer.Ordinal))
            {
                if (binding.PlayerId is <= 0 || (binding.CreateNew == (binding.PlayerId is not null)))
                    throw new EspnIdentityValidationException("Oyuncu için mevcut canonical kimlik veya açık yeni oyuncu seçimi gerekir.");
                await LockAsync("source-identity:espn:player:" + binding.EspnAthleteId, cancellationToken);
                var source = players.Single(x => x.EspnAthleteId == binding.EspnAthleteId);
                var known = await db.PlayerExternalIds.SingleOrDefaultAsync(x => x.Provider == SourceProviders.Espn
                    && x.ExternalId == binding.EspnAthleteId, cancellationToken);
                if (known is not null)
                {
                    if (binding.CreateNew || binding.PlayerId != known.PlayerId)
                        throw new EspnIdentityConflictException("Doğrulanmış ESPN oyuncu kimliği başka bir oyuncuya bağlanamaz.");
                    continue;
                }
                Player player;
                if (binding.PlayerId is { } playerId)
                {
                    await LockAsync("source-identity:espn:canonical-player:" + playerId, cancellationToken);
                    player = await db.Players.SingleOrDefaultAsync(x => x.PlayerId == playerId, cancellationToken)
                        ?? throw new EspnIdentityValidationException("Seçilen canonical oyuncu bulunamadı.");
                    if (source.BirthDate is { } sourceBirth && player.BirthDate is { } canonicalBirth && sourceBirth != canonicalBirth)
                        throw new EspnIdentityConflictException("ESPN ve canonical oyuncunun doğum tarihleri eşleşmiyor.");
                    if (await db.PlayerExternalIds.AnyAsync(x => x.Provider == SourceProviders.Espn && x.PlayerId == playerId, cancellationToken))
                        throw new EspnIdentityConflictException("Seçilen oyuncunun farklı bir ESPN kimliği var.");
                }
                else
                {
                    // A canonical-name lock covers two different ESPN IDs trying to create the same person concurrently.
                    await LockAsync("source-identity:espn:new-name:" + NormalizeName(source.FullName), cancellationToken);
                    var canonicalPlayers = await db.Players.ToArrayAsync(cancellationToken);
                    if (canonicalPlayers.Any(x => SameName(x.FullName, source.FullName)))
                        throw new EspnIdentityConflictException("Bu isim için mevcut oyuncu adayları var. Yeni kayıt yerine canonical kimliği doğrulayın.");
                    player = new Player { FullName = source.FullName.Trim(), BirthDate = source.BirthDate };
                    db.Add(player); await db.SaveChangesAsync(cancellationToken);
                }
                db.Add(new PlayerExternalId { Provider = SourceProviders.Espn, ExternalId = binding.EspnAthleteId, PlayerId = player.PlayerId });
                await db.SaveChangesAsync(cancellationToken);
            }
            var result = await InspectAsync(season.SeasonId, team, players, cancellationToken);
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            else await db.Database.CurrentTransaction!.ReleaseSavepointAsync(savepoint!, cancellationToken);
            return result;
        }
        catch
        {
            if (transaction is not null) await transaction.RollbackAsync(CancellationToken.None);
            else await db.Database.CurrentTransaction!.RollbackToSavepointAsync(savepoint!, CancellationToken.None);
            foreach (var entry in db.ChangeTracker.Entries().ToArray())
                if (!originalTracked.Contains(entry.Entity)) entry.State = EntityState.Detached;
            throw;
        }
    }

    private async Task<EspnIdentityReport> InspectAsync(long seasonId, EspnTeamIdentity team,
        IReadOnlyList<EspnPlayerIdentity> players, CancellationToken ct)
    {
        var teamAlias = await db.TeamSeasonExternalIds.SingleOrDefaultAsync(x => x.Provider == SourceProviders.Espn
            && x.SeasonId == seasonId && x.ExternalId == team.EspnTeamId, ct);
        var teams = await db.TeamSeasons.Where(x => x.SeasonId == seasonId).ToArrayAsync(ct);
        var candidates = teams.Where(x => CanonicalTeamCode(x.BrefCode) == CanonicalTeamCode(team.Code)
            && CanonicalTeamName(x.Name) == CanonicalTeamName(team.Name))
            .Select(x => new EspnTeamCandidate(x.TeamSeasonId, x.Name, x.BrefCode)).ToArray();
        if (teamAlias is not null && !candidates.Any(x => x.TeamSeasonId == teamAlias.TeamSeasonId))
            throw new EspnIdentityConflictException("Doğrulanmış ESPN takım kimliğinin adı veya kodu kaynak takımla eşleşmiyor.");
        var sourceIds = players.Select(x => x.EspnAthleteId).ToArray();
        var aliases = await db.PlayerExternalIds.Where(x => x.Provider == SourceProviders.Espn && sourceIds.Contains(x.ExternalId))
            .ToDictionaryAsync(x => x.ExternalId, x => x.PlayerId, ct);
        var canonical = await db.Players.OrderBy(x => x.PlayerId).ToArrayAsync(ct);
        var results = players.Select(source => new EspnPlayerIdentityResolution(source.EspnAthleteId, source.FullName,
            aliases.TryGetValue(source.EspnAthleteId, out var id) ? id : null,
            canonical.Where(x => SameName(x.FullName, source.FullName))
                .Select(x => new EspnPlayerCandidate(x.PlayerId, x.FullName, x.BirthDate, x.BrefPlayerId)).ToArray())).ToArray();
        foreach (var source in players)
            if (source.BirthDate is { } sourceBirth && aliases.TryGetValue(source.EspnAthleteId, out var playerId)
                && canonical.Single(x => x.PlayerId == playerId).BirthDate is { } canonicalBirth && sourceBirth != canonicalBirth)
                throw new EspnIdentityConflictException("Doğrulanmış ESPN oyuncu kimliğinin doğum tarihi kaynakla eşleşmiyor.");
        return new(teamAlias?.TeamSeasonId ?? (candidates.Length == 1 ? candidates[0].TeamSeasonId : null),
            teamAlias is not null, candidates, results);
    }

    private async Task<Season> RequireSeasonAsync(CancellationToken ct) =>
        await db.Seasons.SingleOrDefaultAsync(x => x.EndYear == 2027 && x.StartYear == 2026, ct)
        ?? throw new EspnIdentityValidationException("2026–27 canonical sezonu bulunamadı.");

    private static void ValidateSource(short seasonEndYear, EspnTeamIdentity team, IReadOnlyList<EspnPlayerIdentity> players)
    {
        ArgumentNullException.ThrowIfNull(team); ArgumentNullException.ThrowIfNull(players);
        if (seasonEndYear != 2027) throw new EspnIdentityValidationException("ESPN depth chart yalnız 2026–27 sezonunda kullanılabilir.");
        if (!NumericId(team.EspnTeamId) || string.IsNullOrWhiteSpace(team.Code) || team.Code.Length > 8
            || string.IsNullOrWhiteSpace(team.Name) || team.Name.Length > 200 || players.Count > 25
            || players.Any(x => x is null || !NumericId(x.EspnAthleteId) || string.IsNullOrWhiteSpace(x.FullName) || x.FullName.Length > 200)
            || players.Select(x => x.EspnAthleteId).Distinct(StringComparer.Ordinal).Count() != players.Count)
            throw new EspnIdentityValidationException("ESPN takım ve benzersiz oyuncu kaynak kimlikleri geçerli olmalıdır.");
    }

    private static bool NumericId(string? value) => value is { Length: > 0 and <= 16 }
        && value[0] != '0' && value.All(x => x is >= '0' and <= '9');
    private static bool SameName(string left, string right) => NormalizeName(left) == NormalizeName(right);
    private static string NormalizeName(string value)
    {
        var words = new StringBuilder();
        foreach (var character in value.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(character)) words.Append(char.ToLowerInvariant(character));
            else if (char.IsWhiteSpace(character)) words.Append(' ');
        }
        var parts = words.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Count > 1 && parts[^1] is "jr" or "sr" or "ii" or "iii" or "iv") parts.RemoveAt(parts.Count - 1);
        return string.Concat(parts);
    }
    private static string CanonicalTeamName(string value) => NormalizeName(value) switch
    {
        "laclippers" => "losangelesclippers",
        var normalized => normalized
    };
    private static string? CanonicalTeamCode(string? value) => value?.Trim().ToUpperInvariant() switch
    {
        "BKN" or "BRK" => "BRK", "CHA" or "CHO" => "CHO", "PHX" or "PHO" => "PHO",
        "GS" or "GSW" => "GSW", "NO" or "NOP" => "NOP", "NY" or "NYK" => "NYK",
        "SA" or "SAS" => "SAS", "UTAH" or "UTA" => "UTA", "WSH" or "WAS" => "WAS", var normalized => normalized
    };
    private Task LockAsync(string value, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({value}, 0))", ct);
}
