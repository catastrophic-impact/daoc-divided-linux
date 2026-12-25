using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using VC = DOL.GS.AutonomousBotVoiceCorpus;

namespace DOL.GS.Tests
{
    /// <summary>The living-world parts: true rumours.</summary>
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
        public void EveryTopicHasLines(string kind, string topics, int floor)
        {
            foreach (string topic in topics.Split(','))
                Assert.That(Corpus.Lines.Count(line => line.Kind == kind && line.Topic == topic), Is.GreaterThanOrEqualTo(floor), $"{kind}/{topic}");
        }
    }
}
