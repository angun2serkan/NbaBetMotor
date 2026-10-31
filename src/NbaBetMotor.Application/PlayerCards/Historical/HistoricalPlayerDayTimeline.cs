namespace NbaBetMotor.Application.PlayerCards.Historical;

/// <summary>
/// Advances one frozen season without re-reading or re-projecting its earlier observations.
/// A date enters the history only when it is strictly before the requested match day.
/// </summary>
public sealed class HistoricalPlayerDayTimeline
{
    private readonly HistoricalCalculationInput _input;
    private readonly CardGameInput[] _observations;
    private readonly HistoricalSourceGame[] _games;
    private readonly Dictionary<long, HistoricalAnnualReference> _references;
    private readonly Dictionary<long, HistoricalPlayerDayAccumulator> _players = new();
    private int _nextObservation;
    private int _nextGame;
    private bool _faulted;
    private DateOnly? _lastDate;
    private HistoricalCalculatedDay? _lastResult;

    public HistoricalPlayerDayTimeline(HistoricalCalculationInput input)
    {
        HistoricalCalculationRules.ValidateInput(input);
        // Preserve the constructor's frozen envelope even if the caller supplied mutable lists.
        var sourceGames = input.Source.Games.Select(game => game with
        { RosterPlayerIds = Array.AsReadOnly(game.RosterPlayerIds.ToArray()) }).ToArray();
        _input = input with
        {
            Source = input.Source with { Games = Array.AsReadOnly(sourceGames) },
            References = Array.AsReadOnly(input.References.ToArray()),
            Observations = Array.AsReadOnly(input.Observations.ToArray())
        };
        _references = _input.References.ToDictionary(reference => reference.PlayerId);
        _observations = _input.Observations.OrderBy(game => game.GameDate).ThenBy(game => game.GameId)
            .ThenBy(game => game.PlayerId).ToArray();
        _games = _input.Source.Games.OrderBy(game => game.GameDate).ThenBy(game => game.GameId).ToArray();
        foreach (var playerId in _references.Keys) AddPlayer(playerId);
    }

    /// <summary>Each included frozen player/game observation is projected at most once by this timeline.</summary>
    public int ProcessedObservationCount => _nextObservation;

    public HistoricalCalculatedDay AdvanceTo(DateOnly asOfDateExclusive)
    {
        HistoricalCalculationRules.ValidateDay(_input, asOfDateExclusive);
        if (_lastDate.HasValue && asOfDateExclusive < _lastDate.Value)
            throw new ArgumentException("Historical timelines can only advance chronologically.", nameof(asOfDateExclusive));
        if (_lastDate == asOfDateExclusive) return _lastResult!;
        if (_faulted)
            throw new InvalidOperationException("This historical timeline must be reconstructed after a failed advance.");

        var end = _nextObservation;
        while (end < _observations.Length && _observations[end].GameDate < asOfDateExclusive) end++;
        // Check the whole incoming date group before changing state. A future ambiguous date does not
        // invalidate earlier days, and GameId must never stand in for an unknown intra-day order.
        if (_observations.Skip(_nextObservation).Take(end - _nextObservation)
            .GroupBy(game => (game.PlayerId, game.GameDate)).Any(group => group.Count() > 1))
            throw new ArgumentException("Multiple games on one player/source date have no unambiguous recency order.",
                nameof(asOfDateExclusive));

        // Scope validation and projection can reject malformed periods. Do that before changing
        // the known player universe or any cumulative state.
        var projected = _observations.Skip(_nextObservation).Take(end - _nextObservation)
            .Select(ScopeProjector.Project).ToArray();
        try
        {
            while (_nextGame < _games.Length && _games[_nextGame].GameDate < asOfDateExclusive)
            {
                foreach (var playerId in _games[_nextGame].RosterPlayerIds) AddPlayer(playerId);
                _nextGame++;
            }
            foreach (var game in projected)
            {
                AddPlayer(game.Source.PlayerId).Add(game);
                _nextObservation++;
            }

            var values = _players.OrderBy(pair => pair.Key)
                .Select(pair => pair.Value.Build(asOfDateExclusive)).ToArray();
            var result = HistoricalCalculationRules.Wrap(_input, asOfDateExclusive, values);
            _lastDate = asOfDateExclusive;
            _lastResult = result;
            return result;
        }
        catch
        {
            // Never let an unexpected arithmetic failure expose partially advanced in-memory
            // state as a later successful day. Previously returned immutable days stay usable.
            _faulted = true;
            throw;
        }
    }

    private HistoricalPlayerDayAccumulator AddPlayer(long playerId)
    {
        if (_players.TryGetValue(playerId, out var existing)) return existing;
        _references.TryGetValue(playerId, out var reference);
        var added = new HistoricalPlayerDayAccumulator(playerId, _input.Source.SeasonEndYear, reference?.Value);
        _players.Add(playerId, added);
        return added;
    }
}
