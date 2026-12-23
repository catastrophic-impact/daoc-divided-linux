using DOL.Events;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    public class UT_RelicCarrierEvents : RvrBotFixture
    {
        // Exercise the real registration, notification and custody check without a live inventory or world.
        private sealed class Relic : GameRelic
        {
            public int Drops { get; private set; }
            public int Handlers => GameEventMgr.Census(o => ReferenceEquals(o, this)).DetachedTargets;

            public void Take(GameLiving carrier)
            {
                typeof(GameRelic).GetProperty(nameof(CurrentCarrier))!.SetValue(this, carrier);
                SetHandlers(carrier, true);
            }

            public void Release()
            {
                SetHandlers(CurrentCarrier, false);
                typeof(GameRelic).GetProperty(nameof(CurrentCarrier))!.SetValue(this, null);
            }

            protected override void PlayerLoosesRelic(bool removeFromInventory)
            {
                Drops++;
                Release();
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void BotCanTakeTheRelicAndDropsExactlyOnceOnDeath(bool autonomous)
        {
            GameBot bot = autonomous ? RvrBotTestKit.Gamebot() : RvrBotTestKit.Companion();
            var relic = new Relic();
            try
            {
                relic.Take(bot);
                Assert.That(relic.Handlers, Is.EqualTo(1));
                GameEventMgr.Notify(GameLivingEvent.Dying, bot);
                Assert.That(relic.Drops, Is.EqualTo(1));
                Assert.That(relic.Handlers, Is.Zero);
                relic.DropFromCarrier(bot, "bot-removed");
                Assert.That(relic.Drops, Is.EqualTo(1));
            }
            finally
            {
                GameEventMgr.RemoveAllHandlersForObject(bot);
            }
        }

        [TestCase("quit")]
        [TestCase("linkdeath")]
        [TestCase("stealth")]
        [TestCase("dying")]
        public void HandoffDetachesBotAndPreservesPlayerEvents(string reason)
        {
            GameBot bot = RvrBotTestKit.Gamebot();
            GamePlayer player = RvrBotTestKit.RealPlayer();
            var relic = new Relic();
            try
            {
                relic.Take(bot);
                relic.Release();
                Assert.That(relic.Handlers, Is.Zero);
                relic.Take(player);
                Assert.That(relic.Handlers, Is.EqualTo(5), "Includes the inventory drop event.");
                GameEventMgr.Notify(GameLivingEvent.Dying, bot);
                Assert.That(relic.Drops, Is.Zero);
                GameEventMgr.Notify(reason switch
                {
                    "quit" => GamePlayerEvent.Quit,
                    "linkdeath" => GamePlayerEvent.Linkdeath,
                    "stealth" => GamePlayerEvent.StealthStateChanged,
                    _ => GameLivingEvent.Dying
                }, player);
                Assert.That(relic.Drops, Is.EqualTo(1));
                Assert.That(relic.Handlers, Is.Zero);
            }
            finally
            {
                GameEventMgr.RemoveAllHandlersForObject(bot);
                GameEventMgr.RemoveAllHandlersForObject(player);
            }
        }
    }
}
