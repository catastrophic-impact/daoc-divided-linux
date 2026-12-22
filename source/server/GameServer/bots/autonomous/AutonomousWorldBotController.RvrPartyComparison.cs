using System;

namespace DOL.GS;

public sealed partial class AutonomousWorldBotController
{
    // Fixed, process-lifetime counts. Emit the first sample, the first of each outcome and
    // a running total at most once a minute thereafter. No bot, group or target is retained.
    private sealed class PartySamples
    {
        public long Total, Same, Different, NoFocus, Openers, Withdrawals, Shared, NextLog, NextError;
    }

    private static readonly PartySamples[] RvrComparisons = [null, new(), new(), new()];

    private static GameLiving CompareRvrPartyChoice(GameBot bot, GameLiving[] choices, GameLiving actual)
    {
        int realm = (int)bot.Realm;
        if (realm <= 0 || realm >= RvrComparisons.Length) return actual;
        PartySamples samples = RvrComparisons[realm];
        long now = GameLoop.GameLoopTime;
        try
        {
            if (RvrPartyComparison.Evaluate(bot, choices, actual, now) is not { } result) return actual;
            GameLiving picked = RvrPartyTactics.Choose(bot, choices, actual, result, now);
            if (!BotDiagnostics.Enabled || !Log.IsInfoEnabled) return picked;
            string line;
            lock (samples)
            {
                samples.Total++;
                bool first = result.Focus == null ? ++samples.NoFocus == 1 :
                    result.Focus == actual ? ++samples.Same == 1 : ++samples.Different == 1;
                if (result.Opener != null) first |= ++samples.Openers == 1;
                if (result.Withdraw) first |= ++samples.Withdrawals == 1;
                if (result.Reports > 1) first |= ++samples.Shared == 1;
                if (!first && now < samples.NextLog) return picked;
                samples.NextLog = now + 60_000;
                line = $"RVR_BOT_PARTY_COMPARE realm={GlobalConstants.RealmToName(bot.Realm)} total={samples.Total} same={samples.Same} " +
                    $"different={samples.Different} noFocus={samples.NoFocus} shared={samples.Shared} " +
                    $"openers={samples.Openers} withdrawals={samples.Withdrawals} region={bot.CurrentRegionID} " +
                    $"bot={bot.DatabaseID} actual={actual.ObjectID} proposed={result.Focus?.ObjectID ?? 0} " +
                    $"active={RvrPartyTactics.Enabled} picked={picked.ObjectID} reports={result.Reports} opener={result.Opener?.ObjectID ?? 0} withdraw={result.Withdraw} " +
                    $"allies={result.Allies} enemies={result.Enemies}";
            }
            Log.Info(line);
            return picked;
        }
        catch (Exception ex)
        {
            // A comparison must never interrupt the ordinary engagement, even if the party changes mid-scan.
            lock (samples)
            {
                if (now < samples.NextError) return actual;
                samples.NextError = now + 60_000;
            }
            Log.Warn($"RVR_BOT_PARTY_COMPARE_ERROR realm={GlobalConstants.RealmToName(bot.Realm)} id={bot.DatabaseID}", ex);
            return actual;
        }
    }
}
