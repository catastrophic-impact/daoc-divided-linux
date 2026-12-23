using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.AI.Brain;
using DOL.GS;
using DOL.GS.PacketHandler;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture]
    public class UT_KeepGuardZone : RvrBotFixture
    {
        private sealed class Sight : BotDummyPacketLib, IPacketLib
        {
            public readonly List<GameObject> Targets = [];

            bool IPacketLib.SendLosCheckRequest(GameObject source, GameObject target, ILosCheckListener listener)
            {
                Targets.Add(target);
                return false;
            }
        }

        private sealed class Player : GamePlayer
        {
            private Player() : base(null, null) { }
            public Sight Checks;
            public int PositionX;
            public override int X => PositionX;
            public override int Y => 500;
            public override string Name => "Visitor";
            public override IPacketLib Out => Checks;
        }

        private sealed class Guard : KeepGuardBrain
        {
            public override GameNPC Body { get; set; }
            public override int AggroRange { get => 900; set { } }

            public override bool CanAggroTarget(GameLiving target)
            {
                return true;
            }

            public void Scan(bool pets)
            {
                if (pets)
                    CheckNpcAggro();
                else
                    CheckPlayerAggro();
            }
        }

        private static T Blank<T>()
        {
            return (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        }

        private static Player Visitor(Region region)
        {
            Player player = Blank<Player>();
            player.effectListComponent = EffectListComponent.Create(player);
            player.Checks = new Sight();
            player.CurrentRegion = region;
            player.PositionX = 500;
            return player;
        }

        private static GameNPC Pet(Player owner)
        {
            GameNPC pet = Blank<GameNPC>();
            pet.CurrentRegion = owner.CurrentRegion;
            typeof(GameNPC).GetField("m_brains", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(pet, new ArrayList { new ControlledMobBrain(owner) });
            return pet;
        }

        // The guard can see a cached target for one tick after its owner has begun zoning.
        private static Guard Nearby<T>(Region region, eGameObjectType kind, List<T> targets)
        {
            Guard guard = Blank<Guard>();
            guard.Body = Blank<GameNPC>();
            guard.Body.CurrentRegion = region;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo gate = typeof(GameObject).GetField("_objectInRadiusCachesLock", flags);
            gate.SetValue(guard.Body, Activator.CreateInstance(gate.FieldType));
            FieldInfo field = typeof(GameObject).GetField("_objectsInRadiusCaches", flags);
            var cache = (IDictionary)Activator.CreateInstance(field.FieldType);
            Type entry = field.FieldType.GetGenericArguments()[1];
            cache.Add(kind, Activator.CreateInstance(entry, targets, (ushort)guard.AggroRange, long.MaxValue));
            field.SetValue(guard.Body, cache);
            return guard;
        }

        [TestCase(true)]
        [TestCase(false)]
        public void InvalidZoneSkipsOnlyThatTargetAndResumesAfterArrival(bool pets)
        {
            Region region = new(new RegionData { Id = 200, Name = "test", Mobs = [] });
            region.Zones.Add(new Zone(region, 81, "test", 0, 0, 65536, 65536, 81, false, 0, false, 0, 0, 0, 0, 0));
            Player transitioning = Visitor(region);
            Player present = Visitor(region);
            GameNPC pet = Pet(transitioning);
            GameNPC other = Pet(present);
            Guard guard = pets
                ? Nearby<GameNPC>(region, eGameObjectType.NPC, [pet, other])
                : Nearby<GamePlayer>(region, eGameObjectType.PLAYER, [transitioning, present]);

            transitioning.PositionX = 70000;
            Assert.That(transitioning.CurrentZone, Is.Null);
            guard.Scan(pets);
            transitioning.CurrentRegion = null;
            guard.Scan(pets);
            transitioning.PositionX = 500;
            Region elsewhere = new(new RegionData { Id = 100, Name = "other", Mobs = [] });
            elsewhere.Zones.Add(new Zone(elsewhere, 82, "other", 0, 0, 65536, 65536, 82, false, 0, false, 0, 0, 0, 0, 0));
            transitioning.CurrentRegion = elsewhere;
            guard.Scan(pets);
            Assert.That(transitioning.Checks.Targets, Is.Empty);
            Assert.That(present.Checks.Targets, Has.Count.EqualTo(3));
            transitioning.CurrentRegion = region;
            guard.Scan(pets);
            GameObject expected = pets ? pet : transitioning;
            Assert.That(transitioning.Checks.Targets, Is.EqualTo(new[] { expected }));
            Assert.That(present.Checks.Targets, Has.Count.EqualTo(4));

            if (pets)
            {
                pet.CurrentRegion = elsewhere;
                guard.Scan(true);
                Assert.That(transitioning.Checks.Targets, Has.Count.EqualTo(1));
                Assert.That(present.Checks.Targets, Has.Count.EqualTo(5));
            }
        }
    }
}
