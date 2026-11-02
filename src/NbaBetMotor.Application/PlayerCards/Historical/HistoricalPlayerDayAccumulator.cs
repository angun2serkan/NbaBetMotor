namespace NbaBetMotor.Application.PlayerCards.Historical;

/// <summary>
/// Cumulative season sufficient statistics plus independent bounded roster/played buffers.
/// The canonical engine produces each observation's sanitized contributions exactly once.
/// </summary>
internal sealed class HistoricalPlayerDayAccumulator
{
    private readonly long _playerId;
    private readonly int _seasonEndYear;
    private readonly SeasonCardResult? _reference;
    private readonly string _profileVersion;
    private ProjectedCardGame? _latestGame;
    private bool _sameDateRoster;
    private readonly List<ProjectedCardGame> _roster = new();
    private readonly List<ProjectedCardGame> _played = new();
    private readonly List<long> _rosterIds = new();
    private readonly List<long> _playedIds = new();
    private readonly List<CardTeamStint> _stints = new();
    private readonly HashSet<CardIssue> _gameIssues = new();
    private readonly Dictionary<CardScope, HalfTotals> _halves;
    private readonly RatioTotals _participation = new();
    private readonly RatioTotals _starters = new();
    private readonly RatioTotals _h2Share = new();
    private int _knownCount;
    private DateOnly? _firstObserved;
    private DateOnly? _latestObserved;
    private DateOnly? _latestPlayed;
    private DailyStateResult? _cached;

    internal HistoricalPlayerDayAccumulator(long playerId, int seasonEndYear, SeasonCardResult? reference,
        string profileVersion)
    {
        _playerId = playerId;
        _seasonEndYear = seasonEndYear;
        _reference = reference;
        _profileVersion = profileVersion;
        var empty = CardCalculationEngine.Summarize([], null, reference, daily: true);
        _halves = empty.Halves.ToDictionary(pair => pair.Key, pair => new HalfTotals(pair.Value));
    }

    internal void Add(ProjectedCardGame game)
    {
        if (_latestObserved.HasValue && game.Source.GameDate < _latestObserved.Value)
            throw new ArgumentException("Player observations must have nondecreasing source dates.", nameof(game));
        if (_latestObserved == game.Source.GameDate)
        {
            _gameIssues.UnionWith(DailyRosterDatePolicy.Validate(new[] { _latestGame!, game }, _profileVersion));
            _sameDateRoster = true;
            _stints.Clear();
        }
        var single = CardCalculationEngine.Summarize([game], null, _reference, daily: true);
        _firstObserved ??= game.Source.GameDate;
        _latestObserved = game.Source.GameDate;
        _latestGame = game;
        _rosterIds.Add(game.Source.GameId);
        _knownCount += single.GamesParticipationKnown;
        Push(_roster, game);
        if (single.GamesPlayed > 0)
        {
            _latestPlayed = game.Source.GameDate;
            _playedIds.Add(game.Source.GameId);
            Push(_played, game);
        }
        _participation.Add(single.Participation);
        _starters.Add(single.StarterFrequency);
        _h2Share.Add(single.H2TimeShare);
        foreach (var scope in _halves.Keys) _halves[scope].Add(single.Halves[scope]);
        _gameIssues.UnionWith(CardCalculationEngine.GameIssues([game]));
        if (!_sameDateRoster) AddStint(game.Source, single.GamesPlayed);
        _cached = null;
    }

    internal DailyStateResult Build(DateOnly cutoff)
    {
        if (_cached is null)
        {
            var halves = _halves.ToDictionary(pair => pair.Key, pair => pair.Value.Build(pair.Key,
                _reference?.Summary.Halves[pair.Key], _playedIds.Count, _rosterIds.Count - _knownCount));
            var summary = new CardWindowSummary(null, null, _rosterIds.Count, _playedIds.Count, _knownCount,
                CardCalculationEngine.Freeze(_playedIds.AsEnumerable().Reverse()),
                CardCalculationEngine.Freeze(_rosterIds.AsEnumerable().Reverse()), _firstObserved, _latestObserved,
                _latestPlayed, _participation.Build(), _starters.Build(), CardCalculationEngine.Freeze(halves),
                _h2Share.Build());
            // The union contains every member of either latest-20 basis. Older played observations
            // never displace one of the actual latest roster observations after sorting.
            var bounded = _roster.Concat(_played).DistinctBy(game => game.Source.GameId)
                .OrderByDescending(game => game.Source.GameDate).ThenBy(game => game.Source.GameId).ToArray();
            var windows = CardCalculationProfile.WindowLengths.ToDictionary(length => length,
                length => CardCalculationEngine.Summarize(bounded, length, _reference, daily: true));
            _cached = new(_playerId, _seasonEndYear, cutoff, _profileVersion,
                CardCalculationProfile.CalculatorVersion, _rosterIds.Count == 0 ? "empty_current_season"
                    : _playedIds.Count == 0 ? "no_played_games" : "ready",
                _reference is null ? "annual_reference_missing" : "available", _reference?.SeasonEndYear,
                summary, CardCalculationEngine.Freeze(windows), CardCalculationEngine.Differences(windows),
                CardCalculationEngine.Freeze(_stints), CardCalculationEngine.Issues(_gameIssues
                    .Concat(halves.Values.SelectMany(half => half.Issues))), null, null);
        }
        return _cached with
        {
            AsOfDateExclusive = cutoff,
            DaysSinceLastObservation = _latestObserved.HasValue ? cutoff.DayNumber - _latestObserved.Value.DayNumber : null,
            DaysSinceLastParticipation = _latestPlayed.HasValue ? cutoff.DayNumber - _latestPlayed.Value.DayNumber : null
        };
    }

