using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Constants;

namespace NbaBetMotor.Application.Reviews;

public static class ReviewRules
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static readonly string[] Fields = ["fgm", "fga", "fg3m", "fg3a", "ftm", "fta", "orb", "drb", "trb", "ast", "stl", "blk", "tov", "pf", "pts"];
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);
    public static T Read<T>(string value) => JsonSerializer.Deserialize<T>(value, Json) ?? throw new InvalidDataException("Invalid review evidence.");
    public static GameImportBatch Clone(GameImportBatch value) => Read<GameImportBatch>(Serialize(value));
    private static PropertyInfo Property(object row, string field) => row.GetType().GetProperty(char.ToUpperInvariant(field[0]) + field[1..])!;
    private static int? Value(object row, string field) => (int?)Property(row, field).GetValue(row);

    // Compare statistic values, identities and participation, never HTML hashes or scrape timestamps.
    public static string Fingerprint(GameImportBatch batch)
    {
        var data = JsonSerializer.SerializeToNode(batch, Json)!.AsObject();
        foreach (var key in new[] { "game", "trackingRunId", "trackingGameKey", "sourceSnapshotId", "warnings", "coverage", "provider", "sourceGameId" }) data.Remove(key);
        foreach (var entry in data.ToArray())
        {
            if (entry.Value is not System.Text.Json.Nodes.JsonArray array) continue;
            foreach (var row in array.OfType<System.Text.Json.Nodes.JsonObject>())
                foreach (var key in new[] { "gameId", "seasonId", "sourceSnapshotId", "scheduleSnapshotId" }) row.Remove(key);
            data[entry.Key] = new System.Text.Json.Nodes.JsonArray(array.Select(x => x!.ToJsonString()).Order(StringComparer.Ordinal)
                .Select(x => System.Text.Json.Nodes.JsonNode.Parse(x)).ToArray());
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data.ToJsonString(Json))));
    }

    // Basketball Reference includes unattributed team turnovers in game totals, but period tables
    // may contain player turnovers only. That scope difference is not a data error.
    public static bool IsApplicableIssue(ReviewIssue issue) =>
        !(issue.Code == "period_total" && issue.PlayerId is null && issue.Field == "tov");

    public static IReadOnlyList<ReviewIssue> Find(GameImportBatch batch, bool strict = false)
    {
        var issues = new List<ReviewIssue>();
        void Add(string code, long team, long? player, short scope, string field, long? expected, long? actual, string? rule = null) => issues.Add(new(code, team, player, scope, field, expected, actual, rule));
        foreach (var team in batch.GameTeams)
        {
            var basics = batch.TeamBoxScores.Where(x => x.TeamSeasonId == team.TeamSeasonId).ToArray();
            foreach (var row in basics)
            {
                var expected = row.ScopeNo == 0 ? team.ReportedScore : batch.LineScores.Single(x => x.TeamSeasonId == team.TeamSeasonId && x.ScopeNo == row.ScopeNo).Pts;
                if ((row.Pts is not null || strict) && row.Pts != expected) Add("line_score", team.TeamSeasonId, null, row.ScopeNo, "pts", expected, row.Pts);
                if (strict) Shooting(row, team.TeamSeasonId, null, row.ScopeNo);
                var players = batch.PlayerBoxScores.Where(x => x.TeamSeasonId == team.TeamSeasonId && x.ScopeNo == row.ScopeNo).ToArray();
                // Player totals are comparable only with complete playing-time coverage (source rounding allowed).
                if (players.Length > 0 && row.SecondsPlayed is > 0 && players.All(x => x.SecondsPlayed is not null)
                    && Math.Abs(players.Sum(x => (long)x.SecondsPlayed!.Value) - row.SecondsPlayed.Value) <= players.Length
                    && players.All(x => x.Pts is not null) && players.Sum(x => (long)x.Pts!.Value) != expected)
                    Add("player_points", team.TeamSeasonId, null, row.ScopeNo, "pts", expected, players.Sum(x => (long)x.Pts!.Value));
            }
            CheckPeriods(basics.Cast<object>().ToArray(), team.TeamSeasonId, null, strict ? Fields : ["pts"]);
        }
        foreach (var group in batch.PlayerBoxScores.GroupBy(x => (x.TeamSeasonId, x.PlayerId)))
        {
            var rows = group.ToArray();
            var full = rows.SingleOrDefault(x => x.ScopeNo == 0);
            var periods = rows.Where(x => x.ScopeNo > 0).ToArray();
            if (full?.SecondsPlayed is not null && periods.Length == batch.GameScopes.Count - 1 && periods.All(x => x.SecondsPlayed is not null)
                && Math.Abs(periods.Sum(x => (long)x.SecondsPlayed!.Value) - full.SecondsPlayed.Value) <= periods.Length)
                CheckPeriods(rows.Cast<object>().ToArray(), group.Key.TeamSeasonId, group.Key.PlayerId, strict ? Fields : ["pts"]);
            if (strict) foreach (var row in rows) Shooting(row, row.TeamSeasonId, row.PlayerId, row.ScopeNo);
        }
        return issues;

        void CheckPeriods(object[] rows, long team, long? player, string[] fields)
        {
            var full = rows.SingleOrDefault(x => (short)x.GetType().GetProperty("ScopeNo")!.GetValue(x)! == 0);
            var periods = rows.Where(x => (short)x.GetType().GetProperty("ScopeNo")!.GetValue(x)! > 0).ToArray();
            if (full is null || periods.Length != batch.GameScopes.Count - 1) return;
            foreach (var field in fields)
            {
                if (player is null && field == "tov") continue;
                if (Value(full, field) is not { } total || periods.Any(x => Value(x, field) is null)) continue;
                var sum = periods.Sum(x => (long)Value(x, field)!.Value);
                if (sum != total) Add("period_total", team, player, 0, field, total, sum);
            }
        }
        void Shooting(object row, long team, long? player, short scope)
        {
            foreach (var (made, attempted) in new[] { ("fgm", "fga"), ("fg3m", "fg3a"), ("ftm", "fta"), ("fg3m", "fgm"), ("fg3a", "fga") })
                if (Value(row, made) is { } m && Value(row, attempted) is { } a && m > a) Add("shooting", team, player, scope, made, a, m, made + ":" + attempted);
            if (Value(row, "fgm") is { } fg && Value(row, "fg3m") is { } three && Value(row, "ftm") is { } ft && Value(row, "pts") is { } pts
                && 2L * fg + three + ft != pts) Add("scoring_formula", team, player, scope, "pts", 2L * fg + three + ft, pts);
            if (Value(row, "fgm") is { } fm && Value(row, "fg3m") is { } tm && Value(row, "fga") is { } fa && Value(row, "fg3a") is { } ta && fm - tm > fa - ta)
                Add("shooting", team, player, scope, "fgm", fa - ta, fm - tm, "fg2");
        }
    }

    public static GameImportBatch Apply(GameImportBatch source, IReadOnlyList<ReviewEdit> edits)
    {
        if (edits is null || edits.Count > 10000) throw new ReviewValidationException("Düzeltme listesi geçersiz.");
        var result = Clone(source);
        var keys = new HashSet<(long, long?, short, string)>();
        foreach (var edit in edits)
        {
            if (edit is null || !Fields.Contains(edit.Field) || !keys.Add((edit.TeamSeasonId, edit.PlayerId, edit.ScopeNo, edit.Field)) || edit.Value is < 0)
                throw new ReviewValidationException("Alan, değer veya tekrar eden düzeltme geçersiz.");
            object? row = edit.PlayerId is null
                ? result.TeamBoxScores.SingleOrDefault(x => x.TeamSeasonId == edit.TeamSeasonId && x.ScopeNo == edit.ScopeNo)
                : result.PlayerBoxScores.SingleOrDefault(x => x.TeamSeasonId == edit.TeamSeasonId && x.PlayerId == edit.PlayerId && x.ScopeNo == edit.ScopeNo);
            if (row is null) throw new ReviewValidationException("Düzeltilecek kaynak satırı bulunamadı.");
            if (edit.Value is null && Value(row, edit.Field) is not null) throw new ReviewValidationException("Bilinen değeri silerek tutarsızlık giderilemez.");
            Property(row, edit.Field).SetValue(row, edit.Value);
        }
        return result;
    }

    public static IReadOnlyList<object> Changes(GameImportBatch source, IReadOnlyList<ReviewEdit> edits) => edits.Select(edit =>
    {
        object row = edit.PlayerId is null ? source.TeamBoxScores.Single(x => x.TeamSeasonId == edit.TeamSeasonId && x.ScopeNo == edit.ScopeNo)
            : source.PlayerBoxScores.Single(x => x.TeamSeasonId == edit.TeamSeasonId && x.PlayerId == edit.PlayerId && x.ScopeNo == edit.ScopeNo);
        return (object)new { edit.TeamSeasonId, edit.PlayerId, edit.ScopeNo, edit.Field, Before = Value(row, edit.Field), After = edit.Value };
    }).ToArray();

    public static void ValidateApproval(GameImportBatch batch)
    {
        if (Find(batch, true).Count > 0) throw new ReviewValidationException("Tutarsızlıklar giderilmeden onay verilemez.");
        try
        {
            GameImportValidator.Validate(new ScrapeRunContext(1, batch.Game.SeasonId, (short)batch.Game.GameDate.Year,
                ScrapeRunModes.Manual, "manual-review", null, null, Provider: batch.Provider), batch);
        }
        catch (InvalidDataException exception) { throw new ReviewValidationException(exception.Message); }
    }

    // Recalculation of ratings requires possession context. Exclude advanced data after manual corrections.
    public static GameImportBatch ForApproval(GameImportBatch source, IReadOnlyList<ReviewEdit> edits)
    {
        var batch = Apply(source, edits);
        batch.TrackingRunId = null; batch.TrackingGameKey = null;
        var changed = Changes(source, edits).Any(x => JsonSerializer.SerializeToElement(x, Json) is var e && e.GetProperty("before").ToString() != e.GetProperty("after").ToString());
        if (!changed) return batch;
        foreach (var row in batch.PlayerBoxScores) row.GameScore = null;
        return new GameImportBatch
        {
            Game = batch.Game,
            SourceSnapshotId = batch.SourceSnapshotId,
            GameTeams = batch.GameTeams,
            GameScopes = batch.GameScopes,
            GamePlayers = batch.GamePlayers,
            TeamBoxScores = batch.TeamBoxScores,
            PlayerBoxScores = batch.PlayerBoxScores,
            LineScores = batch.LineScores,
            Warnings = batch.Warnings.Where(w => !edits.Any(e => e.TeamSeasonId == w.TeamSeasonId && e.PlayerId == w.PlayerId && e.ScopeNo == w.ScopeNo
                && e.Field == w.Statistic && e.Value is not null) && w.Dataset is "team_basic" or "player_basic").ToArray(),
            Coverage = batch.Coverage.Select(x => new BoxScoreCoverage
            {
                GameId = x.GameId,
                TeamSeasonId = x.TeamSeasonId,
                ScopeNo = x.ScopeNo,
                Dataset = x.Dataset,
                State = x.Dataset is "team_advanced" or "player_advanced" ? "unavailable" : x.State,
                SourceSnapshotId = x.SourceSnapshotId
            }).ToArray()
        };
    }
}
