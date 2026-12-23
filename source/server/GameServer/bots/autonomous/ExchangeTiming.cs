using System;
using System.Diagnostics;

namespace DOL.GS;

/// <summary>Monotonic timestamps for one autonomous trade. Save includes the whole persistence
/// call (including ledger work for purchases), not just time executing SQL.</summary>
public struct ExchangeTiming(long start)
{
    private readonly long _start = start;
    public long ExchangeEntered, MoneyEntered, DatabaseEntered, SaveStart, SaveEnd;

    public readonly long Now() => _start == 0 ? 0 : Stopwatch.GetTimestamp();

    public readonly string Report(string operation, long botId, long end)
    {
        if (_start == 0 || DatabaseEntered == 0 || Stopwatch.GetElapsedTime(_start, end).TotalMilliseconds < 100)
            return null;

        static double Ms(long from, long to) => Stopwatch.GetElapsedTime(from, to).TotalMilliseconds;
        // A transaction can exit during validation or throw while saving.
        double save = SaveStart == 0 ? 0 : Ms(SaveStart, SaveEnd == 0 ? end : SaveEnd);
        return FormattableString.Invariant($"BOT_EXCHANGE_SLOW op={operation} id={botId} totalMs={Ms(_start, end):F2} exchangeWaitMs={Ms(_start, ExchangeEntered):F2} moneyWaitMs={Ms(ExchangeEntered, MoneyEntered):F2} dbWaitMs={Ms(MoneyEntered, DatabaseEntered):F2} saveMs={save:F2} saveReturned={SaveEnd != 0}");
    }
}
