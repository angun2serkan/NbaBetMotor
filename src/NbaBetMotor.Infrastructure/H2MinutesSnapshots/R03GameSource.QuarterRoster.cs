using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.H2MinutesSnapshots;

public static partial class R03GameSource
{
    private sealed record QuarterArchive(long GameId, long TeamId, string? TeamCode, short Scope, long SnapshotId, string? Path, string? Hash);
    private sealed record SourcePlayer(long GameId, long TeamId, long PlayerId, string? BrefId, string Name, bool? Starter);
    private sealed record QuarterListing(string BrefId, bool Eligible, bool DidNotAppear);

    private static Task<SourcePlayer[]> Roster(NbaDbContext db, long[] gameIds, CancellationToken ct) =>
        (from g in db.GamePlayers.AsNoTracking() join p in db.Players on g.PlayerId equals p.PlayerId
         where gameIds.Contains(g.GameId) orderby g.TeamSeasonId, g.PlayerId
         select new SourcePlayer(g.GameId, g.TeamSeasonId, g.PlayerId, p.BrefPlayerId, p.FullName, g.IsStarter)).ToArrayAsync(ct);

    // The canonical basic-stat importer omits every period for full-game DNPs. Use the archive
    // selected by the coverage record for this team and quarter, independent of final participation.
    private static async Task<ILookup<long, R03QuarterSource>> SupplementQuarterRows(NbaDbContext db, long[] gameIds, short first,
        SourcePlayer[] roster, Dictionary<(long GameId, long PlayerId, short ScopeNo), PlayerBoxScore> quarters, CancellationToken ct)
    {
        var archives = await (from c in db.BoxScoreCoverage.AsNoTracking()
            join s in db.SourceSnapshots on c.SourceSnapshotId equals s.SnapshotId
            join t in db.TeamSeasons on c.TeamSeasonId equals t.TeamSeasonId
            where gameIds.Contains(c.GameId) && c.Dataset == BoxScoreDatasets.PlayerBasic && c.State == BoxScoreCoverageStates.Available
                && (c.ScopeNo == first || c.ScopeNo == first + 1) && s.Provider == SourceProviders.BasketballReference
            orderby c.GameId, c.TeamSeasonId, c.ScopeNo
            select new QuarterArchive(c.GameId, c.TeamSeasonId, t.BrefCode, c.ScopeNo, s.SnapshotId, s.RawHtmlPath, s.BodySha256)).ToArrayAsync(ct);
        var proofs = new List<(long GameId, R03QuarterSource Proof)>();
        var observed = quarters.Values.ToLookup(q => (q.GameId,q.TeamSeasonId,q.ScopeNo));
        var pinned = archives.ToDictionary(a => (a.GameId,a.TeamId,a.Scope));
        var sourceIds = quarters.Values.Select(q => q.SourceSnapshotId).Distinct().ToArray();
        var archiveSources = await db.SourceSnapshots.AsNoTracking().Where(s => sourceIds.Contains(s.SnapshotId)
            && s.Provider == SourceProviders.BasketballReference && (s.BodySha256 != null || s.RawHtmlPath != null))
            .Select(s => s.SnapshotId).ToHashSetAsync(ct);
        foreach (var group in observed)
            if (group.Any(q => archiveSources.Contains(q.SourceSnapshotId)) && !pinned.ContainsKey(group.Key))
                throw new InvalidDataException($"R03 maç #{group.Key.GameId}, Q{group.Key.ScopeNo}. Arşivlenmiş istatistiğin çeyrek kapsam kaydı eksik.");
        var people = roster.Where(r => r.BrefId != null).ToDictionary(r => (r.GameId,r.TeamId,r.BrefId!));
        foreach (var file in archives.GroupBy(a => a.SnapshotId))
        {
            ct.ThrowIfCancellationRequested();
            var archive = file.First();
            if (string.IsNullOrWhiteSpace(archive.Path) || archive.Hash?.Length != 64 || !File.Exists(archive.Path))
                throw ArchiveError(archive, "Kaynak dosya veya SHA-256 bulunamadı.");
            var bytes = await File.ReadAllBytesAsync(archive.Path, ct);
            if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(archive.Hash, StringComparison.OrdinalIgnoreCase))
                throw ArchiveError(archive, "Kaynak dosyanın SHA-256 değeri uyuşmuyor.");
            var html = Encoding.UTF8.GetString(bytes);
            var wanted = file.ToDictionary(a => $"box-{a.TeamCode}-q{a.Scope}-basic", StringComparer.Ordinal);
            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match table in QuarterTableTag().Matches(html))
            {
                var tag = table.Groups[1].Value;
                if (!wanted.TryGetValue(tag, out var a)) continue;
                if (!found.Add(tag)) throw ArchiveError(a, "Tekrarlanan çeyrek tablosu.");
                var end = html.IndexOf("</table>", table.Index + table.Length, StringComparison.OrdinalIgnoreCase);
                if (end < 0) throw ArchiveError(a, "Çeyrek tablosu eksik.");
                var listings = ReadQuarterListing(html.Substring(table.Index + table.Length, end - table.Index - table.Length), a);
                var members = new List<long>();
                foreach (var listing in listings)
                {
                    if (!people.TryGetValue((a.GameId,a.TeamId,listing.BrefId), out var identity))
                        throw ArchiveError(a, $"Oyuncu eşleştirilemedi ({listing.BrefId}).");
                    var key = (a.GameId, identity.PlayerId, a.Scope);
                    if (!listing.Eligible)
                    {
                        if (quarters.ContainsKey(key)) throw ArchiveError(a, "Kadro dışı oyuncunun çeyrek verisi bulunuyor.");
                        continue;
                    }
                    members.Add(identity.PlayerId);
                    if (quarters.ContainsKey(key)) continue;
                    if (!listing.DidNotAppear) throw ArchiveError(a, "Süre içeren kaynak satırının normalleştirilmiş verisi eksik.");
                    quarters.Add(key, new() { GameId = a.GameId, PlayerId = identity.PlayerId, TeamSeasonId = a.TeamId,
                        ScopeNo = a.Scope, SourceSnapshotId = a.SnapshotId, ParticipatedInScope = false });
                }
                var hash = H2SnapshotService.Hash(H2SnapshotService.Encode(members.Order()));
                if (observed[(a.GameId,a.TeamId,a.Scope)].Any(q => !members.Contains(q.PlayerId) || q.SourceSnapshotId != a.SnapshotId))
                    throw ArchiveError(a, "Normalleştirilmiş oyuncu veya kaynak çeyrek listesiyle uyuşmuyor.");
                proofs.Add((a.GameId,new(a.TeamId,a.Scope,a.SnapshotId,tag,hash)));
            }
            if (found.Count != wanted.Count) throw ArchiveError(archive, "Kapsamda belirtilen çeyrek tablosu bulunamadı.");
        }
        return proofs.OrderBy(x => x.Proof.TeamSeasonId).ThenBy(x => x.Proof.ScopeNo).ToLookup(x => x.GameId,x => x.Proof);
    }

    private static InvalidDataException ArchiveError(QuarterArchive a, string detail) =>
        new($"R03 maç #{a.GameId}, Q{a.Scope}, kaynak #{a.SnapshotId}. {detail}");

    // Read only the selected quarter table, including tables inside BRef HTML comments. Active
    // bench rows can have single-quoted links and no data-append-csv attribute.
    [GeneratedRegex("<table\\b[^>]*?\\bid\\s*=\\s*['\\\"](box-[A-Z]{3}-q[1-4]-basic)['\\\"][^>]*>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex QuarterTableTag();
    [GeneratedRegex(@"<tr\b[^>]*>(.*?)</tr\s*>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TableRow();
    [GeneratedRegex("\\bhref\\s*=\\s*['\\\"]/players/[a-z]/([a-z0-9]+)\\.html['\\\"]", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PlayerLink();
    [GeneratedRegex("<td\\b[^>]*?\\bdata-stat\\s*=\\s*['\\\"]reason['\\\"][^>]*>(.*?)</td\\s*>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ReasonCell();

    private static List<QuarterListing> ReadQuarterListing(string table, QuarterArchive archive)
    {
        var rows = new List<QuarterListing>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match row in TableRow().Matches(table))
        {
            var value = row.Groups[1].Value;
            var link = PlayerLink().Match(value);
            if (!link.Success) continue;
            var id = link.Groups[1].Value;
            if (!seen.Add(id)) throw ArchiveError(archive, "Tekrarlanan oyuncu satırı.");
            var cell = ReasonCell().Match(value);
            if (!cell.Success) { rows.Add(new(id,true,false)); continue; }
            // A BRef non-appearance replaces all numeric columns with one reason cell. Reject a
            // mixed shape rather than interpreting a contradictory minute/stat value as zero.
            if (value.AsSpan(0, cell.Index).Contains("<td", StringComparison.OrdinalIgnoreCase)
                || value.AsSpan(cell.Index + cell.Length).Contains("<td", StringComparison.OrdinalIgnoreCase))
                throw ArchiveError(archive, "Oynamama satırında ek istatistik hücreleri var.");
            var reason = HtmlEntity.DeEntitize(cell.Groups[1].Value).Trim().ToLowerInvariant();
            var active = reason switch
            {
                "" or "did not play" => true,
                "did not dress" or "not with team" or "inactive" or "player suspended" => false,
                _ when reason.Contains("coach", StringComparison.Ordinal) => true,
                _ => throw ArchiveError(archive, $"Tanınmayan çeyrek kadro açıklaması ({reason}).")
            };
            rows.Add(new(id,active,true));
        }
        if (rows.Count == 0) throw ArchiveError(archive, "Çeyrek tablosunda oyuncu bulunamadı.");
        return rows;
    }
}
