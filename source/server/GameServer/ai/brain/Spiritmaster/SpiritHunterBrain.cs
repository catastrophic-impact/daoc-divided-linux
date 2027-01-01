using DOL.GS;

namespace DOL.AI.Brain
{
    /// <summary>
    /// daoc-divided-linux (owner 2027-01-01): the Spirit Hunter shoots its bow and calls a spirit wolf whenever it has none, at most once
    /// every two minutes. The wolf cons blue to its owner and stays until it dies or the hunter goes.
    /// </summary>
    public class SpiritHunterBrain : ControlledMobBrain
    {
        public const int WolfTemplateId = 1799200;
        public const long WolfRecastMs = 120_000;

        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        private GameSummonedPet _wolf;
        private long _nextWolf;

        public SpiritHunterBrain(GameLiving owner) : base(owner) { }

        public const short WolfSpeed = 200; // what the other pets run at

        public static bool WolfDue(bool wolfAlive, long now, long nextWolf) => !wolfAlive && now >= nextWolf;

        /// <summary>The highest level that cons blue to <paramref name="ownerLevel"/>.</summary>
        public static byte WolfLevel(int ownerLevel)
        {
            int level = ownerLevel;
            while (level > 1 && ConLevels.GetConLevel(ownerLevel, level) >= 0)
                level--;
            return (byte)level;
        }

        public override void Think()
        {
            base.Think();
            GameLiving target = Body.TargetObject as GameLiving;
            bool fighting = Body.attackComponent.AttackState && target is { IsAlive: true };
            bool wolfAlive = _wolf is { IsAlive: true, ObjectState: GameObject.eObjectState.Active };
            if (WolfDue(wolfAlive, GameLoop.GameLoopTime, _nextWolf))
                Summon(fighting ? target : null);
            else if (fighting && wolfAlive && _wolf.Brain is ControlledMobBrain pack && _wolf.TargetObject != target)
                pack.Attack(target);
        }

        private void Summon(GameLiving target)
        {
            INpcTemplate template = NpcTemplateMgr.GetTemplate(WolfTemplateId);
            if (template == null)
                return;
            _nextWolf = GameLoop.GameLoopTime + WolfRecastMs;
            byte level = WolfLevel(Owner.Level);
            var brain = new ControlledMobBrain(Body);
            _wolf = new GameSummonedPet(template)
            {
                X = Body.X + 40, Y = Body.Y + 40, Z = Body.Z, Heading = Body.Heading,
                CurrentRegion = Body.CurrentRegion, Realm = Body.Realm,
                SummonSpellDamage = level, // a positive value is the exact pet level (GameSummonedPet.SetPetLevel)
            };
            _wolf.SetOwnBrain(brain);
            _wolf.SetPetLevel();
            if (!_wolf.AddToWorld())
                return;
            _wolf.Level = level;
            _wolf.MaxSpeedBase = WolfSpeed;
            _wolf.Health = _wolf.MaxHealth;
            log.Info($"SPIRIT_WOLF level={_wolf.Level} hunter={Body.Level} str={_wolf.Strength} health={_wolf.Health} target=\"{target?.Name}\" targetLevel={target?.Level}");
            if (target != null)
                brain.Attack(target);
        }

        public override bool Stop()
        {
            _wolf?.Delete();
            _wolf = null;
            return base.Stop();
        }
    }
}
