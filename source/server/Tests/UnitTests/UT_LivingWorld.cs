using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using VC = DOL.GS.AutonomousBotVoiceCorpus;

namespace DOL.GS.Tests
{
    /// <summary>The living-world parts: roleplayers and true rumours.</summary>
    [TestFixture]
    public class UT_LivingWorld
    {
        private static VC _corpus;

        private static VC Corpus
        {
            get
            {
                if (_corpus != null)
                    return _corpus;
                var assembly = typeof(VC).Assembly;
                string Read(string suffix)
                {
                    string name = assembly.GetManifestResourceNames().Single(n => n.EndsWith(suffix, StringComparison.Ordinal));
                    using var stream = assembly.GetManifestResourceStream(name);
                    using var reader = new System.IO.StreamReader(stream);
                    return reader.ReadToEnd();
                }
                return _corpus = VC.Parse(Read("chat.corpus.json"), Read("chat.voices.json"));
            }
        }

        #region Roleplayers


        [Test]
        public void AboutFourPercentOfSocialitesAndExplorersRoleplay()
        {
            int pool = 0, rp = 0;
            for (long id = 1; id <= 200_000; id++)
            {
                var type = AutonomousBotPersonality.TypeFor(id);
                bool fits = type is BotPersonalityType.Socialite or BotPersonalityType.Explorer;
                if (fits) pool++;
                if (AutonomousRoleplayers.IsRoleplayerId(id))
                {
                    rp++;
                    Assert.That(fits, Is.True);
                }
            }
            Assert.That((double)rp / pool, Is.InRange(0.033, 0.047));
        }

        [TestCase("thank you, are you ok?", "my thanks, art thou very well?")]
        [TestCase("yes, your sword is nice", "aye, thy sword is nice")]
        [TestCase("lol no", "*chuckles* nay")]
        [TestCase("thanks u", "my thanks thee")]
        public void ARoleplayerSpeaksInTheeAndThou(string line, string olde) =>
            Assert.That(AutonomousRoleplayers.Speak(line, new Random(1)).Split(new[] { ", forsooth", ", m'lord", " *bows*", ", huzzah!", ", by my troth", ", verily", " *tips hat*" },
                StringSplitOptions.None)[0].TrimEnd('?', '.', '!', ' '), Is.EqualTo(olde.TrimEnd('?', '.', '!', ' ')));

        [Test]
        public void ARoleplayersQuestionStaysAQuestion()
        {
            // RC10 on the owner's PC: an /lfg offer "saw u soloing duo?" went out as "saw thee soloing duo, by my troth".
            for (int seed = 0; seed < 200; seed++)
            {
                string said = AutonomousRoleplayers.Speak("hey saw u soloing duo?", new Random(seed));
                Assert.That(said, Does.EndWith("?"), said);
                Assert.That(said, Does.StartWith("hail saw thee soloing duo"), said);
                Assert.That(said, Does.Not.Contain("*").And.Not.Contain("!"), said);
            }
            Assert.That(Enumerable.Range(0, 200).Select(seed => AutonomousRoleplayers.Speak("hey saw u soloing duo?", new Random(seed))).Distinct().Count(),
                Is.GreaterThan(2), "the flourish still comes now and then");
            Assert.That(AutonomousRoleplayers.Speak("good fight.", new Random(3)), Does.Not.EndWith("?"));
        }

        #endregion

        #region Rumours

        [Test]
        public void OnlyARareNamedMakesARumour()
        {
            Assert.That(AutonomousRumours.IsRareNamed("Grimwold", true, false, 30 * 60_000, 35), Is.True);
            Assert.That(AutonomousRumours.IsRareNamed("Grimwold", true, false, 5 * 60_000, 35), Is.False, "a quick respawn is not rare");
            Assert.That(AutonomousRumours.IsRareNamed("Grimwold", true, false, 30 * 60_000, 12), Is.False, "too low to matter");
            Assert.That(AutonomousRumours.IsRareNamed("hill giant", true, false, 30 * 60_000, 35), Is.False);
            Assert.That(AutonomousRumours.Cares(25, 35), Is.True);
            Assert.That(AutonomousRumours.Cares(10, 35), Is.False);
            Assert.That(AutonomousRumours.Cares(45, 35), Is.False);
        }

        [Test]
        public void AKeepIsThinWhenMostGuardsAreDead()
        {
            Assert.That(AutonomousRumours.IsThin(10, 2), Is.True);
            Assert.That(AutonomousRumours.IsThin(10, 3), Is.False);
            Assert.That(AutonomousRumours.IsThin(3, 0), Is.False, "too few guards to tell");
        }

        #endregion

        /// <summary>Every topic the code asks for has lines.</summary>
        [TestCase("rumour", "named_up,keep_thin", 40)]
        [TestCase("rumour_reply", "named_up,keep_thin", 20)]
        [TestCase("roleplay", "ambient,mock,answer", 40)]
        public void EveryTopicHasLines(string kind, string topics, int floor)
        {
            foreach (string topic in topics.Split(','))
                Assert.That(Corpus.Lines.Count(line => line.Kind == kind && line.Topic == topic), Is.GreaterThanOrEqualTo(floor), $"{kind}/{topic}");
        }
    }
}
