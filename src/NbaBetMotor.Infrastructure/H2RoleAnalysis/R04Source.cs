using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Infrastructure.DataAccess;
using static NbaBetMotor.Infrastructure.H2MinutesSnapshots.H2SnapshotService;

namespace NbaBetMotor.Infrastructure.H2RoleAnalysis;

/// <summary>Reads a completed R03 publication by ID. Ordered catalogue metadata fits in memory;
/// the larger input and target documents are validated and released a few games at a time.</summary>
public sealed partial class R04Source
{
    private sealed record Entry(long GameId, int SeasonEndYear, DateOnly GameDate, string? HomeTeam, string? AwayTeam,
        string? ExclusionReason, string? InputHash, string? TargetHash, int PlayerCount, int ValidTargetCount, int ZeroH1Count);

    private readonly NbaDbContext db;
    private readonly Entry[] catalogue;
    public H2SnapshotReport Report { get; }

    private R04Source(NbaDbContext db, H2SnapshotReport report, Entry[] catalogue)
    {
        this.db = db;
        Report = report;
        this.catalogue = catalogue;
    }

    public static async Task<R04Source> OpenAsync(NbaDbContext db, Guid sourceRunId, CancellationToken ct)
    {
        var run = await db.H2SnapshotRuns.AsNoTracking().SingleOrDefaultAsync(r => r.Id == sourceRunId, ct)
            ?? throw new KeyNotFoundException("Seçilen R03 yayını bulunamadı.");
        if (run.Status != "completed" || run.Scope != "four_seasons" || run.ReportJson is null)
            throw new H2MinutesStudyValidationException("R04 için dört sezonu kapsayan tamamlanmış bir R03 yayını seçin.");
        var report = JsonSerializer.Deserialize<H2SnapshotReport>(run.ReportJson, Json);
        if (report?.Id != run.Id || report.Scope != run.Scope || report.Seasons == null)
            throw new InvalidDataException("R03 rapor kimliği veya kapsamı eşleşmiyor.");

        var rows = await db.H2SnapshotGames.AsNoTracking().Where(g => g.RunId == sourceRunId)
            .OrderBy(g => g.SeasonEndYear).ThenBy(g => g.GameDate).ThenBy(g => g.GameId)
            .Select(g => new Entry(g.GameId, g.SeasonEndYear, g.GameDate, g.HomeTeam, g.AwayTeam, g.ExclusionReason,
                g.InputHash, g.TargetHash, g.PlayerCount, g.ValidTargetCount, g.ZeroH1Count)).ToArrayAsync(ct);
        var years = H2MinutesStudyProtocol.Current.SeasonEndYears;
        if (!report.Seasons.Select(r => r.SeasonEndYear).Order().SequenceEqual(years.Order())
            || rows.Length != run.TotalGames || run.ProcessedGames != run.TotalGames || rows.Any(r => !years.Contains(r.SeasonEndYear)))
            throw new InvalidDataException("Dört sezona ait R03 maç kataloğu eksik.");

        VerifyManifest(rows, report.InputHash, report.TargetHash);
        foreach (var season in report.Seasons)
        {
            var group = rows.Where(r => r.SeasonEndYear == season.SeasonEndYear).ToArray();
            VerifyManifest(group, season.InputHash, season.TargetHash);
            var scored = group.Where(r => r.ExclusionReason == null && r.GameDate >= H2MinutesStudyProtocol.Current.ScoredFromDate).ToArray();
            var history = group.Where(r => r.ExclusionReason == null && r.GameDate < H2MinutesStudyProtocol.Current.ScoredFromDate).ToArray();
            if (scored.Length != season.Games || history.Length != season.HistoryOnlyGames
                || group.Length - scored.Length - history.Length != season.ExcludedGames
                || history.Sum(r => r.PlayerCount) != season.HistoryOnlyPlayerGames || scored.Sum(r => r.PlayerCount) != season.PlayerGames
                || scored.Sum(r => r.ValidTargetCount) != season.ValidTargets || scored.Sum(r => r.ZeroH1Count) != season.ZeroH1
                || season.MissingTargets != season.PlayerGames - season.ValidTargets)
                throw new InvalidDataException("R03 sezon kapsamı maç kayıtlarıyla eşleşmiyor.");
        }
        return new(db, report, rows);
    }

    private static void VerifyManifest(Entry[] rows, string inputHash, string targetHash)
    {
        var ordered = rows.OrderBy(g => g.GameId).ToArray();
        var inputs = Hash(Encode(ordered.Select(g => new { g.GameId, g.ExclusionReason, hash = g.InputHash })));
        var targets = Hash(Encode(ordered.Select(g => new { g.GameId, g.ExclusionReason, hash = g.TargetHash })));
        if (inputs != inputHash || targets != targetHash)
            throw new InvalidDataException("R03 maç listesi, dışlamalar veya içerik sürümü raporla eşleşmiyor.");
    }

    public async IAsyncEnumerable<R04Game> ReadSeasonAsync(int seasonEndYear, [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (!H2MinutesStudyProtocol.Current.SeasonEndYears.Contains(seasonEndYear))
            throw new H2MinutesStudyValidationException("Seçilen sezon R03 kapsamı dışında.");
        var included = catalogue.Where(g => g.SeasonEndYear == seasonEndYear && g.ExclusionReason == null);
        foreach (var batch in included.Chunk(16))
        {
            ct.ThrowIfCancellationRequested();
            var ids = batch.Select(g => g.GameId).ToArray();
            var documents = await (from g in db.H2SnapshotGames.AsNoTracking()
                join input in db.H2SnapshotInputs on g.InputHash equals input.Hash
                join target in db.H2SnapshotTargets on g.TargetHash equals target.Hash
                where g.RunId == Report.Id && ids.Contains(g.GameId)
                select new { g.GameId, g.CoverageJson, Input = input.Payload, Target = target.Payload })
                .ToDictionaryAsync(r => r.GameId, ct);
            foreach (var game in batch)
            {
                ct.ThrowIfCancellationRequested();
                if (!documents.TryGetValue(game.GameId, out var doc) || game.InputHash != Hash(doc.Input) || game.TargetHash != Hash(doc.Target))
                    throw new InvalidDataException($"R03 maç #{game.GameId} için girdi veya hedef içeriği doğrulanamadı.");
                yield return ParseGame(game, doc.Input, doc.Target, doc.CoverageJson);
            }
        }
    }
}
