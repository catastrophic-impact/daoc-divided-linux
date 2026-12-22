using System;
using DOL.AI;
using DOL.AI.Brain;
using DOL.GS;

namespace DOL.GS
{
    public abstract class TimeDependentSpawnNpc : GameNPC
    {
        private const eFlags INACTIVE_FLAGS = eFlags.CANTTARGET | eFlags.DONTSHOWNAME | eFlags.PEACE;

        public new TimeDependentSpawnBrain Brain => base.Brain as TimeDependentSpawnBrain;
        public override eFlags Flags => Brain != null && Brain.IsVisible ? base.Flags : base.Flags | INACTIVE_FLAGS;

        // Saved without the asleep flags, so a spawn saved at the wrong time of day still wakes up.
        protected override eFlags FlagsToSave => base.Flags;
        public override ushort Model => Brain != null && Brain.IsVisible ? base.Model : (ushort) 1;

        public override bool AddToWorld()
        {
            // The spawn's own brain replaces the one LoadFromDatabase made, which carried the aggression of the
            // Mob row or its NPC template. Without the hand-over every night and day spawn came up with aggro 0
            // and stood passive whatever its row said. While hidden the spawn has the PEACE flag.
            ABrain fresh = CreateBrain();
            CarryAggro(base.Brain as IOldAggressiveBrain, fresh as IOldAggressiveBrain);
            SetOwnBrain(fresh);
            return base.AddToWorld();
        }

        /// <summary>The new brain takes over the old brain's aggro level and range (nothing when either is missing).</summary>
        public static void CarryAggro(IOldAggressiveBrain from, IOldAggressiveBrain to)
        {
            if (from == null || to == null || ReferenceEquals(from, to))
                return;
            to.AggroLevel = from.AggroLevel;
            to.AggroRange = from.AggroRange;
        }

        protected virtual ABrain CreateBrain()
        {
            throw new NotImplementedException();
        }
    }

    public class DaySpawn : TimeDependentSpawnNpc
    {
        protected override ABrain CreateBrain()
        {
            return new DaySpawnBrain();
        }
    }

    public class NightSpawn : TimeDependentSpawnNpc
    {
        protected override ABrain CreateBrain()
        {
            return new NightSpawnBrain();
        }
    }
}

namespace DOL.AI.Brain
{
    public abstract class TimeDependentSpawnBrain : StandardMobBrain
    {
        public bool IsVisible { get; private set; }

        public override void Think()
        {
            if (!Body.InCombat)
            {
                bool previousVisibility = IsVisible;
                IsVisible = ShouldBeVisible();

                if (previousVisibility != IsVisible)
                    ClientService.CreateObjectForPlayers(Body);
            }

            base.Think();
        }

        protected virtual bool ShouldBeVisible()
        {
            throw new NotImplementedException();
        }
    }

    public class DaySpawnBrain : TimeDependentSpawnBrain
    {
        protected override bool ShouldBeVisible()
        {
            return !Body.CurrentRegion.IsNightTime;
        }
    }

    public class NightSpawnBrain : TimeDependentSpawnBrain
    {
        protected override bool ShouldBeVisible()
        {
            return Body.CurrentRegion.IsNightTime;
        }
    }
}
