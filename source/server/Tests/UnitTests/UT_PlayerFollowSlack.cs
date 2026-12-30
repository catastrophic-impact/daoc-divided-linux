using NUnit.Framework;
using static DOL.GS.PlayerFollowSlack;

namespace DOL.GS.Tests;

[TestFixture]
public class UT_PlayerFollowSlack
{
    [Test]
    public void StandsInsideTheSlackAndTakesAMomentOutsideIt()
    {
        var state = new State();
        Assert.That(Walks(state, 200, true, false, 1000, 600), Is.False);
        Assert.That(Walks(state, 300, true, false, 2000, 600), Is.False);
        Assert.That(Walks(state, 340, true, false, 2500, 600), Is.False);
        Assert.That(Walks(state, 380, true, false, 2600, 600), Is.True);
        Assert.That(Walks(state, 90, true, false, 3000, 600), Is.True, "keeps on while the player walks");
        Assert.That(Walks(state, 90, false, false, 3500, 600), Is.True, "one last turn to its spot");
        Assert.That(Walks(state, 90, false, false, 4000, 600), Is.False);
    }

    [Test]
    public void GoesAtOnceWhenFarOrSprinting()
    {
        Assert.That(Walks(new State(), 600, false, false, 1000, 600), Is.True);
        Assert.That(Walks(new State(), 100, true, true, 1000, 600), Is.True);
    }

    [Test]
    public void LooksRoundOnlyWhenThePlayerIsWellOffItsHeading()
    {
        Assert.That(LooksAway(0, 600), Is.False, "about 53 degrees");
        Assert.That(LooksAway(0, 800), Is.True, "about 70 degrees");
        Assert.That(LooksAway(4000, 200), Is.False, "across north");
    }

    [Test]
    public void EachNameHasItsOwnReactionInRange()
    {
        foreach (string name in new[] { "Aldo", "Brenna", "Cerys", null })
            Assert.That(Reaction(name), Is.InRange(MinReactionMs, MaxReactionMs));
    }
}
