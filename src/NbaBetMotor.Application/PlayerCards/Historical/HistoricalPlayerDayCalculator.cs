namespace NbaBetMotor.Application.PlayerCards.Historical;

/// <summary>Independent one-day baseline over a pinned source; performs no reads or writes.</summary>
public sealed class HistoricalPlayerDayCalculator
{
    public HistoricalCalculatedDay Calculate(HistoricalCalculationInput input, DateOnly asOfDateExclusive,
        string profileVersion = CardCalculationProfile.DailyVersion)
    {
        DailyRosterDatePolicy.ValidateVersion(profileVersion);
        HistoricalCalculationRules.ValidateInput(input);
        HistoricalCalculationRules.ValidateDay(input, asOfDateExclusive);
        var references = input.References.ToDictionary(r => r.PlayerId);
        var history = input.Observations.Where(g => g.GameDate < asOfDateExclusive).ToLookup(g => g.PlayerId);
        var calculator = new DailyStateCalculator();
        var values = HistoricalCalculationRules.Players(input, asOfDateExclusive).Select(playerId =>
            calculator.Calculate(playerId, input.Source.SeasonEndYear, asOfDateExclusive,
                history[playerId], references.GetValueOrDefault(playerId)?.Value, profileVersion)).ToArray();
        return HistoricalCalculationRules.Wrap(input, asOfDateExclusive, values);
    }
}

