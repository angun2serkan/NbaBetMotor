using System.Diagnostics;

/// <summary>
/// Sequential phase measurements for a fresh worker process. Heap/RSS are sampled lower bounds,
/// not exact peaks or PostgreSQL server memory. No forced collection or cache flush is performed.
/// Sampling and command-counter overhead is included equally in the measured workloads.
/// </summary>
internal sealed class MonthlyScaleMeasurements(WeeklyPilotMeasurements commands, int samplingIntervalMilliseconds = 50)
{
    public async Task<MonthlyScalePhase> MeasureAsync(string name, Func<Task> operation)
    {
        if (samplingIntervalMilliseconds is < 10 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(samplingIntervalMilliseconds));
        commands.Reset();
        var allocationStart = GC.GetTotalAllocatedBytes(precise: true);
        var collections = Enumerable.Range(0, 3).Select(GC.CollectionCount).ToArray();
        await using var samples = new MemorySamples(samplingIntervalMilliseconds);
        var timer = Stopwatch.StartNew();
        try
        {
            await operation();
            timer.Stop();
            await samples.StopAsync();
            var memory = samples.Result(GC.GetTotalAllocatedBytes(precise: true) - allocationStart,
                GC.CollectionCount(0) - collections[0], GC.CollectionCount(1) - collections[1],
                GC.CollectionCount(2) - collections[2]);
            return new(name, timer.Elapsed.TotalMilliseconds, commands.Snapshot(), memory);
        }
        finally
        {
            timer.Stop();
            await samples.StopAsync();
        }
    }

    private sealed class MemorySamples : IAsyncDisposable
    {
        private readonly object _gate = new();
        private readonly Process _process = Process.GetCurrentProcess();
        private readonly Timer _timer;
        private readonly int _interval;
        private long _managedStart, _managedEnd, _managedPeak;
        private long? _workingStart, _workingEnd, _workingPeak;
        private int _sampleCount, _workingFailures;
        private Task? _stopTask;

        public MemorySamples(int interval)
        {
            _interval = interval;
            Sample();
            _managedStart = _managedEnd;
            _workingStart = _workingEnd;
            _timer = new Timer(_ => Sample(), null, interval, interval);
        }

        private void Sample()
        {
            lock (_gate)
            {
                _managedEnd = GC.GetTotalMemory(forceFullCollection: false);
                _managedPeak = Math.Max(_managedPeak, _managedEnd);
                try
                {
                    _process.Refresh();
                    var bytes = _process.WorkingSet64;
                    _workingEnd = bytes > 0 ? bytes : null;
                    if (_workingEnd.HasValue) _workingPeak = Math.Max(_workingPeak ?? 0, _workingEnd.Value);
                    else _workingFailures++;
                }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception
                    or PlatformNotSupportedException or NotSupportedException)
                {
                    _workingEnd = null;
                    _workingFailures++;
                }
                _sampleCount++;
            }
        }

        public Task StopAsync()
        {
            lock (_gate) return _stopTask ??= StopCoreAsync();
        }

        private async Task StopCoreAsync()
        {
            await _timer.DisposeAsync();
            Sample();
        }

        public MonthlyScaleMemory Result(long allocatedBytes, int gen0, int gen1, int gen2)
        {
            lock (_gate)
            {
                long? lifetimePeak;
                try
                {
                    _process.Refresh();
                    var bytes = _process.PeakWorkingSet64;
                    lifetimePeak = bytes > 0 ? bytes : null;
                }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception
                    or PlatformNotSupportedException or NotSupportedException) { lifetimePeak = null; }
                return new(allocatedBytes, _managedStart, _managedEnd, _managedPeak, _workingStart,
                    _workingEnd, _workingPeak, lifetimePeak, gen0, gen1, gen2,
                    _sampleCount, _interval, _workingFailures);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await StopAsync();
            _process.Dispose();
        }
    }
}

internal sealed record MonthlyScalePhase(string Name, double ElapsedMilliseconds,
    WeeklyPilotCommandCounts Commands, MonthlyScaleMemory Memory);
internal sealed record MonthlyScaleMemory(long AllocatedBytes, long ManagedHeapAtStartBytes,
    long ManagedHeapAtEndBytes, long SampledManagedHeapPeakBytes, long? WorkingSetAtStartBytes,
    long? WorkingSetAtEndBytes, long? SampledWorkingSetPeakBytes, long? ProcessLifetimePeakWorkingSetAtEndBytes,
    int Gen0Collections, int Gen1Collections, int Gen2Collections, int SampleCount,
    int SamplingIntervalMilliseconds, int WorkingSetReadFailures);
