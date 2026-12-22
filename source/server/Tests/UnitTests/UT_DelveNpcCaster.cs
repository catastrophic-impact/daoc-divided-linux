using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.Spells;
using DOL.Language;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>
    /// DR-661: an ablative cast by a non-player (an Animist's Ligneous, a totem, an NPC buff) is described in the target's
    /// effect icons. Its delve read (Caster as GamePlayer).Client and threw, and the throw kicked the player to the
    /// character screen.
    /// </summary>
    [TestFixture]
    public class UT_DelveNpcCaster
    {
        private sealed class EchoLanguage : LanguageMgr
        {
            protected override bool TryGetRawTranslation(out DbLanguageSystem translationObject, string language, string translationId)
            {
                translationObject = new DbLanguageSystem { TranslationId = translationId, Text = translationId };
                return true;
            }
        }

        [TearDown]
        public void RestoreLanguage() => LanguageMgr.LoadTestDouble(new LanguageMgr());

        [Test]
        public void AnAblativeCastByAnNpcHasADelve()
        {
            using var server = new EpicTestServerScope();
            LanguageMgr.LoadTestDouble(new EchoLanguage());
            Spell spell = new(new DbSpell { SpellID = 11626, Name = "Ligneous Sheath", Type = "AblativeArmor", Target = "Group", Damage = 25, Value = 150, Duration = 600 }, 1);
            var npc = (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
            var handler = new AblativeArmorSpellHandler(npc, spell, new SpellLine("test", "test", "test", false));

            Assert.That(() => handler.DelveInfo, Throws.Nothing);
            Assert.That(handler.DelveInfo, Does.Contain("AblativeArmor.DelveInfo.Function"));
        }
    }
}
