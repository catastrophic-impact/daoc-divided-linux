using System.IO;
using System.Numerics;
using DOL.GS;
using NUnit.Framework;

namespace DOL.Tests.Unit.Gameserver
{
    [TestFixture]
    public class UT_CampPointCache
    {
        [Test]
        public void SavedPointsAndMissesComeBackUntilTheMeshChanges()
        {
            string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            try
            {
                var cache = new CampPointCache(zone => 100);
                cache.Store(7, 1, 2, 3, new Vector3(1.5f, 2, 3));
                cache.Store(7, 4, 5, 6, null);
                cache.SaveIfChanged(path);

                var same = new CampPointCache(zone => 100);
                same.Load(path);
                var changed = new CampPointCache(zone => 101);
                changed.Load(path);

                Assert.Multiple(() =>
                {
                    Assert.That(same.TryGet(7, 1, 2, 3, out Vector3? point), Is.True);
                    Assert.That(point, Is.EqualTo(new Vector3(1.5f, 2, 3)));
                    Assert.That(same.TryGet(7, 4, 5, 6, out Vector3? miss), Is.True);
                    Assert.That(miss, Is.Null);
                    Assert.That(changed.Count, Is.Zero);
                });
            }
            finally { File.Delete(path); }
        }
    }
}
