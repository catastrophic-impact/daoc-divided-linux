using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DOL.GS.Quests;
using NUnit.Framework;

namespace DOL.GS.Tests
{
    /// <summary>
    /// Scripted quests look for their NPC with QuestNpcPlacement.IsAt and create it themselves when none stands
    /// there. Where the spot they look at is not where they create it, the NPC is never found: Mystic_50 looked for
    /// Danica 4,000 units north of where she stands and made a twin beside the world's Danica on every boot (server
    /// log "Could not find Danica , creating it"), and The Lost Seed and Lost Stone of Arawn looked for Emolia,
    /// Jandros and N'chever at spots copied from other NPCs. Every IsAt must be within reach of the script's own
    /// creation spot for that NPC.
    /// </summary>
    [TestFixture]
    public class UT_QuestScriptNpcPlacement
    {
        private static string ScriptsRoot()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            while (dir != null && !Directory.Exists(Path.Combine(dir, "source", "server", "GameServer", "scripts", "quests")))
                dir = Path.GetDirectoryName(dir);
            if (dir == null)
                Assert.Ignore("Repository not found beside the tests.");
            return Path.Combine(dir, "source", "server", "GameServer", "scripts", "quests");
        }

        private static readonly Regex Lookup = new(
            @"IsAt\(npc,\s*(?<region>\d+),\s*(?<x>\d+),\s*(?<y>\d+)\)\)\s*\{\s*(?:\w+\s*=\s*)?(?<var>\w+)\s*=\s*(?:\(\w+\))?npc;",
            RegexOptions.Compiled);

        public static IEnumerable<string> Mismatches(string file, string source)
        {
            foreach (Match m in Lookup.Matches(source))
            {
                string var = m.Groups["var"].Value;
                Match x = Regex.Match(source, $@"\b{var}\.X\s*=\s*(\d+);");
                Match y = Regex.Match(source, $@"\b{var}\.Y\s*=\s*(\d+);");
                Match region = Regex.Match(source, $@"\b{var}\.CurrentRegionID\s*=\s*(\d+);");
                if (!x.Success || !y.Success)
                    continue;
                int dx = System.Math.Abs(int.Parse(x.Groups[1].Value) - int.Parse(m.Groups["x"].Value));
                int dy = System.Math.Abs(int.Parse(y.Groups[1].Value) - int.Parse(m.Groups["y"].Value));
                bool otherRegion = region.Success && region.Groups[1].Value != m.Groups["region"].Value;
                if (otherRegion || dx > QuestNpcPlacement.SearchRadius || dy > QuestNpcPlacement.SearchRadius)
                    yield return $"{file}: {var} is looked for at {m.Groups["region"].Value} {m.Groups["x"].Value},{m.Groups["y"].Value} " +
                                 $"but created at {region.Groups[1].Value} {x.Groups[1].Value},{y.Groups[1].Value}";
            }
        }

        [Test]
        public void EveryScriptedQuestLooksForItsNpcWhereItCreatesIt()
        {
            string root = ScriptsRoot();
            var problems = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
                .SelectMany(f => Mismatches(Path.GetRelativePath(root, f), File.ReadAllText(f)))
                .ToList();
            Assert.That(problems, Is.Empty, string.Join("\n", problems));
        }

        [Test]
        public void ALookupAwayFromTheCreationSpotIsFound()
        {
            const string script = @"
                foreach (GameNPC npc in npcs)
                    if (DOL.GS.Quests.QuestNpcPlacement.IsAt(npc, 100, 802818, 727413))
                    {
                        Danica = npc;
                        break;
                    }
                Danica.CurrentRegionID = 100;
                Danica.X = 803559;
                Danica.Y = 723329;";
            Assert.That(Mismatches("Mystic50.cs", script).ToList(), Has.Count.EqualTo(1));
            Assert.That(Mismatches("Mystic50.cs", script.Replace("802818, 727413", "803559, 723329")).ToList(), Is.Empty);
        }

        [Test]
        public void ACastLookupIsChecked()
        {
            const string script = @"
                if (DOL.GS.Quests.QuestNpcPlacement.IsAt(npc, 181, 404696, 503469))
                {
	                Emolia = (HiberniaSITeleporter)npc;
                    break;
                }
                Emolia.CurrentRegionID = 181;
                Emolia.X = 378864;
                Emolia.Y = 421086;";
            Assert.That(Mismatches("TheLostSeed.cs", script).ToList(), Has.Count.EqualTo(1));
        }
    }
}
