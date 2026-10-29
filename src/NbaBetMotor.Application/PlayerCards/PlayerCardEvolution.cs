namespace NbaBetMotor.Application.PlayerCards;

/// <summary>Compares adjacent completed season cards without blending their counts or inferring age/causality.</summary>
public static class PlayerCardEvolution
{
    public static IReadOnlyList<CardSeasonDifference> Compare(IEnumerable<SeasonCardResult> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        var ordered = cards.OrderBy(c => c.SeasonEndYear).ToArray();
        if (ordered.Any(c => !c.IsSeasonClosed || !CardCalculationProfile.IsSupportedSeasonVersion(c.ProfileVersion)
            || c.CalculatorVersion != CardCalculationProfile.CalculatorVersion)
            || ordered.Select(c => c.PlayerId).Distinct().Count() > 1
            || ordered.Select(c => c.SeasonEndYear).Distinct().Count() != ordered.Length)
            throw new ArgumentException("Evolution requires unique, compatible closed seasons for one player.", nameof(cards));
        var result = new List<CardSeasonDifference>();
        for (var i = 1; i < ordered.Length; i++)
        foreach (var scope in new CardScope?[] { null, CardScope.H1, CardScope.H2 })
        {
            var earlier = CardCalculationEngine.Values(ordered[i - 1].Summary, scope);
            var later = CardCalculationEngine.Values(ordered[i].Summary, scope);
            foreach (var (key, toValue) in later)
            {
                // Annual cards have no smoothing or recency window; expose just the observed annual means/ratios.
                if (key.EndsWith("/weightedPerGame", StringComparison.Ordinal)
                    || key.EndsWith("/weightedRatio", StringComparison.Ordinal)
                    || key.EndsWith("/smoothedRatio", StringComparison.Ordinal)) continue;
                var fromValue = earlier[key];
                var parts = key.Split('/');
                result.Add(new(ordered[i - 1].SeasonEndYear, ordered[i].SeasonEndYear, scope, parts[0], parts[1],
                    fromValue, toValue, toValue - fromValue,
                    fromValue.HasValue && fromValue != 0 ? (toValue - fromValue) / fromValue : null));
            }
        }
        return CardCalculationEngine.Freeze(result);
    }
}