internal static class HistoricalCalculationRules
{
    internal static void ValidateInput(HistoricalCalculationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Source);
        var source = input.Source;
        if (!HistoricalExclusionPolicy.IsSupported(source.ExclusionPolicy)
            || source.SourceId <= 0 || source.SnapshotId <= 0 || input.ReferencePublicationId <= 0
            || source.SeasonEndYear is < 1947 or > 9998 || string.IsNullOrWhiteSpace(source.SourceHash)
            || string.IsNullOrWhiteSpace(input.ReferenceManifestHash) || source.Games.Count == 0
            || source.ObservationCount != input.Observations.Count)
            throw new ArgumentException("Historical calculation requires a complete pinned source and reference.", nameof(input));
        if (source.Games.Select(g => g.GameId).Distinct().Count() != source.Games.Count
            || input.References.Select(r => r.PlayerId).Distinct().Count() != input.References.Count
            || input.References.Select(r => r.AnnualCardId).Distinct().Count() != input.References.Count)
            throw new ArgumentException("Frozen source and reference identities must be unique.", nameof(input));
        foreach (var reference in input.References)
        {
            var annual = reference.Value;
            if (reference.PlayerId <= 0 || reference.AnnualCardId <= 0 || string.IsNullOrWhiteSpace(reference.ResultHash)
                || annual.PlayerId != reference.PlayerId || annual.SeasonEndYear != source.SeasonEndYear - 1
                || !annual.IsSeasonClosed || !CardCalculationProfile.IsSupportedSeasonVersion(annual.ProfileVersion)
                || annual.CalculatorVersion != CardCalculationProfile.CalculatorVersion)
                throw new ArgumentException("Historical reference must pin a compatible previous-season card.", nameof(input));
        }
        var minimum = new DateOnly(source.SeasonEndYear - 1, 10, 1);
        var maximum = new DateOnly(source.SeasonEndYear, 10, 1);
        var games = source.Games.ToDictionary(g => g.GameId);
        foreach (var game in source.Games)
            if (game.GameId <= 0 || game.GameDate < minimum || game.GameDate >= maximum
                || (source.ExclusionPolicy == HistoricalExclusionPolicy.Full && game.IsExcluded
                    ? game.RosterPlayerIds.Count != 0 : game.RosterPlayerIds.Count == 0)
                || game.RosterPlayerIds.Any(p => p <= 0)
                || game.RosterPlayerIds.Distinct().Count() != game.RosterPlayerIds.Count)
                throw new ArgumentException("Frozen game catalogue is invalid.", nameof(input));
        if (input.Observations.GroupBy(g => (g.PlayerId, g.GameId)).Any(g => g.Count() > 1))
            throw new ArgumentException("Duplicate frozen player/game observations.", nameof(input));
        foreach (var observation in input.Observations)
            if (!games.TryGetValue(observation.GameId, out var game) || game.IsExcluded
                || observation.GameDate != game.GameDate || observation.SeasonEndYear != source.SeasonEndYear
                || !game.RosterPlayerIds.Contains(observation.PlayerId) || !observation.IsFinal
                || !observation.CountsTowardRegularSeason || observation.GameType != "regular_season"
                || observation.FranchiseId <= 0 || observation.TeamSeasonId <= 0 || !Enum.IsDefined(observation.Participation))
                throw new ArgumentException("Raw observation does not belong to the frozen included catalogue.", nameof(input));
        var observations = input.Observations.ToLookup(g => g.GameId);
        foreach (var game in source.Games.Where(g => !g.IsExcluded))
            if (!game.RosterPlayerIds.Order().SequenceEqual(observations[game.GameId].Select(g => g.PlayerId).Order()))
                throw new ArgumentException("Frozen raw observations do not cover their complete roster.", nameof(input));
    }

    internal static void ValidateDay(HistoricalCalculationInput input, DateOnly day)
    {
        if (!input.Source.Games.Any(g => g.GameDate == day))
            throw new ArgumentException("Historical cutoff must be a frozen source match day.", nameof(day));
        if (input.References.Any(r => r.Value.Summary.LatestObservedDate >= day))
            throw new ArgumentException("Annual reference must precede the historical cutoff.", nameof(day));
    }

    internal static long[] Players(HistoricalCalculationInput input, DateOnly day) => input.References.Select(r => r.PlayerId)
        .Concat(input.Source.Games.Where(g => g.GameDate < day).SelectMany(g => g.RosterPlayerIds)).Distinct().Order().ToArray();

    internal static HistoricalCalculatedDay Wrap(HistoricalCalculationInput input, DateOnly day,
        IReadOnlyList<DailyStateResult> values)
    {
        var prefix = input.Source.Games.Where(g => g.GameDate < day).ToArray();
        var excluded = prefix.Where(g => g.IsExcluded).ToArray();
        var exclusionsByPlayer = excluded.SelectMany(g => g.RosterPlayerIds.Select(id => (PlayerId: id, g.GameId)))
            .ToLookup(p => p.PlayerId, p => p.GameId);
        var references = input.References.ToDictionary(r => r.PlayerId);
        if (!values.Select(v => v.PlayerId).Order().SequenceEqual(Players(input, day)))
            throw new ArgumentException("A day must contain its exact historical player universe.", nameof(values));
        var players = values.OrderBy(v => v.PlayerId).Select(value =>
        {
            var reference = references.GetValueOrDefault(value.PlayerId);
            var excludedIds = exclusionsByPlayer[value.PlayerId].Order().ToArray();
            var wrapped = value with
            {
                Status = value.Status == "empty_current_season" && excludedIds.Length > 0 ? "no_usable_history" : value.Status,
                Coverage = new(input.Source.ExclusionPolicy == HistoricalExclusionPolicy.Full
                        ? HistoricalExclusionPolicy.Full : "exclude_pending_reviews_v1", prefix.Length, prefix.Length - excluded.Length, excluded.Length,
                    value.SeasonToDate.GamesObserved, excludedIds.Length, Array.AsReadOnly(excludedIds),
                    value.SeasonToDate.GamesObserved == 0 && excludedIds.Length > 0 ? "all_observed_games_excluded"
                        : excluded.Length > 0 ? "review_games_excluded" : "complete"),
                Issues = Array.AsReadOnly(value.Issues
                    .Concat(excludedIds.Select(id => new CardIssue("pending_review_game_excluded", GameId: id)))
                    .Concat(input.Source.ExclusionPolicy == HistoricalExclusionPolicy.Full && excluded.Length > 0
                        ? new[] { new CardIssue("full_review_games_excluded") }
                        : []).ToArray())
            };
            return new HistoricalCalculatedPlayer(value.PlayerId, reference?.AnnualCardId, reference?.ResultHash, wrapped);
        }).ToArray();
        return new(input.Source.SourceId, input.Source.SourceHash, input.ReferencePublicationId,
            input.ReferenceManifestHash, day, Array.AsReadOnly(players));
    }
}
