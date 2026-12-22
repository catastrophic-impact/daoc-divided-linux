using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.RealmAbilities.Statics;
using DOL.GS.ServerRules;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// Live run 2026-10-22: deleted bots stayed in memory, held by monsters' last interrupter and remembered attack targets
    /// (and deleted monsters by the same fields of bots). <see cref="GameLiving.ForgetDeparted"/> drops those references.
    /// </summary>
    [TestFixture]
    public class UT_DepartedReferences
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // Game objects need a server with a database for their static setup (same double as UT_AutonomousBotRealmPointRewards).
        private sealed class TestServer : GameServer
        {
            protected override IServerRules ServerRulesImpl => new NormalServerRules();
            protected override IObjectDatabase DataBaseImpl => DispatchProxy.Create<IObjectDatabase, EmptyReadDatabase>();
        }

        public class EmptyReadDatabase : DispatchProxy
        {
            protected override object Invoke(MethodInfo method, object[] args)
            {
                Type result = method.ReturnType;
                if (result.IsGenericType && typeof(IEnumerable).IsAssignableFrom(result))
                    return Activator.CreateInstance(typeof(List<>).MakeGenericType(result.GetGenericArguments()[0]));
                return null;
            }
        }

        private GameServer _previousServer;

        [SetUp]
        public void SetUp()
        {
            _previousServer = GameServer.Instance;
            GameServer.LoadTestDouble((TestServer)RuntimeHelpers.GetUninitializedObject(typeof(TestServer)));
        }

        [TearDown]
        public void TearDown() => GameServer.LoadTestDouble(_previousServer);

        private static T Bare<T>(GameObject.eObjectState state) where T : GameObject
        {
            var obj = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            obj.ObjectState = state;
            if (obj is GameNPC)
                Field(typeof(GameNPC), "m_brains").SetValue(obj, new ArrayList());
            return obj;
        }

        private static FieldInfo Field(Type type, string name)
        {
            for (Type t = type; t != null; t = t.BaseType)
                if (t.GetField(name, Any | BindingFlags.DeclaredOnly) is FieldInfo field)
                    return field;
            return null;
        }

        [Test]
        public void OnlyAnObjectThatLeftTheWorldHasDeparted() => Assert.Multiple(() =>
        {
            Assert.That(GameLiving.HasDeparted(null), Is.False);
            Assert.That(GameLiving.HasDeparted(Bare<GameNPC>(GameObject.eObjectState.Active)), Is.False);
            Assert.That(GameLiving.HasDeparted(Bare<GameNPC>(GameObject.eObjectState.Deleted)), Is.True);
            Assert.That(GameLiving.HasDeparted(Bare<GameNPC>(GameObject.eObjectState.Inactive)), Is.True);
        });

        [Test]
        public void AMonsterForgetsADeletedBotItInterruptedOrAttacked()
        {
            GameNPC monster = Bare<GameNPC>(GameObject.eObjectState.Active);
            GameBot deleted = Bare<GameBot>(GameObject.eObjectState.Deleted);
            GameBot alive = Bare<GameBot>(GameObject.eObjectState.Active);
            Field(typeof(GameLiving), "XpGainersLock").SetValue(monster, new System.Threading.Lock());
            Field(typeof(GameLiving), "m_xpGainers").SetValue(monster, new Dictionary<GameLiving, double> { [deleted] = 10, [alive] = 5 });
            Field(typeof(GameObject), "_objectInRadiusCachesLock").SetValue(monster, new System.Threading.Lock());
            Field(typeof(GameObject), "_objectsInRadiusCaches").SetValue(monster, Field(typeof(GameObject), "_objectsInRadiusCaches").FieldType
                .GetConstructor(Type.EmptyTypes).Invoke(null));
            typeof(GameLiving).GetProperty("LastInterrupter").SetValue(monster, deleted);
            var action = (NpcAttackAction)RuntimeHelpers.GetUninitializedObject(typeof(NpcAttackAction));
            Field(typeof(AttackAction), "_target").SetValue(action, deleted);
            Field(typeof(NpcAttackAction), "_losCheckTarget").SetValue(action, deleted);

            monster.ForgetDeparted();
            action.ForgetDeparted();

            Assert.Multiple(() =>
            {
                Assert.That(monster.LastInterrupter, Is.Null);
                Assert.That(monster.XPGainers.Keys, Is.EquivalentTo(new GameLiving[] { deleted, alive }),
                    "a monster's damage credit decides XP and loot: it is never pruned");
                Assert.That(Field(typeof(AttackAction), "_target").GetValue(action), Is.Null);
                Assert.That(Field(typeof(NpcAttackAction), "_losCheckTarget").GetValue(action), Is.Null);
            });
        }

        [Test]
        public void ABotForgetsTheDamageOfDeletedMonstersOnly()
        {
            GameBot bot = Bare<GameBot>(GameObject.eObjectState.Active);
            GameNPC deletedMonster = Bare<GameNPC>(GameObject.eObjectState.Deleted);
            GameBot deletedBot = Bare<GameBot>(GameObject.eObjectState.Deleted);
            GameNPC liveMonster = Bare<GameNPC>(GameObject.eObjectState.Active);
            Field(typeof(GameLiving), "XpGainersLock").SetValue(bot, new System.Threading.Lock());
            Field(typeof(GameLiving), "m_xpGainers").SetValue(bot, new Dictionary<GameLiving, double>
                { [deletedMonster] = 10, [deletedBot] = 20, [liveMonster] = 5 });
            Field(typeof(GameObject), "_objectInRadiusCachesLock").SetValue(bot, new System.Threading.Lock());
            Field(typeof(GameObject), "_objectsInRadiusCaches").SetValue(bot, Field(typeof(GameObject), "_objectsInRadiusCaches").FieldType
                .GetConstructor(Type.EmptyTypes).Invoke(null));

            bot.ForgetDeparted();

            Assert.That(bot.XPGainers.Keys, Is.EquivalentTo(new GameLiving[] { deletedBot, liveMonster }),
                "a bot or player that hit it can still be owed realm points");
        }

        [Test]
        public void AMonsterStillInTheWorldIsKept()
        {
            GameNPC monster = Bare<GameNPC>(GameObject.eObjectState.Active);
            GameNPC other = Bare<GameNPC>(GameObject.eObjectState.Active);
            Field(typeof(GameLiving), "XpGainersLock").SetValue(monster, new System.Threading.Lock());
            Field(typeof(GameLiving), "m_xpGainers").SetValue(monster, new Dictionary<GameLiving, double>());
            Field(typeof(GameObject), "_objectInRadiusCachesLock").SetValue(monster, new System.Threading.Lock());
            Field(typeof(GameObject), "_objectsInRadiusCaches").SetValue(monster, Field(typeof(GameObject), "_objectsInRadiusCaches").FieldType
                .GetConstructor(Type.EmptyTypes).Invoke(null));
            typeof(GameLiving).GetProperty("LastInterrupter").SetValue(monster, other);
            typeof(GameLiving).GetProperty("InterruptTime").SetValue(monster, GameLoop.GameLoopTime + 60_000);

            monster.ForgetDeparted();

            Assert.That(monster.LastInterrupter, Is.SameAs(other), "an interrupt still running keeps its interrupter");
        }

        /// <summary>Port of OpenDAoC-Core 08c896ac0: an expired interrupt no longer holds its interrupter.</summary>
        [Test]
        public void AnExpiredInterruptForgetsItsInterrupter()
        {
            GameNPC monster = Bare<GameNPC>(GameObject.eObjectState.Active);
            GameNPC other = Bare<GameNPC>(GameObject.eObjectState.Active);
            Field(typeof(GameLiving), "XpGainersLock").SetValue(monster, new System.Threading.Lock());
            Field(typeof(GameLiving), "m_xpGainers").SetValue(monster, new Dictionary<GameLiving, double>());
            Field(typeof(GameObject), "_objectInRadiusCachesLock").SetValue(monster, new System.Threading.Lock());
            Field(typeof(GameObject), "_objectsInRadiusCaches").SetValue(monster, Field(typeof(GameObject), "_objectsInRadiusCaches").FieldType
                .GetConstructor(Type.EmptyTypes).Invoke(null));
            typeof(GameLiving).GetProperty("LastInterrupter").SetValue(monster, other);
            typeof(GameLiving).GetProperty("InterruptTime").SetValue(monster, GameLoop.GameLoopTime - 1);

            monster.ForgetDeparted();

            Assert.That(monster.LastInterrupter, Is.Null);
        }

        [TestCase(false, false, false)]
        [TestCase(true, false, true)]
        [TestCase(false, true, true)]
        public void SweepOnlyReleasesAnIdleAttack(bool attacking, bool requested, bool retained)
        {
            var owner = Bare<GameNPC>(GameObject.eObjectState.Active);
            var other = Bare<GameNPC>(GameObject.eObjectState.Active);
            var component = new AttackComponent(owner) { AttackState = attacking };
            var weapon = new WeaponAction(owner, other, null, null, 1, 1000, null);
            component.weaponAction = weapon;
            var startTarget = Field(typeof(AttackComponent), "_startAttackTarget");
            startTarget.SetValue(component, other);
            Field(typeof(AttackComponent), "_startAttackRequested").SetValue(component, requested);

            component.ForgetDeparted();

            Assert.That(startTarget.GetValue(component), Is.SameAs(retained ? other : null));
            Assert.That(component.weaponAction, Is.SameAs(retained ? weapon : null));
            Assert.That(weapon.Target, Is.SameAs(other), "a delayed hit still owns its target");
        }

        private sealed class TestStatic : GenericBase
        {
            public TestStatic(GamePlayer caster)
            {
                m_caster = caster;
                m_lifeTime = 1;
                m_pulseFrequency = 1;
                m_radius = 100;
                // Private test region, no live zone service.
                SubZoneObject = null;
                CurrentRegion = new Region(new RegionData { Id = 79, Name = "test", Description = "test", Mobs = [] });
                CurrentRegion.Zones.Add(new Zone(CurrentRegion, 81, "test", 0, 0, 65536, 65536, 81, false, 0, false, 0, 0, 0, 0, 0));
                X = Y = 5000;
            }

            protected override string GetStaticName() => "test";
            protected override ushort GetStaticModel() => 1;
            protected override ushort GetStaticEffect() => 1;
            protected override void CastSpell(GameLiving target) { }
            public int Pulses => getCurrentPulse();
            public ECSGameTimer Timer => (ECSGameTimer)Field(typeof(GenericBase), "m_pulseTimer").GetValue(this);
            public int Handlers => GameEventMgr.Census(o => ReferenceEquals(o, this)).DetachedTargets;
        }

        [TestCase("expire")]
        [TestCase("delete")]
        [TestCase("remove")]
        [TestCase("caster")]
        [NonParallelizable]
        public void StaticReleasesItsTimerAndCasterHandler(string end)
        {
            var caster = Bare<GamePlayer>(GameObject.eObjectState.Active);
            var field = new TestStatic(caster);
            try
            {
                Assert.That(field.AddToWorld(), Is.True);
                ECSGameTimer timer = field.Timer;
                Assert.That(timer.IsAlive, Is.True);
                Assert.That(timer.Interval, Is.EqualTo(1000));
                Assert.That(field.AddToWorld(), Is.False, "duplicate add must not register anything");
                Assert.That(field.Timer, Is.SameAs(timer));
                Assert.That(field.Handlers, Is.EqualTo(1));

                switch (end)
                {
                    case "expire":
                        timer.Tick();
                        Assert.That(field.Pulses, Is.EqualTo(1));
                        timer.Tick();
                        break;
                    case "delete":
                        field.Delete();
                        break;
                    case "remove":
                        Assert.That(field.RemoveFromWorld(), Is.True);
                        break;
                    case "caster":
                        GameEventMgr.Notify(GamePlayerEvent.RemoveFromWorld, caster);
                        timer.Tick();
                        break;
                }

                Assert.That(field.Timer, Is.Null);
                Assert.That(timer.IsAlive, Is.False);
                Assert.That(field.Handlers, Is.Zero);
                Assert.That(field.RemoveFromWorld(), Is.False);
                timer.Tick(); // Already queued when removal occurred.
                Assert.That(field.Pulses, Is.EqualTo(end == "expire" ? 1 : 0));
            }
            finally
            {
                field.RemoveFromWorld();
                GameEventMgr.RemoveAllHandlersForObject(caster);
            }
        }

        [Test]
        public void APetForgetsTheBrainsOfMonstersThatLeft()
        {
            GameNPC pet = Bare<GameNPC>(GameObject.eObjectState.Active);
            Field(typeof(GameLiving), "XpGainersLock").SetValue(pet, new System.Threading.Lock());
            Field(typeof(GameLiving), "m_xpGainers").SetValue(pet, new Dictionary<GameLiving, double>());
            Field(typeof(GameObject), "_objectInRadiusCachesLock").SetValue(pet, new System.Threading.Lock());
            Field(typeof(GameObject), "_objectsInRadiusCaches").SetValue(pet, Field(typeof(GameObject), "_objectsInRadiusCaches").FieldType
                .GetConstructor(Type.EmptyTypes).Invoke(null));
            StandardMobBrain Brain(GameObject.eObjectState state)
            {
                var brain = (StandardMobBrain)RuntimeHelpers.GetUninitializedObject(typeof(StandardMobBrain));
                brain.Body = Bare<GameNPC>(state);
                return brain;
            }
            StandardMobBrain gone = Brain(GameObject.eObjectState.Deleted), here = Brain(GameObject.eObjectState.Active);
            var holders = new ConcurrentDictionary<StandardMobBrain, byte>();
            holders[gone] = 0;
            holders[here] = 0;
            Field(typeof(GameNPC), "_aggroHolders").SetValue(pet, holders);

            pet.ForgetDeparted();

            Assert.That(holders.Keys, Is.EquivalentTo(new[] { here }));
        }
    }
}
