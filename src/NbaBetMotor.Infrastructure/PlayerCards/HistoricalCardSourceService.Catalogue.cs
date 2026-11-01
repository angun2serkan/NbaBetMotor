using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Application.PlayerCards.Persistence;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class HistoricalCardSourceService
{
    private async Task<IReadOnlyList<HistoricalSourceGame>> CatalogueAsync(SeasonCardManifestReport report,
        CardInputCapture capture, CancellationToken token)
    {
        Dictionary<long, DateOnly> bindings;
        try
        {
            using var document = JsonDocument.Parse(report.Request.AttestationEvidenceJson ?? "{}");
            bindings = document.RootElement.GetProperty("sourceRegularGameBindings").EnumerateArray().ToDictionary(
                entry => entry.GetProperty("gameId").GetInt64(),
                entry => DateOnly.ParseExact(entry.GetProperty("gameDate").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException)
        { throw NotReady("historical_source_catalogue_changed"); }
        if (!bindings.Keys.Order().SequenceEqual(capture.GameIds.Order())) throw NotReady("historical_source_catalogue_changed");
        var canonical = await (from game in db.Games.AsNoTracking()
                               join season in db.Seasons.AsNoTracking() on game.SeasonId equals season.SeasonId
                               where capture.GameIds.Contains(game.GameId)
                               select new { game.GameId, game.GameDate, game.Status, game.GameType,
                                   game.CountsTowardRegularSeason, season.EndYear }).ToArrayAsync(token);
        if (canonical.Length != bindings.Count || canonical.Any(game => game.EndYear != capture.SeasonEndYear
                || game.GameDate != bindings[game.GameId] || game.Status != "final" || game.GameType != "regular_season"
                || !game.CountsTowardRegularSeason)) throw NotReady("historical_source_catalogue_changed");
        var exclusions = (capture.ExcludedGames ?? []).ToDictionary(g => g.GameId);
        var included = capture.Rows.ToLookup(row => row.Game.GameId);
        var result = new List<HistoricalSourceGame>(bindings.Count);
        foreach (var binding in bindings.OrderBy(pair => pair.Value).ThenBy(pair => pair.Key))
        {
            var excluded = exclusions.TryGetValue(binding.Key, out var exclusion);
            var observations = included[binding.Key].ToArray();
            if (excluded && observations.Length > 0 || observations.Any(row => row.Game.GameDate != binding.Value
                    || row.Game.SeasonEndYear != capture.SeasonEndYear)) throw NotReady("historical_source_catalogue_changed");
            var roster = (excluded ? exclusionPolicy == HistoricalExclusionPolicy.Full
                    ? Enumerable.Empty<long>() : exclusion!.PlayerIds : observations.Select(row => row.Game.PlayerId))
                .Distinct().Order().ToArray();
            if ((exclusionPolicy != HistoricalExclusionPolicy.Full || !excluded) && roster.Length == 0
                || roster.Any(id => id <= 0)) throw NotReady("historical_source_catalogue_changed");
            result.Add(new(binding.Key, binding.Value, excluded, Array.AsReadOnly(roster),
                CatalogueHash(binding.Key, binding.Value, excluded, roster)));
        }
        if (!result.SelectMany(g => g.RosterPlayerIds).Distinct().Order()
                .SequenceEqual(exclusionPolicy == HistoricalExclusionPolicy.Full
                    ? capture.Rows.Select(r => r.Game.PlayerId).Distinct().Order() : capture.PlayerIds.Order()))
            throw NotReady("historical_source_catalogue_changed");
        return Array.AsReadOnly(result.ToArray());
    }

    private static string CatalogueHash(long gameId, DateOnly gameDate, bool isExcluded, IEnumerable<long> rosterPlayerIds) =>
        CardStorageJson.Hash(new { gameId, gameDate, isExcluded, rosterPlayerIds = rosterPlayerIds.Order().ToArray() });

    private static HistoricalSourceCoverage Coverage(HistoricalSourceScope scope, IReadOnlyList<HistoricalSourceGame> games,
        long observations, IReadOnlyList<long> referencePlayers)
    {
        var universe = referencePlayers.ToHashSet();
        var days = new List<HistoricalSourceDayPreview>();
        long playerDays = 0;
        foreach (var group in games.GroupBy(g => g.GameDate).OrderBy(group => group.Key))
        {
            if (group.Key >= scope.FromDate && group.Key <= scope.ToDate)
            {
                days.Add(new(group.Key, group.Count(), group.Count(g => g.IsExcluded), universe.Count));
                playerDays = checked(playerDays + universe.Count);
            }
            // Even when the selected range starts in mid-season, all earlier roster observations contribute.
            foreach (var game in group) universe.UnionWith(game.RosterPlayerIds);
        }
        return new(games.Count, games.Count(g => !g.IsExcluded), games.Count(g => g.IsExcluded), observations,
            games.SelectMany(g => g.RosterPlayerIds).Distinct().Count(), days.Count, playerDays, Array.AsReadOnly(days.ToArray()));
    }
}
