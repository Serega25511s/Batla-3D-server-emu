using System.Diagnostics;
using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private sealed class LoopStageStats
    {
        public long Calls;

        public long TotalTicks;

        public long MaximumTicks;

        public void Record(long ticks)
        {
            Calls++;
            TotalTicks += ticks;
            if (ticks > MaximumTicks)
            {
                MaximumTicks = ticks;
            }
        }

        public void Reset()
        {
            Calls = 0;
            TotalTicks = 0;
            MaximumTicks = 0;
        }
    }

    private readonly Dictionary<string, LoopStageStats> _loopStages =
        new(StringComparer.Ordinal);

    private long _loopIterations;

    private long _loopBusyTicks;

    private long _loopPreviousIterationTicks;

    private long _loopWorstGapTicks;

    private double _loopWindowStartedAtServerSeconds;

    private void RecordLoopIteration()
    {
        _loopIterations++;
        var now = Stopwatch.GetTimestamp();
        if (_loopPreviousIterationTicks > 0)
        {
            var gap = now - _loopPreviousIterationTicks;
            if (gap > _loopWorstGapTicks)
            {
                _loopWorstGapTicks = gap;
            }
        }

        _loopPreviousIterationTicks = now;
    }

    private void RecordLoopStage(string stage, long ticks)
    {
        if (!_loopStages.TryGetValue(stage, out var stats))
        {
            stats = new LoopStageStats();
            _loopStages[stage] = stats;
        }

        stats.Record(ticks);
        _loopBusyTicks += ticks;
    }

    private void TickLoopTelemetry(NetServer server)
    {
        _ = server;
        var options = this.options.Gameplay.Tuning;
        if (!options.LoopTelemetryEnabled)
        {
            return;
        }

        var now = _gameClock.Elapsed.TotalSeconds;
        if (_loopWindowStartedAtServerSeconds <= 0d)
        {
            _loopWindowStartedAtServerSeconds = now;
            return;
        }

        var window = now - _loopWindowStartedAtServerSeconds;
        if (window < options.LoopTelemetryIntervalSeconds)
        {
            return;
        }

        _loopWindowStartedAtServerSeconds = now;
        var iterations = _loopIterations;
        if (iterations <= 0)
        {
            return;
        }

        var ticksPerMillisecond = Stopwatch.Frequency / 1000d;
        var busyMilliseconds = _loopBusyTicks / ticksPerMillisecond;
        var actualRate = iterations / window;

        var worst = _loopStages
            .Where(pair => pair.Value.Calls > 0)
            .OrderByDescending(pair => pair.Value.TotalTicks)
            .Take(3)
            .Select(pair => string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{0} {1:F2}ms avg {2:F3}ms peak {3:F2}ms",
                pair.Key,
                pair.Value.TotalTicks / ticksPerMillisecond,
                pair.Value.TotalTicks / ticksPerMillisecond / pair.Value.Calls,
                pair.Value.MaximumTicks / ticksPerMillisecond))
            .ToArray();

        logger.LogInformation(
            "Game loop over {Window:F1}s: {Rate:F1} iterations/s " +
            "({Iterations} total), mean gap {MeanGap:F2}ms, worst gap " +
            "{WorstGap:F1}ms, {Busy:F0}ms busy = {Load:F1}% of wall clock, " +
            "{Sessions} sessions in {Rooms} rooms | costliest: {Worst}",
            window,
            actualRate,
            iterations,
            window * 1000d / iterations,
            _loopWorstGapTicks / ticksPerMillisecond,
            busyMilliseconds,
            busyMilliseconds / (window * 1000d) * 100d,
            _sessions.Count,
            _roomRuntimes.Count,
            string.Join(" | ", worst));

        _loopIterations = 0;
        _loopBusyTicks = 0;
        _loopWorstGapTicks = 0;
        foreach (var stats in _loopStages.Values)
        {
            stats.Reset();
        }
    }
}
