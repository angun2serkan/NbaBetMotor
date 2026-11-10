using System.Numerics;

namespace NbaBetMotor.Infrastructure.Models;

internal static class SecondHalfMinutesAllocation
{
    private const int TeamBudgetSeconds = 7200;
    private const int PlayerLimitSeconds = 1440;
    internal const int MinimumPlayers = TeamBudgetSeconds / PlayerLimitSeconds;
    private const int DecimalPlaces = 28;
    private static readonly BigInteger Second = BigInteger.Pow(10, DecimalPlaces);
    private static readonly BigInteger PlayerLimit = PlayerLimitSeconds * Second;

    internal static IReadOnlyDictionary<long, int>? Allocate(IReadOnlyDictionary<long, decimal> rawSeconds)
    {
        ArgumentNullException.ThrowIfNull(rawSeconds);
        if (rawSeconds.Count < MinimumPlayers) return null;

        var scores = rawSeconds.OrderBy(p => p.Key).Select(p => (PlayerId: p.Key, Score: Scale(p.Value))).ToArray();
        // The least-squares projection is Clamp(score - shift, 0, limit). As the shift descends,
        // each player's seconds increase only between their score and their score minus the limit.
        var breakpoints = scores.SelectMany(p => new[] { (Shift: p.Score, Delta: 1), (Shift: p.Score - PlayerLimit, Delta: -1) })
            .GroupBy(point => point.Shift).OrderByDescending(group => group.Key);
        var active = 0;
        var previousShift = BigInteger.Zero;
        var remaining = TeamBudgetSeconds * Second;
        foreach (var breakpoint in breakpoints)
        {
            var capacity = active * (previousShift - breakpoint.Key);
            if (active > 0 && remaining <= capacity)
            {
                var shiftNumerator = active * previousShift - remaining;
                return Round(scores, shiftNumerator, active);
            }

            remaining -= capacity;
            active += breakpoint.Sum(point => point.Delta);
            previousShift = breakpoint.Key;
        }

        throw new InvalidOperationException("The eligible players could not be allocated the team budget.");
    }

    private static IReadOnlyDictionary<long, int> Round((long PlayerId, BigInteger Score)[] scores,
        BigInteger shiftNumerator, int shiftDenominator)
    {
        var secondDenominator = Second * shiftDenominator;
        var cap = PlayerLimit * shiftDenominator;
        var floors = scores.Select(p =>
        {
            var projected = BigInteger.Clamp(p.Score * shiftDenominator - shiftNumerator, BigInteger.Zero, cap);
            var seconds = (int)BigInteger.DivRem(projected, secondDenominator, out var fraction);
            return (p.PlayerId, Seconds: seconds, Fraction: fraction);
        }).ToArray();

        // Give leftover seconds to the largest fractional parts of the projected values.
        var extra = floors.OrderByDescending(p => p.Fraction).ThenBy(p => p.PlayerId)
            .Take(TeamBudgetSeconds - floors.Sum(p => p.Seconds)).Select(p => p.PlayerId).ToHashSet();
        return floors.ToDictionary(p => p.PlayerId, p => p.Seconds + (extra.Contains(p.PlayerId) ? 1 : 0));
    }

    private static BigInteger Scale(decimal value)
    {
        // Keep the decimal inputs and the fractional tie-breaks exact, including sub-second priors.
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(value, bits);
        var magnitude = ((BigInteger)(uint)bits[2] << 64) | ((BigInteger)(uint)bits[1] << 32) | (uint)bits[0];
        var places = (bits[3] >> 16) & 0xff;
        var scaled = magnitude * BigInteger.Pow(10, DecimalPlaces - places);
        return bits[3] < 0 ? -scaled : scaled;
    }
}
