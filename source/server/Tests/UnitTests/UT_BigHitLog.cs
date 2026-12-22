using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>DR-031: a single hit of 1,000 or more on a player is logged with what dealt it.</summary>
    [TestFixture, NonParallelizable]
    public class UT_BigHitLog
    {
        private static readonly IObjectDatabase Empty = DispatchProxy.Create<IObjectDatabase, UT_UnobservedConcentration.EmptyReads>();
        private sealed class Server : GameServer { protected override IObjectDatabase DataBaseImpl => Empty; }
        private GameServer _previous;

        [SetUp] public void SetUp() { _previous = GameServer.Instance; GameServer.LoadTestDouble((Server) RuntimeHelpers.GetUninitializedObject(typeof(Server))); }
        [TearDown] public void TearDown() => GameServer.LoadTestDouble(_previous);

        private static T Blank<T>() => (T) RuntimeHelpers.GetUninitializedObject(typeof(T));

        [TestCase(900, 99, false)]
        [TestCase(900, 100, true)]
        [TestCase(1459, 0, true)]
        public void PlayerTargetsAtTheThresholdAreLogged(int damage, int critical, bool logged)
        {
            AttackData ad = new() { Attacker = Blank<GamePlayer>(), Target = Blank<GamePlayer>(), Damage = damage, CriticalDamage = critical };
            Assert.That(BigHitLog.ShouldLog(ad), Is.EqualTo(logged));
        }

        [Test]
        public void HitsOnMonstersAreNotLogged()
        {
            AttackData ad = new() { Attacker = Blank<GamePlayer>(), Target = Blank<GameNPC>(), Damage = 5000 };
            Assert.That(BigHitLog.ShouldLog(ad), Is.False);
        }
    }
}
