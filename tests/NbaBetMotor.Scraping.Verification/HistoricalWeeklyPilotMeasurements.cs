using System.Data.Common;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Diagnostics;

/// <summary>
/// Counts EF command starts, not individual statements, returned rows, parameter bytes or network traffic.
/// Failed attempts count as attempted work as well. Measurement phases run sequentially.
/// </summary>
internal sealed partial class WeeklyPilotMeasurements : DbCommandInterceptor
{
    private readonly object _gate = new();
    private long _commands, _selects, _writes, _other, _readers, _scalars, _nonQueries, _sqlBytes;

    public void Reset()
    {
        lock (_gate)
            _commands = _selects = _writes = _other = _readers = _scalars = _nonQueries = _sqlBytes = 0;
    }

    public WeeklyPilotCommandCounts Snapshot()
    {
        lock (_gate)
            return new(_commands, _selects, _writes, _other, _readers, _scalars, _nonQueries, _sqlBytes);
    }

    public async Task<WeeklyPilotPhase<T>> MeasureAsync<T>(string name, Func<Task<T>> operation)
    {
        Reset();
        var timer = Stopwatch.StartNew();
        var value = await operation();
        timer.Stop();
        return new(name, timer.Elapsed.TotalMilliseconds, Snapshot(), value);
    }

    public async Task<WeeklyPilotPhase> MeasureAsync(string name, Func<Task> operation)
    {
        Reset();
        var timer = Stopwatch.StartNew();
        await operation();
        timer.Stop();
        return new(name, timer.Elapsed.TotalMilliseconds, Snapshot());
    }

    private void Count(DbCommand command, string execution)
    {
        var verb = LeadingVerb().Match(command.CommandText).Groups["verb"].Value.ToUpperInvariant();
        lock (_gate)
        {
            _commands++;
            _sqlBytes += Encoding.UTF8.GetByteCount(command.CommandText);
            switch (verb)
            {
                case "SELECT": _selects++; break;
                case "INSERT": case "UPDATE": case "DELETE": case "MERGE": _writes++; break;
                default: _other++; break;
            }
            switch (execution)
            {
                case "reader": _readers++; break;
                case "scalar": _scalars++; break;
                default: _nonQueries++; break;
            }
        }
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData,
        InterceptionResult<DbDataReader> result) { Count(command, "reader"); return result; }
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken token = default)
    { Count(command, "reader"); return ValueTask.FromResult(result); }
    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData,
        InterceptionResult<int> result) { Count(command, "nonquery"); return result; }
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<int> result, CancellationToken token = default)
    { Count(command, "nonquery"); return ValueTask.FromResult(result); }
    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData,
        InterceptionResult<object> result) { Count(command, "scalar"); return result; }
    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<object> result, CancellationToken token = default)
    { Count(command, "scalar"); return ValueTask.FromResult(result); }

    [GeneratedRegex(@"\A(?:\s|--[^\n]*(?:\n|$)|/\*[\s\S]*?\*/)*(?<verb>[A-Za-z]+)")]
    private static partial Regex LeadingVerb();
}

internal sealed record WeeklyPilotCommandCounts(long Commands, long SelectCommands, long WriteCommands,
    long OtherCommands, long ReaderCommands, long ScalarCommands, long NonQueryCommands, long CommandTextUtf8Bytes);
internal sealed record WeeklyPilotPhase(string Name, double ElapsedMilliseconds, WeeklyPilotCommandCounts Commands);
internal sealed record WeeklyPilotPhase<T>(string Name, double ElapsedMilliseconds, WeeklyPilotCommandCounts Commands, T Value);
