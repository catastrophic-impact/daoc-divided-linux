using DOL.GS;
using NUnit.Framework;

namespace DOL.Tests;

[TestFixture]
public class UT_GroupSearchList
{
    [TestCase(5, 10, true)]
    [TestCase(15, 10, true)]
    [TestCase(4, 10, false)]
    [TestCase(16, 10, false)]
    public void Lists_WithinFiveLevels(int other, int own, bool listed) =>
        Assert.That(GroupSearchList.FitsLevel(other, own), Is.EqualTo(listed));
}
