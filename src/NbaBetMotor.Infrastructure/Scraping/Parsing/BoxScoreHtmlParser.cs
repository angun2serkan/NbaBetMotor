using System.Globalization;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.Scraping.Parsing;

/// <summary>Reads source box-score tables without deriving unavailable statistics.</summary>
public sealed class BoxScoreHtmlParser : IBoxScoreHtmlParser
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
    private static readonly Regex PlayerPath = new(@"\A/players/[a-z]/(?<id>[a-z0-9]+)\.html\z", RegexOptions.CultureInvariant);
    private static readonly Regex TeamPath = new(@"\A/teams/(?<id>[A-Z]{3})/(?<year>[0-9]{4})\.html\z", RegexOptions.CultureInvariant);
    private static readonly Regex TableId = new(@"\Abox-(?<team>[A-Z]{3})-(?<scope>game|q[1-4]|ot[1-9][0-9]*)-(?<dataset>basic|advanced)\z", RegexOptions.CultureInvariant);
    private static readonly string[] BasicFields = ["fg", "fga", "fg3", "fg3a", "ft", "fta", "orb", "drb", "trb", "ast", "stl", "blk", "tov", "pf", "pts"];

    public string ClassifyGame(string html)
    {
        var document = HtmlSourceDocument.Load(html);
        return Classify(document);
    }

    public IReadOnlyList<Player> GetPlayers(string html)
    {
        var document = HtmlSourceDocument.Load(html);
        var players = new Dictionary<string, Player>(StringComparer.Ordinal);
        foreach (var table in Tables(document).Where(table =>
                     TableId.Match(table.Id) is { Success: true } match && match.Groups["scope"].Value == "game" && match.Groups["dataset"].Value == "basic"))
        {
            foreach (var row in Rows(table))
            {
                var identity = ReadPlayer(row);
                if (identity is null) continue;
                if (players.TryGetValue(identity.BrefPlayerId, out var previous) && previous.FullName != identity.FullName)
                    throw Invalid("A player ID has conflicting source names.");
                players[identity.BrefPlayerId] = identity;
            }
        }
        foreach (var inactive in ReadInactive(document))
        {
            if (players.TryGetValue(inactive.Player.BrefPlayerId, out var previous) && previous.FullName != inactive.Player.FullName)
                throw Invalid("An inactive player ID has conflicting source names.");
            players[inactive.Player.BrefPlayerId] = inactive.Player;
        }
        if (players.Count == 0) throw Invalid("The box score has no full-game player rows.");
        return players.Values.ToArray();
    }

    public GameImportBatch Parse(string html, BoxScoreParseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Game);
        if (context.Game.GameId <= 0 || context.SourceSnapshotId <= 0 || context.ScheduleSnapshotId <= 0)
            throw Invalid("Resolved game and source snapshot identities are required.");
        if (context.Game.GameType != GameTypes.RegularSeason || !context.Game.CountsTowardRegularSeason)
            throw Invalid("Only a confirmed regular-season schedule game can be parsed.");

        var document = HtmlSourceDocument.Load(html);
        if (Classify(document) != GameTypes.RegularSeason)
            throw Invalid("The source is not a confirmed regular-season box score.");
        ValidateIdentity(document, context);

        var tableMap = new Dictionary<string, HtmlNode>(StringComparer.Ordinal);
        foreach (var table in Tables(document))
        {
            if (!tableMap.TryAdd(table.Id, table)) throw Invalid($"Duplicate source table: {table.Id}.");
            var match = TableId.Match(table.Id);
            if (match.Success && match.Groups["team"].Value != context.AwayBrefCode && match.Groups["team"].Value != context.HomeBrefCode)
                throw Invalid("Box-score tables reference a team outside the expected game.");
        }
        if (!tableMap.TryGetValue("line_score", out var lineTable)) throw Invalid("The final game's line score is missing.");
        var line = ReadLineScore(lineTable, context);
        var game = CopyGame(context.Game, line.Periods.Count - 4);
        var teams = new[]
        {
            new GameTeam { GameId = game.GameId, SeasonId = game.SeasonId, TeamSeasonId = line.AwayTeamId, Side = GameSides.Away, ReportedScore = line.AwayTotal, ScheduleSnapshotId = context.ScheduleSnapshotId },
            new GameTeam { GameId = game.GameId, SeasonId = game.SeasonId, TeamSeasonId = line.HomeTeamId, Side = GameSides.Home, ReportedScore = line.HomeTotal, ScheduleSnapshotId = context.ScheduleSnapshotId }
        };
        var scopes = Enumerable.Range(0, line.Periods.Count + 1).Select(number => new GameScope
        {
            GameId = game.GameId, ScopeNo = checked((short)number),
            DurationSeconds = number == 0 ? 2880 + (line.Periods.Count - 4) * 300 : number <= 4 ? 720 : 300
        }).ToArray();
        var roster = new Dictionary<long, GamePlayer>();
        var playerBasic = new List<PlayerBoxScore>();
        var teamBasic = new List<TeamBoxScore>();
        var playerAdvanced = new List<PlayerBoxScoreAdvanced>();
        var teamAdvanced = new List<TeamBoxScoreAdvanced>();
        var coverage = new List<BoxScoreCoverage>();

        // Establish full-game participation before reading any period table.
        foreach (var (code, teamId) in new[] { (context.AwayBrefCode, line.AwayTeamId), (context.HomeBrefCode, line.HomeTeamId) })
        {
            if (!tableMap.TryGetValue($"box-{code}-game-basic", out var fullTable))
                throw Invalid($"The full-game basic table for {code} is missing.");
            ReadBasic(fullTable, context, teamId, 0, roster, playerBasic, teamBasic);
        }
        foreach (var inactive in ReadInactive(document))
        {
            if ((inactive.TeamCode != context.AwayBrefCode && inactive.TeamCode != context.HomeBrefCode) ||
                !context.TeamSeasonIds.TryGetValue(inactive.TeamCode, out var teamId) ||
                !context.PlayerIds.TryGetValue(inactive.Player.BrefPlayerId, out var playerId) || playerId <= 0)
                throw Invalid("An inactive player or team identity is unresolved for this game.");
            if (roster.TryGetValue(playerId, out var existing))
            {
                if (existing.TeamSeasonId != teamId || existing.ParticipationStatus == ParticipationStatuses.Played)
                    throw Invalid("The inactive footer contradicts the full-game player roster.");
                existing.ParticipationStatus = ParticipationStatuses.Inactive;
                existing.StatusRaw = existing.StatusRaw is null ? "Inactive" : $"{existing.StatusRaw}; Inactive";
            }
            else roster.Add(playerId, new GamePlayer
            {
                GameId = game.GameId, PlayerId = playerId, TeamSeasonId = teamId,
                ParticipationStatus = ParticipationStatuses.Inactive, StatusRaw = "Inactive"
            });
        }

        foreach (var (code, teamId) in new[] { (context.AwayBrefCode, line.AwayTeamId), (context.HomeBrefCode, line.HomeTeamId) })
        {
            foreach (var scope in scopes)
            {
                var token = scope.ScopeNo switch { 0 => "game", <= 4 => $"q{scope.ScopeNo}", _ => $"ot{scope.ScopeNo - 4}" };
                if (scope.ScopeNo > 0 && tableMap.TryGetValue($"box-{code}-{token}-basic", out var basicTable))
                    ReadBasic(basicTable, context, teamId, scope.ScopeNo, roster, playerBasic, teamBasic);
                if (tableMap.TryGetValue($"box-{code}-{token}-advanced", out var advancedTable))
                    ReadAdvanced(advancedTable, context, teamId, scope.ScopeNo, roster, playerBasic, teamBasic, playerAdvanced, teamAdvanced);

                if (scope.ScopeNo == 0 && tableMap.TryGetValue("four_factors", out var factors))
                    MergeFourFactors(factors, context, code, teamId, teamBasic, teamAdvanced);
                AddCoverage(coverage, context, teamId, scope.ScopeNo, BoxScoreDatasets.TeamBasic,
                    teamBasic.Any(row => row.TeamSeasonId == teamId && row.ScopeNo == scope.ScopeNo));
                AddCoverage(coverage, context, teamId, scope.ScopeNo, BoxScoreDatasets.PlayerBasic,
                    playerBasic.Any(row => row.TeamSeasonId == teamId && row.ScopeNo == scope.ScopeNo));
                AddCoverage(coverage, context, teamId, scope.ScopeNo, BoxScoreDatasets.TeamAdvanced,
                    teamAdvanced.Any(row => row.TeamSeasonId == teamId && row.ScopeNo == scope.ScopeNo));
                AddCoverage(coverage, context, teamId, scope.ScopeNo, BoxScoreDatasets.PlayerAdvanced,
                    playerAdvanced.Any(row => roster[row.PlayerId].TeamSeasonId == teamId && row.ScopeNo == scope.ScopeNo));
                if (scope.ScopeNo > 0) AddCoverage(coverage, context, teamId, scope.ScopeNo, BoxScoreDatasets.LineScore, true);
            }
        }
        foreach (var table in tableMap.Values)
        {
            var match = TableId.Match(table.Id);
            if (match.Success && ScopeNo(match.Groups["scope"].Value) >= scopes.Length)
                throw Invalid("A box-score table references an overtime absent from the line score.");
        }
        var sourceValues = ReadSourceValues(tableMap.Values, context);
        var batch = new GameImportBatch
        {
            Game = game, SourceSnapshotId = context.SourceSnapshotId,
            GameTeams = teams, GameScopes = scopes, GamePlayers = roster.Values.ToArray(),
            TeamBoxScores = teamBasic, PlayerBoxScores = playerBasic, TeamAdvanced = teamAdvanced,
            PlayerAdvanced = playerAdvanced, LineScores = line.Rows, Coverage = coverage
        };
        batch.Warnings = BoxScoreValueSanitizer.Sanitize(batch, (teamId, playerId, scope, dataset, statistic) =>
            sourceValues.GetValueOrDefault((teamId, playerId, scope, dataset, statistic)));
        foreach (var total in teamBasic.Where(total => total.Pts is not null))
        {
            var expectedPoints = total.ScopeNo == 0
                ? teams.Single(team => team.TeamSeasonId == total.TeamSeasonId).ReportedScore
                : line.Rows.Single(row => row.TeamSeasonId == total.TeamSeasonId && row.ScopeNo == total.ScopeNo).Pts;
            if (total.Pts != expectedPoints) throw Invalid("A basic team total disagrees with its source line-score points.");
        }
        return batch;
    }

    private static Dictionary<(long Team, long? Player, short Scope, string Dataset, string Statistic), RawStatistic?>
        ReadSourceValues(IEnumerable<HtmlNode> tables, BoxScoreParseContext context)
    {
        var values = new Dictionary<(long, long?, short, string, string), RawStatistic?>();
        foreach (var table in tables)
        {
            var match = TableId.Match(table.Id);
            var factors = table.Id == "four_factors";
            if (!match.Success && !factors) continue;
            foreach (var row in Rows(table))
            {
                var code = factors ? ReadTeamCode(row) : match.Groups["team"].Value;
                if (code is null || !context.TeamSeasonIds.TryGetValue(code, out var teamId)) continue;
                long? playerId = null;
                if (!factors && !IsTotal(row))
                {
                    var player = ReadPlayer(row);
                    if (player is null || !context.PlayerIds.TryGetValue(player.BrefPlayerId, out var id)) continue;
                    playerId = id;
                }
                var scope = factors ? (short)0 : ScopeNo(match.Groups["scope"].Value);
                var dataset = factors ? BoxScoreDatasets.TeamAdvanced
                    : (playerId is null ? "team_" : "player_") + match.Groups["dataset"].Value;
                foreach (var (statistic, sourceField) in BoxScoreValueSanitizer.SourceFields)
                {
                    var field = factors && statistic == "FtPerFga" ? "ft_rate" : sourceField;
                    var raw = Text(Field(row, field));
                    if (raw.Length > 0) values[(teamId, playerId, scope, dataset, statistic)] = new RawStatistic(field, raw);
                }
            }
        }
        return values;
    }

    private static string Classify(HtmlDocument document)
    {
        var title = Text(document.DocumentNode.SelectSingleNode("//h1"));
        if (title.Length == 0) return GameTypes.Unknown;
        var metadata = document.DocumentNode.SelectNodes("//*[contains(concat(' ', normalize-space(@class), ' '), ' scorebox_meta ')]") ?? Enumerable.Empty<HtmlNode>();
        var classificationText = title + " " + string.Join(" ", metadata.Select(Text));
        if (Regex.IsMatch(classificationText, @"\bpre[- ]?season\b|\bexhibition\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return GameTypes.Preseason;
        if (Regex.IsMatch(classificationText, @"\bplay[- ]?in\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return GameTypes.PlayIn;
        if (Regex.IsMatch(classificationText, @"\b(NBA Cup|In[- ]Season Tournament)\s+(Final|Championship)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return GameTypes.NbaCupFinal;
        if (Regex.IsMatch(classificationText, @"\bplayoffs?\b|\bNBA Finals\b|\bConference (Finals|Semifinals)\b|\b(First|Second) Round\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return GameTypes.Playoffs;
        // Series links occur in the game content; unrelated site navigation is ignored.
        var playoffLinks = document.DocumentNode.SelectNodes("//*[@id='content']//a[contains(@href, '/playoffs/')]");
        if (playoffLinks is not null && playoffLinks.Any(link => Regex.IsMatch(link.GetAttributeValue("href", ""), @"/playoffs/[0-9]{4}-(nba|eastern|western)|/playoffs/[0-9]{4}/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
            return GameTypes.Playoffs;
        return Regex.IsMatch(title, @"\s+at\s+.+\s+Box Score,\s+\w+\s+[0-9]{1,2},\s+[0-9]{4}\z", RegexOptions.CultureInvariant)
            ? GameTypes.RegularSeason : GameTypes.Unknown;
    }

    private static void ValidateIdentity(HtmlDocument document, BoxScoreParseContext context)
    {
        if (context.AwayBrefCode == context.HomeBrefCode || !context.TeamSeasonIds.TryGetValue(context.AwayBrefCode, out var away) ||
            !context.TeamSeasonIds.TryGetValue(context.HomeBrefCode, out var home) || away <= 0 || home <= 0 || away == home)
            throw Invalid("The two scheduled team identities must be resolved.");
        var id = context.Game.BrefGameId;
        if (id is null || !Regex.IsMatch(id, @"\A[0-9]{9}[A-Z]{3}\z", RegexOptions.CultureInvariant) || !id.EndsWith(context.HomeBrefCode, StringComparison.Ordinal))
            throw Invalid("The game ID does not match the scheduled home team.");
        if (!DateOnly.TryParseExact(id[..8], "yyyyMMdd", Culture, DateTimeStyles.None, out var idDate) || idDate != context.Game.GameDate)
            throw Invalid("The game ID date does not match the scheduled game date.");
        var title = Text(document.DocumentNode.SelectSingleNode("//h1"));
        var dateText = title[(title.LastIndexOf("Box Score,", StringComparison.Ordinal) + "Box Score,".Length)..].Trim();
        if (!DateOnly.TryParseExact(dateText, "MMMM d, yyyy", Culture, DateTimeStyles.None, out var titleDate) || titleDate != context.Game.GameDate)
            throw Invalid("The source heading date does not match the scheduled game date.");
        var canonical = document.DocumentNode.SelectSingleNode("//link[@rel='canonical']")?.GetAttributeValue("href", "");
        if (canonical is not null && (!Uri.TryCreate(canonical, UriKind.Absolute, out var canonicalUri) ||
            canonicalUri.Scheme != Uri.UriSchemeHttps || canonicalUri.Port != 443 || canonicalUri.UserInfo.Length != 0 ||
            (canonicalUri.Host != "www.basketball-reference.com" && canonicalUri.Host != "basketball-reference.com") ||
            canonicalUri.AbsolutePath != $"/boxscores/{id}.html"))
            throw Invalid("The source canonical URL identifies a different game.");
    }

    private static ParsedLine ReadLineScore(HtmlNode table, BoxScoreParseContext context)
    {
        var sourceRows = Rows(table).Where(row => ReadTeamCode(row) is not null).ToArray();
        if (sourceRows.Length != 2 || ReadTeamCode(sourceRows[0]) != context.AwayBrefCode || ReadTeamCode(sourceRows[1]) != context.HomeBrefCode)
            throw Invalid("Line-score home and away teams do not match the schedule.");
        var header = table.SelectNodes("./thead/tr")?.LastOrDefault(row => row.SelectNodes("./th|./td")?.Count >= 6);
        if (header is null) throw Invalid("The line-score period headings are missing.");
        var columns = Cells(header);
        var periods = new List<(short Scope, string Stat, int Index)>();
        var totalIndex = -1;
        for (var index = 1; index < columns.Length; index++)
        {
            var label = Text(columns[index]);
            if (label is "T" or "Total") { totalIndex = index; continue; }
            short scope;
            if (label is "1" or "2" or "3" or "4") scope = short.Parse(label, Culture);
            else if (label is "OT" or "OT1" or "1OT") scope = 5;
            else
            {
                var match = Regex.Match(label, @"\A(?:(?<before>[1-9][0-9]*)OT|OT(?<after>[1-9][0-9]*))\z", RegexOptions.CultureInvariant);
                if (!match.Success) throw Invalid("Unrecognized line-score period heading.");
                scope = checked((short)(4 + int.Parse(match.Groups["before"].Success ? match.Groups["before"].Value : match.Groups["after"].Value, Culture)));
            }
            if (scope != periods.Count + 1) throw Invalid("Line-score periods are not contiguous Q1 through Q4 and overtime.");
            periods.Add((scope, columns[index].GetAttributeValue("data-stat", ""), index));
        }
        if (periods.Count < 4 || totalIndex < 0) throw Invalid("The final game's complete line score is required.");
        var rows = new List<LineScore>();
        var totals = new int[2];
        for (var index = 0; index < 2; index++)
        {
            var code = index == 0 ? context.AwayBrefCode : context.HomeBrefCode;
            var cells = Cells(sourceRows[index]);
            if (cells.Length != columns.Length) throw Invalid("The line-score row has an unexpected number of periods.");
            foreach (var period in periods)
            {
                var value = period.Stat.Length > 0 ? Field(sourceRows[index], period.Stat) ?? cells[period.Index] : cells[period.Index];
                rows.Add(new LineScore { GameId = context.Game.GameId, TeamSeasonId = context.TeamSeasonIds[code], ScopeNo = period.Scope, Pts = RequiredInt(value), SourceSnapshotId = context.SourceSnapshotId });
            }
            totals[index] = RequiredInt(cells[totalIndex]);
            if (rows.Where(row => row.TeamSeasonId == context.TeamSeasonIds[code]).Sum(row => (long)row.Pts) != totals[index])
                throw Invalid("Period points do not add up to the final score.");
        }
        if (totals[0] == totals[1] || (context.AwayScore is { } away && away != totals[0]) || (context.HomeScore is { } home && home != totals[1]))
            throw Invalid("The final line-score points do not match the scheduled result.");
        return new ParsedLine(periods, context.TeamSeasonIds[context.AwayBrefCode], context.TeamSeasonIds[context.HomeBrefCode], totals[0], totals[1], rows);
    }

    private static void ReadBasic(HtmlNode table, BoxScoreParseContext context, long teamId, short scope,
        Dictionary<long, GamePlayer> roster, List<PlayerBoxScore> players, List<TeamBoxScore> teams)
    {
        var sourceRows = Rows(table).ToArray();
        var started = true;
        var foundPlayer = false;
        var foundTotal = false;
        foreach (var row in sourceRows)
        {
            if (Text(row.SelectSingleNode("./th[@data-stat='player']")) == "Reserves") { started = false; continue; }
            if (IsTotal(row))
            {
                if (foundTotal) throw Invalid("A basic table contains duplicate team totals.");
                foundTotal = true;
                RequireBasicShape(row);
                var counts = BasicCounts(row);
                teams.Add(new TeamBoxScore
                {
                    GameId = context.Game.GameId, TeamSeasonId = teamId, ScopeNo = scope, SecondsPlayed = Minutes(Field(row, "mp")),
                    Fgm = counts[0], Fga = counts[1], Fg3m = counts[2], Fg3a = counts[3], Ftm = counts[4], Fta = counts[5],
                    Orb = counts[6], Drb = counts[7], Trb = counts[8], Ast = counts[9], Stl = counts[10], Blk = counts[11], Tov = counts[12], Pf = counts[13], Pts = counts[14],
                    SourceSnapshotId = context.SourceSnapshotId
                });
                continue;
            }
            var identity = ReadPlayer(row);
            if (identity is null) continue;
            foundPlayer = true;
            if (!context.PlayerIds.TryGetValue(identity.BrefPlayerId, out var playerId) || playerId <= 0) throw Invalid("A source player identity is unresolved.");
            var reasonCell = Field(row, "reason");
            var reason = Text(reasonCell);
            // Period non-appearances can have a reason cell containing only &nbsp;.
            var isNonPlayingRow = reason.Length > 0 || (scope > 0 && reasonCell is not null);
            var participation = Participation(reason);
            if (isNonPlayingRow && HasRecordedActivity(row))
                throw Invalid("A non-playing source row contains recorded activity.");
            if (scope == 0)
            {
                if (!roster.TryAdd(playerId, new GamePlayer { GameId = context.Game.GameId, PlayerId = playerId, TeamSeasonId = teamId, ParticipationStatus = participation, StatusRaw = reason.Length == 0 ? null : reason, IsStarter = started }))
                    throw Invalid("A player appears twice in the full-game roster.");
            }
            if (!roster.TryGetValue(playerId, out var gamePlayer) || gamePlayer.TeamSeasonId != teamId)
                throw Invalid("A period player does not belong to the full-game roster.");
            if (gamePlayer.ParticipationStatus != ParticipationStatuses.Played)
            {
                if (scope > 0 && reason.Length == 0 && HasRecordedActivity(row))
                    throw Invalid("A period row contradicts the full-game non-playing status.");
                continue;
            }
            if (isNonPlayingRow)
            {
                if (scope == 0) throw Invalid("A played full-game row cannot contain a non-playing reason.");
                players.Add(new PlayerBoxScore { GameId = context.Game.GameId, PlayerId = playerId, TeamSeasonId = teamId, ScopeNo = scope, ParticipatedInScope = false, SourceSnapshotId = context.SourceSnapshotId });
                continue;
            }
            RequireBasicShape(row);
            var values = BasicCounts(row);
            players.Add(new PlayerBoxScore
            {
                GameId = context.Game.GameId, PlayerId = playerId, TeamSeasonId = teamId, ScopeNo = scope, ParticipatedInScope = true,
                SecondsPlayed = Minutes(Field(row, "mp")), Fgm = values[0], Fga = values[1], Fg3m = values[2], Fg3a = values[3], Ftm = values[4], Fta = values[5],
                Orb = values[6], Drb = values[7], Trb = values[8], Ast = values[9], Stl = values[10], Blk = values[11], Tov = values[12], Pf = values[13], Pts = values[14],
                GameScore = Decimal(Field(row, "game_score")), PlusMinus = OptionalInt(Field(row, "plus_minus"), true), SourceSnapshotId = context.SourceSnapshotId
            });
        }
        if (!foundPlayer || !foundTotal) throw Invalid("A present basic table is missing its players or team total.");
    }

    private static void ReadAdvanced(HtmlNode table, BoxScoreParseContext context, long teamId, short scope,
        Dictionary<long, GamePlayer> roster, List<PlayerBoxScore> basics, List<TeamBoxScore> teamBasics,
        List<PlayerBoxScoreAdvanced> players, List<TeamBoxScoreAdvanced> teams)
    {
        var foundData = false;
        var foundTotal = false;
        foreach (var row in Rows(table))
        {
            if (IsTotal(row))
            {
                if (foundTotal) throw Invalid("An advanced table contains duplicate team totals.");
                foundTotal = true;
                RequireAdvancedShape(row);
                if (!teamBasics.Any(basic => basic.TeamSeasonId == teamId && basic.ScopeNo == scope))
                    throw Invalid("A present advanced team table has no matching basic total.");
                teams.Add(new TeamBoxScoreAdvanced
                {
                    GameId = context.Game.GameId, TeamSeasonId = teamId, ScopeNo = scope,
                    EfgRatio = Decimal(Field(row, "efg_pct")), TovRatio = Percent(Field(row, "tov_pct")), OrbRatio = Percent(Field(row, "orb_pct")),
                    FtPerFga = Decimal(Field(row, "fta_per_fga_pct")), OffensiveRating = Decimal(Field(row, "off_rtg")), DefensiveRating = Decimal(Field(row, "def_rtg")),
                    Pace = Decimal(Field(row, "pace")), PossessionsEstimate = Decimal(Field(row, "poss")), SourceSnapshotId = context.SourceSnapshotId
                });
                foundData = true;
                continue;
            }
            var identity = ReadPlayer(row);
            if (identity is null) continue;
            if (!context.PlayerIds.TryGetValue(identity.BrefPlayerId, out var playerId) || !roster.TryGetValue(playerId, out var gamePlayer) || gamePlayer.TeamSeasonId != teamId)
                throw Invalid("An advanced row references an unknown game player.");
            if (gamePlayer.ParticipationStatus != ParticipationStatuses.Played || Text(Field(row, "reason")).Length > 0) continue;
            if (!basics.Any(basic => basic.PlayerId == playerId && basic.ScopeNo == scope && basic.ParticipatedInScope != false))
                throw Invalid("An advanced player row has no matching played basic row.");
            RequireAdvancedShape(row);
            players.Add(new PlayerBoxScoreAdvanced
            {
                GameId = context.Game.GameId, PlayerId = playerId, ScopeNo = scope,
                TsRatio = Decimal(Field(row, "ts_pct")), EfgRatio = Decimal(Field(row, "efg_pct")), ThreePaRate = Decimal(Field(row, "fg3a_per_fga_pct")), FtRate = Decimal(Field(row, "fta_per_fga_pct")),
                OrbRatio = Percent(Field(row, "orb_pct")), DrbRatio = Percent(Field(row, "drb_pct")), TrbRatio = Percent(Field(row, "trb_pct")), AstRatio = Percent(Field(row, "ast_pct")),
                StlRatio = Percent(Field(row, "stl_pct")), BlkRatio = Percent(Field(row, "blk_pct")), TovRatio = Percent(Field(row, "tov_pct")), UsgRatio = Percent(Field(row, "usg_pct")),
                OffensiveRating = Decimal(Field(row, "off_rtg")), DefensiveRating = Decimal(Field(row, "def_rtg")), Bpm = Decimal(Field(row, "bpm")), SourceSnapshotId = context.SourceSnapshotId
            });
            foundData = true;
        }
        if (!foundData || !foundTotal) throw Invalid("A present advanced table has no valid data or team total.");
    }

    private static void MergeFourFactors(HtmlNode table, BoxScoreParseContext context, string code, long teamId,
        List<TeamBoxScore> basics, List<TeamBoxScoreAdvanced> advanced)
    {
        var rows = Rows(table).Where(row => ReadTeamCode(row) == code).ToArray();
        if (rows.Length != 1) throw Invalid("A present Four Factors table must contain exactly one row per expected team.");
        var row = rows[0];
        if (Field(row, "pace") is null || Field(row, "efg_pct") is null || Field(row, "off_rtg") is null)
            throw Invalid("The Four Factors table has unrecognized statistic columns.");
        if (!basics.Any(basic => basic.TeamSeasonId == teamId && basic.ScopeNo == 0)) throw Invalid("Four Factors requires matching full-game team basics.");
        var fact = advanced.SingleOrDefault(fact => fact.TeamSeasonId == teamId && fact.ScopeNo == 0);
        if (fact is null)
        {
            fact = new TeamBoxScoreAdvanced { GameId = context.Game.GameId, TeamSeasonId = teamId, ScopeNo = 0, SourceSnapshotId = context.SourceSnapshotId };
            advanced.Add(fact);
        }
        fact.Pace = Decimal(Field(row, "pace")) ?? fact.Pace;
        fact.EfgRatio = Decimal(Field(row, "efg_pct")) ?? fact.EfgRatio;
        fact.TovRatio = Percent(Field(row, "tov_pct")) ?? fact.TovRatio;
        fact.OrbRatio = Percent(Field(row, "orb_pct")) ?? fact.OrbRatio;
        fact.FtPerFga = Decimal(Field(row, "ft_rate")) ?? fact.FtPerFga;
        fact.OffensiveRating = Decimal(Field(row, "off_rtg")) ?? fact.OffensiveRating;
    }

    private static IEnumerable<HtmlNode> Tables(HtmlDocument document) => document.DocumentNode.SelectNodes("//table[@id]") ?? Enumerable.Empty<HtmlNode>();
    private static IEnumerable<HtmlNode> Rows(HtmlNode table) => table.SelectNodes("./tbody/tr|./tfoot/tr") ?? Enumerable.Empty<HtmlNode>();
    private static HtmlNode[] Cells(HtmlNode row) => row.SelectNodes("./th|./td")?.ToArray() ?? [];
    private static HtmlNode? Field(HtmlNode row, string stat) => row.SelectSingleNode($"./th[@data-stat='{stat}']|./td[@data-stat='{stat}']");
    private static string Text(HtmlNode? node) => HtmlSourceDocument.Text(node);
    private static bool IsTotal(HtmlNode row) => Text(Field(row, "player")) == "Team Totals";
    private static int?[] BasicCounts(HtmlNode row) => BasicFields.Select(stat => OptionalInt(Field(row, stat), signed: true)).ToArray();
    private static bool HasRecordedActivity(HtmlNode row) => Minutes(Field(row, "mp")) is > 0 ||
        BasicCounts(row).Any(value => value is > 0) || OptionalInt(Field(row, "plus_minus"), true) is not (null or 0) ||
        Decimal(Field(row, "game_score")) is not (null or 0);
    private static void RequireBasicShape(HtmlNode row)
    {
        // Older source seasons can lack minutes, attempts, rebounds, and three-point columns.
        if (Field(row, "pts") is null || !BasicFields.Any(stat => Text(Field(row, stat)).Length > 0))
            throw Invalid("A present basic row has unrecognized statistic columns.");
    }
    private static void RequireAdvancedShape(HtmlNode row)
    {
        if (Field(row, "ts_pct") is null && Field(row, "efg_pct") is null)
            throw Invalid("A present advanced row has unrecognized statistic columns.");
    }
    private static Player? ReadPlayer(HtmlNode row)
    {
        var cell = Field(row, "player");
        if (cell is null) return null;
        var links = cell.SelectNodes(".//a[@href]") ?? Enumerable.Empty<HtmlNode>();
        foreach (var link in links)
        {
            if (ReadPlayerLink(link) is { } player) return player;
        }
        return null;
    }
    private static Player? ReadPlayerLink(HtmlNode link)
    {
        var path = link.GetAttributeValue("href", "");
        var match = PlayerPath.Match(path);
        if (!match.Success) return null;
        var name = Text(link);
        if (name.Length == 0) throw Invalid("A player row has an empty source name.");
        return new Player { BrefPlayerId = match.Groups["id"].Value, FullName = name, SourceUrl = $"https://www.basketball-reference.com{path}" };
    }
    private static IEnumerable<(string TeamCode, Player Player)> ReadInactive(HtmlDocument document)
    {
        var labels = document.DocumentNode.SelectNodes("//strong|//b") ?? Enumerable.Empty<HtmlNode>();
        foreach (var label in labels.Where(label => Text(label).TrimEnd(':').Equals("Inactive", StringComparison.OrdinalIgnoreCase)))
        {
            var block = label.ParentNode;
            for (var attempt = 0; attempt < 3 && block is not null &&
                 !(block.SelectNodes(".//a[@href]") ?? Enumerable.Empty<HtmlNode>()).Any(link => PlayerPath.IsMatch(link.GetAttributeValue("href", ""))); attempt++)
            {
                if (block.ParentNode is null || block.ParentNode.Id == "content" || block.ParentNode.Name is "body" or "html") break;
                block = block.ParentNode;
            }
            if (block is null) continue;
            var started = false;
            string? code = null;
            foreach (var node in block.DescendantsAndSelf())
            {
                if (ReferenceEquals(node, label)) { started = true; continue; }
                if (!started) continue;
                if (node.Name is "strong" or "b" && Regex.IsMatch(Text(node), @"\A(?:Officials|Attendance|Time of Game)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) break;
                if (node.Name == "a")
                {
                    var team = TeamPath.Match(node.GetAttributeValue("href", ""));
                    if (team.Success) { code = team.Groups["id"].Value; continue; }
                    if (ReadPlayerLink(node) is { } player)
                    {
                        if (code is null) throw Invalid("An inactive footer player has no source team.");
                        yield return (code, player);
                    }
                }
                else if (node.NodeType == HtmlNodeType.Text && !node.Ancestors("a").Any())
                {
                    var team = Regex.Match(Text(node), @"\b[A-Z]{3}\b", RegexOptions.CultureInvariant);
                    if (team.Success) code = team.Value;
                }
            }
        }
    }
    private static string? ReadTeamCode(HtmlNode row)
    {
        var links = row.SelectNodes("./th//a[@href]|./td//a[@href]") ?? Enumerable.Empty<HtmlNode>();
        foreach (var link in links)
        {
            var match = TeamPath.Match(link.GetAttributeValue("href", ""));
            if (match.Success) return match.Groups["id"].Value;
        }
        return null;
    }
    private static string Participation(string reason)
    {
        if (reason.Length == 0) return ParticipationStatuses.Played;
        if (reason.Contains("Did Not Dress", StringComparison.OrdinalIgnoreCase)) return ParticipationStatuses.Dnd;
        if (reason.Contains("Inactive", StringComparison.OrdinalIgnoreCase) || reason.Contains("Not With Team", StringComparison.OrdinalIgnoreCase) || reason.Contains("Suspended", StringComparison.OrdinalIgnoreCase)) return ParticipationStatuses.Inactive;
        if (reason.Contains("Did Not Play", StringComparison.OrdinalIgnoreCase) || reason.Contains("Coach", StringComparison.OrdinalIgnoreCase)) return ParticipationStatuses.Dnp;
        return ParticipationStatuses.Unknown;
    }
    private static int RequiredInt(HtmlNode? node) => OptionalInt(node) ?? throw Invalid("A required line-score value is empty.");
    private static int? OptionalInt(HtmlNode? node, bool signed = false)
    {
        var value = Text(node);
        if (value.Length == 0) return null;
        if (!int.TryParse(value.Replace(",", "", StringComparison.Ordinal), NumberStyles.AllowLeadingSign, Culture, out var result) || (!signed && result < 0))
            throw Invalid("A source counting statistic is invalid.");
        return result;
    }
    private static decimal? Decimal(HtmlNode? node)
    {
        var value = Text(node);
        if (value.Length == 0) return null;
        if (!decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, Culture, out var result)) throw Invalid("A source decimal statistic is invalid.");
        return result;
    }
    private static decimal? Percent(HtmlNode? node) => Decimal(node) / 100m;
    private static int? Minutes(HtmlNode? node)
    {
        var value = Text(node);
        if (value.Length == 0) return null;
        if (value.Contains(':'))
        {
            var parts = value.Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, Culture, out var minutes) || !int.TryParse(parts[1], NumberStyles.None, Culture, out var seconds) || seconds >= 60)
                throw Invalid("Source minutes must use minutes:seconds.");
            return checked(minutes * 60 + seconds);
        }
        if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, Culture, out var decimalMinutes) || decimalMinutes < 0) throw Invalid("Source minutes are invalid.");
        return checked((int)decimal.Round(decimalMinutes * 60m, 0, MidpointRounding.AwayFromZero));
    }
    private static short ScopeNo(string token) => token == "game" ? (short)0 : token[0] == 'q' ? short.Parse(token[1..], Culture) : checked((short)(4 + int.Parse(token[2..], Culture)));
    private static void AddCoverage(List<BoxScoreCoverage> coverage, BoxScoreParseContext context, long teamId, short scope, string dataset, bool available) => coverage.Add(new BoxScoreCoverage
    {
        GameId = context.Game.GameId, TeamSeasonId = teamId, ScopeNo = scope, Dataset = dataset,
        State = available ? BoxScoreCoverageStates.Available : BoxScoreCoverageStates.Unavailable,
        SourceSnapshotId = context.SourceSnapshotId,
        ErrorText = available ? null : "The source has no available rows for this dataset."
    });
    private static Game CopyGame(Game source, int overtime) => new()
    {
        GameId = source.GameId, SeasonId = source.SeasonId, BrefGameId = source.BrefGameId, SourceUrl = source.SourceUrl,
        GameDate = source.GameDate, ScheduledStartAt = source.ScheduledStartAt, SourceStartTimeText = source.SourceStartTimeText,
        SourceStartTimezone = source.SourceStartTimezone, Status = GameStatuses.Final, GameType = source.GameType,
        CountsTowardRegularSeason = source.CountsTowardRegularSeason, NeutralSite = source.NeutralSite, VenueId = source.VenueId,
        Attendance = source.Attendance, ElapsedSeconds = source.ElapsedSeconds, OvertimeCount = overtime, Notes = source.Notes,
        CreatedAt = source.CreatedAt, UpdatedAt = source.UpdatedAt
    };
    private static InvalidDataException Invalid(string message) => new(message);
    private sealed record ParsedLine(IReadOnlyList<(short Scope, string Stat, int Index)> Periods, long AwayTeamId, long HomeTeamId,
        int AwayTotal, int HomeTotal, IReadOnlyList<LineScore> Rows);
}
