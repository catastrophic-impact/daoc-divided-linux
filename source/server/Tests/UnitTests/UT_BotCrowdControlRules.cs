using System.Runtime.CompilerServices;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>Owner 2026-12-31: bots follow the player crowd control rules, not the monster ones.</summary>
    [TestFixture]
    public class UT_BotCrowdControlRules
    {
        private static ECSGameEffect.ImmunityType ImmunityFor<T>() where T : GameLiving
        {
            var effect = (ECSGameSpellEffect)RuntimeHelpers.GetUninitializedObject(typeof(ECSGameSpellEffect));
            effect.Owner = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            effect.TriggersImmunity = true;
            return effect.AppliedImmunityType;
        }

        [Test]
        public void Bot_GetsPlayerImmunity() =>
            Assert.That(ImmunityFor<GameBot>(), Is.EqualTo(ECSGameEffect.ImmunityType.Player));

        [Test]
        public void Monster_KeepsMonsterImmunity() =>
            Assert.That(ImmunityFor<GameNPC>(), Is.EqualTo(ECSGameEffect.ImmunityType.Npc));
    }
}
