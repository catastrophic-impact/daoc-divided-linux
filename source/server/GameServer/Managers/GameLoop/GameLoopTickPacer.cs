using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using DOL.Logging;

namespace DOL.GS
{
    public sealed class GameLoopTickPacer
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private const bool DYNAMIC_BUSY_WAIT_THRESHOLD = true;

        private readonly double _tickDurationMs;
        private readonly long _tickDurationTicks;
        private readonly double _maxTickAdvanceMs;
        private bool _running;
        private Thread _busyWaitThresholdThread;
        private int _estimatedSleepOvershootMs;
        private long _estimatedSleepOvershootTicks;

        private double _gameLoopTimeMs;
        private long _nextTickDeadlineTicks;
        private Stopwatch _stopwatch;

        public GameLoopTickPacerStats Stats { get; private set; }

        public GameLoopTickPacer(double tickDurationMs, double maxTickAdvanceMs = 0)
        {
            if (tickDurationMs <= 0)
                throw new ArgumentOutOfRangeException(nameof(tickDurationMs), "Tick duration must be a positive value.");

            _tickDurationMs = tickDurationMs;
            _maxTickAdvanceMs = maxTickAdvanceMs;
            _tickDurationTicks = (long) (_tickDurationMs * Stopwatch.Frequency / 1000.0);
        }

        public void Start()
        {
            if (_running)
                return;

            _running = true;

            if (DYNAMIC_BUSY_WAIT_THRESHOLD && Environment.ProcessorCount > 1)
            {
                _busyWaitThresholdThread = new(new ThreadStart(UpdateBusyWaitThreshold))
                {
                    Name = $"{GameLoop.THREAD_NAME}_BusyWaitThreshold",
                    Priority = ThreadPriority.AboveNormal,
                    IsBackground = true
                };
                _busyWaitThresholdThread.Start();
            }

            Stats = new([60000, 30000, 10000], 1000.0 / _tickDurationMs);
            _stopwatch = Stopwatch.StartNew();
            _nextTickDeadlineTicks = _stopwatch.ElapsedTicks + _tickDurationTicks;
        }

        public void Stop()
        {
            if (_busyWaitThresholdThread == null)
                return;

            _running = false;

            if (_busyWaitThresholdThread != Thread.CurrentThread && _busyWaitThresholdThread.IsAlive)
                _busyWaitThresholdThread.Interrupt(); // This thread sleeps for a long time, let's not wait for it to finish.

            _busyWaitThresholdThread = null;
        }

        public long WaitForNextTick()
        {
            long currentTicks = _stopwatch.ElapsedTicks;
            long ticksUntilDeadline = _nextTickDeadlineTicks - currentTicks;

            // Only sleep if enough time remains that the OS overshoot won't carry us past the deadline.
            if (ticksUntilDeadline >= _estimatedSleepOvershootTicks)
            {
                int sleepDurationMs = (int) (ticksUntilDeadline * 1000.0 / Stopwatch.Frequency) - _estimatedSleepOvershootMs;

                if (sleepDurationMs > 0)
                    Thread.Sleep(sleepDurationMs);
            }

            while (_stopwatch.ElapsedTicks < _nextTickDeadlineTicks)
                Thread.SpinWait(10);

            currentTicks = _stopwatch.ElapsedTicks;

            // Drop the missed frames if this tick took longer than intended: no extra ticks are run to catch up.
            // DR-526: the time those frames stood for is still added to the game clock (up to the cap), so a busy server
            // runs fewer ticks per second but its casts, swings, pulses and durations keep real length.
            double lateMs = 0;

            if (currentTicks - _nextTickDeadlineTicks >= _tickDurationTicks)
            {
                lateMs = (currentTicks - _nextTickDeadlineTicks) * 1000.0 / Stopwatch.Frequency;
                _nextTickDeadlineTicks = currentTicks + _tickDurationTicks;
            }
            else
                _nextTickDeadlineTicks += _tickDurationTicks;

            _gameLoopTimeMs += TickAdvanceMs(_tickDurationMs, lateMs, _maxTickAdvanceMs);

            // Record tick using real elapsed time.
            double _realElapsedTimeMs = _stopwatch.ElapsedTicks * 1000.0 / Stopwatch.Frequency;
            Stats.RecordTick(_realElapsedTimeMs);

            return (long) _gameLoopTimeMs;
        }

        /// <summary>
        /// How far the game clock moves for one tick. A tick on schedule (or late by less than a tick, which the next deadline
        /// makes up) moves it one tick length. A tick whose missed frames were dropped moves it by the real time that passed,
        /// but never more than <paramref name="maxTickAdvanceMs"/>, so a long stall (GC, a debugger, a sleeping PC) cannot
        /// make every timer in the game fire at once. A cap at or under one tick length gives the old fixed-step clock,
        /// which runs slow whenever ticks overrun. Pure.
        /// </summary>
        public static double TickAdvanceMs(double tickDurationMs, double lateMs, double maxTickAdvanceMs)
        {
            if (lateMs <= 0 || maxTickAdvanceMs <= tickDurationMs)
                return tickDurationMs;

            return Math.Min(tickDurationMs + lateMs, maxTickAdvanceMs);
        }

        private void UpdateBusyWaitThreshold()
        {
            // Periodically measures how much Thread.Sleep(1) overshoots on this machine/OS.

            const int MAX_ITERATIONS = 10;
            const int SLEEP_FOR_MS = 1;
            const int RECALIBRATION_INTERVAL_MS = 10000;

            Stopwatch stopwatch = new();
            stopwatch.Start();

            try
            {
                while (Volatile.Read(ref _running))
                {
                    double start;
                    double sleepOvershootMs;
                    double maxOversleepMs = 0;

                    for (int i = 0; i < MAX_ITERATIONS; i++)
                    {
                        start = stopwatch.Elapsed.TotalMilliseconds;
                        Thread.Sleep(SLEEP_FOR_MS);
                        sleepOvershootMs = stopwatch.Elapsed.TotalMilliseconds - start - SLEEP_FOR_MS;

                        if (maxOversleepMs < sleepOvershootMs)
                            maxOversleepMs = sleepOvershootMs;
                    }

                    _estimatedSleepOvershootMs = (int) Math.Max(0, Math.Ceiling(maxOversleepMs));
                    _estimatedSleepOvershootTicks = (long) (_estimatedSleepOvershootMs * Stopwatch.Frequency / 1000.0);
                    Thread.Sleep(RECALIBRATION_INTERVAL_MS);
                }
            }
            catch (ThreadInterruptedException)
            {
                if (log.IsWarnEnabled)
                    log.Warn($"Thread \"{Thread.CurrentThread.Name}\" was interrupted");
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Critical error encountered in {nameof(GameLoopTickPacer)}: {e}");
            }

            if (log.IsInfoEnabled)
                log.Info($"Thread \"{Thread.CurrentThread.Name}\" is stopping");
        }
    }
}
