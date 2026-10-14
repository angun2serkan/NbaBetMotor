using System.Globalization;
using System.Reflection;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.Scraping.Parsing;

internal readonly record struct RawStatistic(string SourceStatistic, string Value);

/// <summary>Rejects individual numeric values without inventing zeros or losing the source evidence.</summary>
internal static class BoxScoreValueSanitizer
{
    internal static readonly IReadOnlyDictionary<string, string> SourceFields = new Dictionary<string, string>
    {
        ["SecondsPlayed"] = "mp", ["Fgm"] = "fg", ["Fga"] = "fga", ["Fg3m"] = "fg3", ["Fg3a"] = "fg3a",
        ["Ftm"] = "ft", ["Fta"] = "fta", ["Orb"] = "orb", ["Drb"] = "drb", ["Trb"] = "trb",
        ["Ast"] = "ast", ["Stl"] = "stl", ["Blk"] = "blk", ["Tov"] = "tov", ["Pf"] = "pf", ["Pts"] = "pts",
        ["PlusMinus"] = "plus_minus", ["GameScore"] = "game_score", ["TsRatio"] = "ts_pct", ["EfgRatio"] = "efg_pct",
        ["ThreePaRate"] = "fg3a_per_fga_pct", ["FtRate"] = "fta_per_fga_pct", ["FtPerFga"] = "fta_per_fga_pct",
        ["OrbRatio"] = "orb_pct", ["DrbRatio"] = "drb_pct", ["TrbRatio"] = "trb_pct", ["AstRatio"] = "ast_pct",
        ["StlRatio"] = "stl_pct", ["BlkRatio"] = "blk_pct", ["TovRatio"] = "tov_pct", ["UsgRatio"] = "usg_pct",
        ["OffensiveRating"] = "off_rtg", ["DefensiveRating"] = "def_rtg", ["Bpm"] = "bpm", ["Pace"] = "pace",
        ["PossessionsEstimate"] = "poss"
    };

    internal static IReadOnlyList<BoxScoreWarning> Sanitize(GameImportBatch batch,
        Func<long, long?, short, string, string, RawStatistic?> sourceValue)
    {
        var warnings = new List<BoxScoreWarning>();
        var playerTeams = batch.GamePlayers.ToDictionary(x => x.PlayerId, x => x.TeamSeasonId);
        foreach (var row in batch.TeamBoxScores) Clean(row, row.TeamSeasonId, null, row.ScopeNo, BoxScoreDatasets.TeamBasic);
        foreach (var row in batch.PlayerBoxScores) Clean(row, row.TeamSeasonId, row.PlayerId, row.ScopeNo, BoxScoreDatasets.PlayerBasic);
        foreach (var row in batch.TeamAdvanced) Clean(row, row.TeamSeasonId, null, row.ScopeNo, BoxScoreDatasets.TeamAdvanced);
        foreach (var row in batch.PlayerAdvanced) Clean(row, playerTeams[row.PlayerId], row.PlayerId, row.ScopeNo, BoxScoreDatasets.PlayerAdvanced);
        return warnings;

        void Clean(object row, long teamId, long? playerId, short scopeNo, string dataset)
        {
            var properties = row.GetType().GetProperties().Where(x => SourceFields.ContainsKey(x.Name)).ToDictionary(x => x.Name);
            foreach (var property in properties.Values)
            {
                var value = Numeric(property);
                if (value is null) continue;
                var signed = property.Name is "PlusMinus" or "GameScore" or "Bpm";
                if (!signed && value < 0) Reject(property.Name, "negative_value");
                else if (property.Name == "ThreePaRate" && value > 1) Reject(property.Name, "above_one");
                else if (property.PropertyType == typeof(decimal?))
                {
                    var (limit, scale) = property.Name switch
                    {
                        "GameScore" => (10_000_000m, 3), "Bpm" => (1_000_000m, 6),
                        "ThreePaRate" => (1_000_000m, 6), _ => (100_000_000m, 6)
                    };
                    if (Math.Abs(Math.Round(value.Value, scale, MidpointRounding.AwayFromZero)) >= limit)
                        Reject(property.Name, "out_of_range");
                }
            }
            if (dataset is BoxScoreDatasets.TeamBasic or BoxScoreDatasets.PlayerBasic)
            {
                CheckPair("Fgm", "Fga"); CheckPair("Fg3m", "Fg3a"); CheckPair("Ftm", "Fta");
                CheckPair("Fg3m", "Fgm"); CheckPair("Fg3a", "Fga");
                if (Numeric(properties["Fgm"]) is { } fg && Numeric(properties["Fg3m"]) is { } three
                    && Numeric(properties["Fga"]) is { } attempts && Numeric(properties["Fg3a"]) is { } threeAttempts
                    && fg - three > attempts - threeAttempts)
                    foreach (var name in new[] { "Fgm", "Fg3m", "Fga", "Fg3a" }) Reject(name, "inconsistent_shooting_counts");
            }

            decimal? Numeric(PropertyInfo property) => property.GetValue(row) switch
            {
                int value => value, decimal value => value, _ => null
            };
            void CheckPair(string smaller, string larger)
            {
                if (Numeric(properties[smaller]) is { } small && Numeric(properties[larger]) is { } large && small > large)
                {
                    // Neither of two contradictory source counts is safe to choose as the correct one.
                    Reject(smaller, "inconsistent_shooting_counts"); Reject(larger, "inconsistent_shooting_counts");
                }
            }
            void Reject(string name, string reason)
            {
                var property = properties[name];
                var value = Numeric(property);
                if (value is null) return;
                var raw = sourceValue(teamId, playerId, scopeNo, dataset, name)
                    ?? new RawStatistic(SourceFields[name], value.Value.ToString(CultureInfo.InvariantCulture));
                warnings.Add(new BoxScoreWarning
                {
                    GameId = batch.Game.GameId, TeamSeasonId = teamId, PlayerId = playerId, ScopeNo = scopeNo,
                    Dataset = dataset, Statistic = char.ToLowerInvariant(name[0]) + name[1..], SourceStatistic = raw.SourceStatistic,
                    RawValue = raw.Value, Reason = reason, SourceSnapshotId = batch.SourceSnapshotId
                });
                property.SetValue(row, null);
            }
        }
    }
}
