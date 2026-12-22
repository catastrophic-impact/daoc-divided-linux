using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    /// <summary>DR-539: a teleport request for another goal leaves the plan in hand alone.</summary>
    [TestFixture]
    public class UT_TownPortGoals
    {
        [Test]
        public void OnlyTheSameRegionAndANearbyGoalCountAsThePlansOwn()
        {
            Vector3 camp = new(29_000, 34_000, 0);
            Assert.That(AutonomousWorldBotController.SameTownPortGoal(180, camp, 180, camp + new Vector3(1_500, 0, 0)), Is.True);
            Assert.That(AutonomousWorldBotController.SameTownPortGoal(180, camp, 200, camp), Is.False, "the cross-region step's goal is another region");
            Assert.That(AutonomousWorldBotController.SameTownPortGoal(180, camp, 180, camp + new Vector3(2_500, 0, 0)), Is.False);
        }
    }
}
