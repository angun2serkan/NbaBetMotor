using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

/// <summary>Deterministic canonical input, never fetched from a provider or written into the installed NBA database.</summary>
internal static class HistoricalWeeklyPilotFixture
{
    internal const int TargetSeason = 2024;
    internal static readonly DateOnly FirstCutoff = new(2024, 1, 1);
    internal static readonly DateOnly LastCutoff = new(2024, 1, 7);

    internal sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    }

    internal sealed record GameBinding(long GameId, DateOnly GameDate, IReadOnlyList<long> RosterPlayerIds, bool IsExcluded);

    internal sealed record Fixture(long PublicationId, long AnnualSnapshotId, long[] AnnualPlayerIds,
        long[] RegularPlayerIds, long Known, long Dormant, long MissingAnnual, long Newcomer, long Future,
        long[] ReviewIds, IReadOnlyList<GameBinding> Games, int CutoffCount = 7)
    {
        public int SeasonEndYear => TargetSeason;
        public DateOnly FromDate => FirstCutoff;
        public DateOnly ToDate => FirstCutoff.AddDays(CutoffCount - 1);
        public DateOnly FutureDate => Games.Max(game => game.GameDate);
        public DateOnly[] Cutoffs => Enumerable.Range(0, CutoffCount).Select(FirstCutoff.AddDays).ToArray();
        public ISeasonCardManifestBuilder SeasonManifest => new Manifest(this);
        public long[] TargetGameIds => Games.Select(game => game.GameId).ToArray();

        public CardInputReadRequest DailyRequest(DateOnly cutoff)
        {
            if (cutoff < FromDate || cutoff > ToDate) throw new ArgumentOutOfRangeException(nameof(cutoff));
            var prefix = Games.Where(game => game.GameDate < cutoff).ToArray();
            var games = prefix.Select(game => game.GameId).Order().ToArray();
            // Excluded observations do not erase their known roster identities.
            var players = AnnualPlayerIds.Concat(prefix.SelectMany(game => game.RosterPlayerIds)).Distinct().Order().ToArray();
            var evidence = JsonSerializer.Serialize(new
            {
                contractVersion = "historical-weekly-pilot-input-v1", reconstruction = "synthetic-prefix",
                seasonEndYear = TargetSeason, asOfDateExclusive = cutoff, referencePublicationId = PublicationId,
                sourceRegularGameBindings = Bindings(prefix), reviewPolicy = "exclude_pending_reviews_v1",
                playerUniversePolicy = "previous-annual-plus-strict-prefix-roster-v1"
            });
            return new("daily", TargetSeason, cutoff, players, games, false,
                "historical-weekly-pilot-daily-catalogue-v1:" + cutoff.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                true, players, "historical-weekly-pilot-prefix-universe-v1", evidence, "exclude_pending_reviews_v1");
        }
    }

    internal sealed class Manifest(Fixture fixture) : ISeasonCardManifestBuilder
    {
        public Task<SeasonCardManifestReport> BuildAsync(int seasonEndYear, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (seasonEndYear != TargetSeason) throw new ArgumentOutOfRangeException(nameof(seasonEndYear));
            var players = fixture.Games.SelectMany(game => game.RosterPlayerIds).Distinct().Order().ToArray();
            var games = fixture.Games.Select(game => game.GameId).Order().ToArray();
            var evidence = JsonSerializer.Serialize(new
            {
                contractVersion = "historical-weekly-pilot-input-v1", reconstruction = "synthetic-full-season-catalogue",
                sourceRegularGameBindings = Bindings(fixture.Games), reviewPolicy = "exclude_pending_reviews_v1"
            });
            var request = new CardInputReadRequest("annual", TargetSeason, null, players, games, true,
                "historical-weekly-pilot-season-catalogue-v1", true, players,
                "historical-weekly-pilot-season-universe-v1", evidence, "exclude_pending_reviews_v1");
            return Task.FromResult(new SeasonCardManifestReport(request, games.Length, players.Length,
                new(2024, 4, 15), 1, evidence));
        }

        public Task<SeasonCardManifestReport> BuildInCurrentTransactionAsync(int seasonEndYear,
            CancellationToken cancellationToken = default) => BuildAsync(seasonEndYear, cancellationToken);
    }

    private static object[] Bindings(IEnumerable<GameBinding> games) => games.Select(game => (object)new
    {
        gameId = game.GameId,
        gameDate = game.GameDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
    }).ToArray();

    internal static async Task<Fixture> SeedAsync(string connection, IServiceProvider provider, int cutoffCount = 7)
    {
        if (cutoffCount is not (7 or 31)) throw new ArgumentOutOfRangeException(nameof(cutoffCount));
        if (new NpgsqlConnectionStringBuilder(connection).Database?.StartsWith("nba_scrape_workflow_test_", StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Weekly pilot seeding requires a disposable workflow database.");
        long[] regular, annualPlayers; long dormant, newcomer, future, priorGame;
        var bindings = new List<GameBinding>(); var reviews = new List<long>();
        await using (var db = Context(connection))
        {
            var previous = new Season { StartYear = 2022, EndYear = 2023, Label = "Weekly pilot prior" };
            var target = new Season { StartYear = 2023, EndYear = 2024, Label = "Weekly pilot target" };
            var home = new Franchise { Name = "Weekly pilot home" };
            var away = new Franchise { Name = "Weekly pilot away" };
            var run = new ScrapeRun { Mode = "manual", ParserVersion = "weekly-pilot-synthetic-v1", Status = "succeeded" };
            var players = Enumerable.Range(0, 27).Select(index => new Player
            {
                FullName = $"Weekly pilot player {index:00}", BrefPlayerId = $"wpilot{index:00}"
            }).ToArray();
            db.AddRange(previous, target, home, away, run); db.AddRange(players); await db.SaveChangesAsync();
            var previousHome = new TeamSeason { SeasonId = previous.SeasonId, FranchiseId = home.FranchiseId, BrefCode = "WPH", Name = home.Name };
            var previousAway = new TeamSeason { SeasonId = previous.SeasonId, FranchiseId = away.FranchiseId, BrefCode = "WPA", Name = away.Name };
            var targetHome = new TeamSeason { SeasonId = target.SeasonId, FranchiseId = home.FranchiseId, BrefCode = "WPH", Name = home.Name };
            var targetAway = new TeamSeason { SeasonId = target.SeasonId, FranchiseId = away.FranchiseId, BrefCode = "WPA", Name = away.Name };
            var raw = new SourceSnapshot
            {
                RunId = run.RunId, ParserVersion = run.ParserVersion, HttpStatus = 200,
                Url = "https://example.invalid/weekly-pilot", BodySha256 = new('a', 64), RawHtmlPath = "synthetic-weekly-pilot-not-fetched.html"
            };
            db.AddRange(previousHome, previousAway, targetHome, targetAway, raw); await db.SaveChangesAsync();
            regular = players.Take(24).Select(player => player.PlayerId).ToArray();
            dormant = players[24].PlayerId; newcomer = players[25].PlayerId; future = players[26].PlayerId;
            annualPlayers = regular.Take(23).Append(dormant).Order().ToArray();
            priorGame = await AddGame(db, previous, previousHome, previousAway, raw, new(2023, 1, 15),
                players.Where(player => annualPlayers.Contains(player.PlayerId)).ToArray(), -1);
            var sentinelIndex = 40 + cutoffCount;
            for (var index = 0; index <= sentinelIndex; index++)
            {
                var date = index < 40 ? new DateOnly(2023, 11, 1).AddDays(index)
                    : index < sentinelIndex ? FirstCutoff.AddDays(index - 40) : FirstCutoff.AddDays(cutoffCount + 2);
                var roster = players.Take(24).Concat(index >= 42 ? [players[25]] : Array.Empty<Player>())
                    .Concat(index == sentinelIndex ? [players[26]] : Array.Empty<Player>()).ToArray();
                var game = await AddGame(db, target, targetHome, targetAway, raw, date, roster, index);
                var excluded = index is 10 or 42;
                if (excluded)
                {
                    var review = new DataReviewCase
                    {
                        GameId = game, SourceSnapshotId = raw.SnapshotId, SourceFingerprint = new('b', 64),
                        SourceJson = "{}", DraftJson = "[]", IssuesJson = "[]", KeepsApprovedData = true,
                        Version = 1, Status = "pending", IsCurrent = true, Reason = "Synthetic weekly pilot whole-game exclusion"
                    };
                    db.Add(review); await db.SaveChangesAsync(); reviews.Add(review.ReviewId);
                }
                bindings.Add(new(game, date, roster.Select(player => player.PlayerId).Order().ToArray(), excluded));
            }
        }

        await using var scope = provider.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ICardPersistenceStore>();
        var annualEvidence = JsonSerializer.Serialize(new
        {
            contractVersion = "historical-weekly-pilot-reference-v1",
            sourceRegularGameBindings = new[] { new { gameId = priorGame, gameDate = "2023-01-15" } }
        });
        var reference = await store.CaptureAsync(new("annual", 2023, null, annualPlayers, [priorGame], true,
            "historical-weekly-pilot-prior-catalogue-v1", true, annualPlayers,
            "historical-weekly-pilot-prior-universe-v1", annualEvidence));
        var generator = scope.ServiceProvider.GetService<ISeasonCardGenerationService>()
            ?? new SeasonCardGenerationService(store, scope.ServiceProvider.GetRequiredService<ISeasonCardGenerationLease>(),
                scope.ServiceProvider.GetService<TimeProvider>() ?? new Clock());
        var generated = await generator.GenerateAsync(new(reference.SnapshotId, "weekly-pilot-reference", Publish: true));
        if (generated.Run.Status != "succeeded" || generated.PublicationStatus != "published" || !generated.PublicationId.HasValue
            || generated.CalculatedPlayers != annualPlayers.Length)
            throw new InvalidOperationException("The weekly pilot's exact prior annual publication was not generated completely.");
        return new(generated.PublicationId.Value, reference.SnapshotId, annualPlayers, regular,
            regular[0], dormant, regular[23], newcomer, future, reviews.ToArray(), bindings.AsReadOnly(), cutoffCount);
    }

    private sealed record RosterValue(Player Player, TeamSeason Team, string Status, bool? Starter, int Ordinal);

    private static async Task<long> AddGame(NbaDbContext db, Season season, TeamSeason home, TeamSeason away,
        SourceSnapshot raw, DateOnly date, Player[] players, int sequence)
    {
        var game = new Game
        {
            SeasonId = season.SeasonId, GameDate = date, Status = "final", GameType = "regular_season",
            CountsTowardRegularSeason = true, OvertimeCount = 0
        };
        db.Add(game); await db.SaveChangesAsync();
        db.AddRange(new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = home.TeamSeasonId, Side = "home" },
            new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = away.TeamSeasonId, Side = "away" });
        for (short period = 0; period <= 4; period++)
            db.Add(new GameScope { GameId = game.GameId, ScopeNo = period, DurationSeconds = period == 0 ? 2880 : 720 });
        await db.SaveChangesAsync();
        var roster = players.Select((player, ordinal) =>
        {
            var status = ordinal == 1 && sequence >= 0 && sequence % 7 == 0 ? ParticipationStatuses.Dnp
                : ordinal == 2 && sequence >= 0 && sequence % 11 == 0 ? ParticipationStatuses.Unknown
                : ordinal == 3 && sequence >= 0 && sequence % 17 == 0 ? ParticipationStatuses.Inactive : ParticipationStatuses.Played;
            var team = ordinal == 0 && sequence >= 20 || ordinal is >= 12 and < 24 ? away : home;
            bool? starter = status != ParticipationStatuses.Played ? null : ordinal == 0 ? sequence >= 20 : ordinal % 12 < 5;
            return new RosterValue(player, team, status, starter, ordinal);
        }).ToArray();
        foreach (var row in roster)
            db.Add(new GamePlayer
            {
                GameId = game.GameId, PlayerId = row.Player.PlayerId, TeamSeasonId = row.Team.TeamSeasonId,
                ParticipationStatus = row.Status, IsStarter = row.Starter
            });
        foreach (var team in new[] { home, away })
        for (short period = 1; period <= 4; period++)
        foreach (var dataset in new[] { BoxScoreDatasets.PlayerBasic, BoxScoreDatasets.TeamBasic })
            db.Add(new BoxScoreCoverage
            {
                GameId = game.GameId, TeamSeasonId = team.TeamSeasonId, ScopeNo = period,
                Dataset = dataset, State = BoxScoreCoverageStates.Available, SourceSnapshotId = raw.SnapshotId
            });
        await db.SaveChangesAsync();
        var boxes = new List<PlayerBoxScore>();
        foreach (var row in roster)
        for (short period = 1; period <= 4; period++) boxes.Add(Period(game.GameId, raw.SnapshotId, row, sequence, period));
        db.AddRange(boxes);
        foreach (var team in new[] { home, away })
        for (short period = 1; period <= 4; period++)
        {
            var values = boxes.Where(box => box.TeamSeasonId == team.TeamSeasonId && box.ScopeNo == period).ToArray();
            db.Add(new TeamBoxScore
            {
                GameId = game.GameId, TeamSeasonId = team.TeamSeasonId, ScopeNo = period,
                SourceSnapshotId = raw.SnapshotId, SecondsPlayed = 3600,
                Fgm = values.Sum(box => box.Fgm ?? 0), Fga = values.Sum(box => box.Fga ?? 0),
                Fg3m = values.Sum(box => box.Fg3m ?? 0), Fg3a = values.Sum(box => box.Fg3a ?? 0),
                Ftm = values.Sum(box => box.Ftm ?? 0), Fta = values.Sum(box => box.Fta ?? 0),
                Orb = values.Sum(box => box.Orb ?? 0), Drb = values.Sum(box => box.Drb ?? 0), Trb = values.Sum(box => box.Trb ?? 0),
                Ast = values.Sum(box => box.Ast ?? 0), Stl = 0, Blk = values.Sum(box => box.Blk ?? 0),
                Tov = values.Sum(box => box.Tov ?? 0), Pf = values.Sum(box => box.Pf ?? 0), Pts = values.Sum(box => box.Pts ?? 0)
            });
        }
        await db.SaveChangesAsync(); return game.GameId;
    }

    private static PlayerBoxScore Period(long game, long source, RosterValue row, int sequence, short period)
    {
        var played = row.Status == ParticipationStatuses.Played;
        var ordinal = row.Ordinal;
        var zero = sequence >= 0 && sequence % 13 == 0 && ordinal % 4 == 0;
        var fga = 2 + Math.Abs(sequence + ordinal + period) % 3;
        var fg3a = Math.Abs(sequence + ordinal + period) % 2;
        var fg3m = !zero && fg3a > 0 && Math.Abs(sequence + ordinal) % 3 == 0 ? 1 : 0;
        var fg2m = zero ? 0 : Math.Min(fga - fg3a, 1 + (ordinal + period) % 2);
        var fta = Math.Abs(sequence + ordinal + period) % 3;
        var ftm = zero ? 0 : Math.Max(0, fta - 1);
        var seconds = ordinal == 0 ? sequence >= 20 ? 390 + period : 210 + period
            : 180 + Math.Abs(sequence * 7 + ordinal * 11 + period * 13) % 150;
        return new PlayerBoxScore
        {
            GameId = game, PlayerId = row.Player.PlayerId, TeamSeasonId = row.Team.TeamSeasonId, ScopeNo = period,
            SourceSnapshotId = source, ParticipatedInScope = row.Status == ParticipationStatuses.Unknown ? null : played,
            SecondsPlayed = played ? seconds : null, Fgm = played ? fg2m + fg3m : null, Fga = played ? fga : null,
            Fg3m = played ? fg3m : null, Fg3a = played ? fg3a : null, Ftm = played ? ftm : null, Fta = played ? fta : null,
            Orb = played ? ordinal % 2 : null, Drb = played ? 1 + ordinal % 2 : null, Trb = played ? 1 + 2 * (ordinal % 2) : null,
            Ast = played && !(ordinal == 4 && sequence >= 0 && sequence % 5 == 0) ? 1 + ordinal % 3 : null,
            Stl = played ? 0 : null, Blk = played ? ordinal % 2 : null, Tov = played ? ordinal % 3 : null,
            Pf = played ? ordinal % 4 : null, Pts = played ? 2 * (fg2m + fg3m) + fg3m + ftm : null
        };
    }

    private static NbaDbContext Context(string connection)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connection,
            postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "nba"));
        NbaDbContextOptions.AddDomainMappings(options); return new(options.Options);
    }
}
