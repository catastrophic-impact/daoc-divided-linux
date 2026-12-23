using System.Diagnostics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests;

[TestFixture]
public class UT_RealmExchangeTiming
{
    private static long At(int ms) => Stopwatch.Frequency + Stopwatch.Frequency * ms / 1000;

    [Test]
    public void DisabledAndFastTransactionsStaySilent()
    {
        var disabled = new ExchangeTiming(0);
        Assert.That(disabled.Now(), Is.Zero);
        Assert.That(disabled.Report("buy", 1, At(500)), Is.Null);
        var fast = new ExchangeTiming(At(0)) { DatabaseEntered = At(5) };
        Assert.That(fast.Report("list", 1, At(99)), Is.Null);
    }

    [Test, SetCulture("fr-FR")]
    public void SlowPurchaseSeparatesLockWaitsFromSave()
    {
        var timing = new ExchangeTiming(At(0))
        {
            ExchangeEntered = At(10), MoneyEntered = At(30), DatabaseEntered = At(70),
            SaveStart = At(75), SaveEnd = At(90)
        };
        Assert.That(timing.Report("buy", 42, At(100)), Is.EqualTo(
            "BOT_EXCHANGE_SLOW op=buy id=42 totalMs=100.00 exchangeWaitMs=10.00 moneyWaitMs=20.00 dbWaitMs=40.00 saveMs=15.00 saveReturned=True"));
    }

    [Test]
    public void ListingDistinguishesValidationExitFromInterruptedSave()
    {
        var timing = new ExchangeTiming(At(0))
        {
            ExchangeEntered = At(1), MoneyEntered = At(1), DatabaseEntered = At(151)
        };
        Assert.That(timing.Report("list", 5, At(200)), Does.Contain("moneyWaitMs=0.00 dbWaitMs=150.00 saveMs=0.00 saveReturned=False"));
        timing.SaveStart = At(160);
        Assert.That(timing.Report("list", 5, At(200)), Does.Contain("saveMs=40.00 saveReturned=False"));
    }
}