    private static void Push(List<ProjectedCardGame> buffer, ProjectedCardGame game)
    {
        buffer.Insert(0, game);
        if (buffer.Count > 20) buffer.RemoveAt(20);
    }

    private void AddStint(CardGameInput game, int played)
    {
        if (_stints.Count == 0 || _stints[^1].FranchiseId != game.FranchiseId)
        {
            _stints.Add(new(_stints.Count + 1, game.FranchiseId,
                CardCalculationEngine.Freeze(new[] { game.TeamSeasonId }), game.GameDate, game.GameDate, 1, played));
            return;
        }
        var previous = _stints[^1];
        _stints[^1] = previous with
        {
            TeamSeasonIds = CardCalculationEngine.Freeze(previous.TeamSeasonIds.Append(game.TeamSeasonId).Distinct().Order()),
            LastObservedDate = game.GameDate,
            GamesObserved = previous.GamesObserved + 1,
            GamesPlayed = previous.GamesPlayed + played
        };
    }

    private sealed class HalfTotals
    {
        private readonly Dictionary<string, MetricTotals> _metrics;
        private readonly Dictionary<string, RatioTotals> _shooting;
        private readonly Dictionary<string, RatioTotals> _ratios;
        private readonly HashSet<CardIssue> _issues = new();

        internal HalfTotals(CardScopeSummary shape)
        {
            _metrics = shape.Metrics.ToDictionary(pair => pair.Key, pair => new MetricTotals(
                pair.Key is "minutesPlayed" or "rosterMinutesPlayed"));
            _shooting = shape.Shooting.ToDictionary(pair => pair.Key, _ => new RatioTotals());
            _ratios = shape.Ratios.ToDictionary(pair => pair.Key, _ => new RatioTotals());
        }

        internal void Add(CardScopeSummary half)
        {
            foreach (var pair in half.Metrics) _metrics[pair.Key].Add(pair.Value);
            foreach (var pair in half.Shooting) _shooting[pair.Key].Add(pair.Value.Raw);
            foreach (var pair in half.Ratios) _ratios[pair.Key].Add(pair.Value);
            _issues.UnionWith(half.Issues);
        }

        internal CardScopeSummary Build(CardScope scope, CardScopeSummary? prior, int playedCount, int unknownCount)
        {
            var metrics = _metrics.ToDictionary(pair => pair.Key, pair => pair.Value.Build());
            var ratios = _ratios.ToDictionary(pair => pair.Key, pair => pair.Value.Build());
            var shooting = new Dictionary<string, CardShootingSummary>(StringComparer.Ordinal);
            foreach (var pair in _shooting)
            {
                var raw = pair.Value.Build();
                var annual = prior?.Shooting[pair.Key].Raw.Value;
                decimal? smoothed = null;
                string? reason = null;
                var annualOnly = false;
                if (!annual.HasValue) reason = "annual_reference_unavailable";
                else if (raw.ValidGames == 0 && (playedCount > 0 || unknownCount > 0))
                    reason = "current_shooting_unavailable";
                else
                {
                    var attempts = raw.WeightedDenominator ?? 0m;
                    smoothed = ((raw.WeightedNumerator ?? 0m) + CardCalculationProfile.ShotPriorAttempts * annual.Value)
                        / (attempts + CardCalculationProfile.ShotPriorAttempts);
                    annualOnly = attempts == 0;
                }
                shooting.Add(pair.Key, new(raw, smoothed, annual, annualOnly, reason,
                    CardCalculationProfile.ShotPriorAttempts));
            }
            return new(scope, CardCalculationEngine.Freeze(metrics), CardCalculationEngine.Freeze(shooting),
                CardCalculationEngine.Freeze(ratios), CardCalculationEngine.Issues(_issues));
        }
    }

    private sealed class MetricTotals(bool preserveFractionalOrder)
    {
        private int _valid;
        private int _missing;
        private decimal _total;
        private readonly List<decimal>? _fractional = preserveFractionalOrder ? new() : null;

        internal void Add(CardMetricSummary value)
        {
            _valid += value.ValidGames;
            _missing += value.MissingGames;
            if (!value.Total.HasValue) return;
            if (_fractional is not null) _fractional.Add(value.Total.Value);
            else _total += value.Total.Value;
        }

        internal CardMetricSummary Build()
        {
            if (_valid == 0) return new(null, null, 0, _missing, null, null, 0m, null);
            // seconds/60m may repeat at decimal precision. Summing a carried chronological total
            // changes the final digits, so only these compact primitives are folded newest-first.
            // No old raw game is read, projected or re-aggregated for other season metrics.
            var total = _fractional is null ? _total : _fractional.AsEnumerable().Reverse().Sum();
            return new(total, total / _valid, _valid, _missing, total, total / _valid, _valid, _valid);
        }
    }

    private sealed class RatioTotals
    {
        private int _valid;
        private int _missing;
        private decimal _numerator;
        private decimal _denominator;

        internal void Add(CardRatioSummary value)
        {
            _valid += value.ValidGames;
            _missing += value.MissingGames;
            _numerator += value.Numerator ?? 0m;
            _denominator += value.Denominator ?? 0m;
        }

        internal CardRatioSummary Build()
        {
            if (_valid == 0) return new(null, null, null, null, null, null, 0, _missing);
            decimal? ratio = _denominator == 0 ? null : _numerator / _denominator;
            return new(ratio, ratio, _numerator, _denominator, _numerator, _denominator, _valid, _missing);
        }
    }
}
