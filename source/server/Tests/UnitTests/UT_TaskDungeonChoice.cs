using DOL.GS.Quests;
using NUnit.Framework;

namespace DOL.GS.Tests;

/// <summary>
/// DR-628: the taskmaster gave every group a Ranged ("long corridors") dungeon and every solo player a Melee
/// ("labyrinthine dungeons") one, whatever they answered. The answer now picks the type, in all three realms.
/// </summary>
[TestFixture]
public sealed class UT_TaskDungeonChoice
{
    [TestCase("labyrinthine dungeons", TaskDungeonMission.eDungeonType.Melee)]
    [TestCase("Labyrinthine Dungeons", TaskDungeonMission.eDungeonType.Melee)]
    [TestCase("long corridors", TaskDungeonMission.eDungeonType.Ranged)]
    [TestCase("LONG CORRIDORS ", TaskDungeonMission.eDungeonType.Ranged)]
    public void TheAnswerPicksTheDungeonType(string answer, TaskDungeonMission.eDungeonType expected)
    {
        Assert.That(TaskDungeonMission.DungeonTypeFromChoice(answer), Is.EqualTo(expected));
    }

    [TestCase("assignment")]
    [TestCase("program")]
    [TestCase("")]
    [TestCase(null)]
    public void OtherTextIsNotAChoice(string answer)
    {
        Assert.That(TaskDungeonMission.DungeonTypeFromChoice(answer), Is.Null);
    }

    // One melee and one ranged region per realm and level band (client zones.dat names in the comments).
    [TestCase(eRealm.Albion, (byte)5, new ushort[] { 293, 294, 401, 403 }, new ushort[] { 295, 400, 402, 404 })]       // Burial Tomb
    [TestCase(eRealm.Albion, (byte)45, new ushort[] { 420, 421, 422, 423, 424 }, new ushort[] { 386, 387, 388 })]       // Sundered Tombs
    [TestCase(eRealm.Midgard, (byte)15, new ushort[] { 305, 306, 308, 309 }, new ushort[] { 281, 282, 283, 307 })]     // Forgotten Sepulchre
    [TestCase(eRealm.Midgard, (byte)35, new ushort[] { 315, 316, 317, 318, 319 }, new ushort[] { 287, 288, 289 })]     // Gossamer Grotto
    [TestCase(eRealm.Hibernia, (byte)25, new ushort[] { 460, 461, 462, 463 }, new ushort[] { 464, 477, 478, 481 })]    // Accursed Caves
    [TestCase(eRealm.Hibernia, (byte)50, new ushort[] { 48, 471, 472, 473 }, new ushort[] { 474, 482, 485, 486 })]     // Unused Mine
    public void EachRealmSendsMeleeAndRangedToTheirOwnInstances(eRealm realm, byte level, ushort[] melee, ushort[] ranged)
    {
        for (int i = 0; i < 40; i++)
        {
            Assert.That(melee, Does.Contain(TaskDungeonMission.RegionFor(level, realm, TaskDungeonMission.eDungeonType.Melee)));
            Assert.That(ranged, Does.Contain(TaskDungeonMission.RegionFor(level, realm, TaskDungeonMission.eDungeonType.Ranged)));
        }
    }
}
