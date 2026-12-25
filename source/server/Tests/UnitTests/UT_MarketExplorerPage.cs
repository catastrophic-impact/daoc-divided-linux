using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.Network;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture, NonParallelizable]
    public class UT_MarketExplorerPage
    {
        private sealed class Viewer : GamePlayer
        {
            private Viewer() : base(null, null) { }
            public override bool HasAbilityToUseItem(DbItemTemplate item) => true;
        }

        private sealed class Packets : PacketLib1130
        {
            private Packets() : base(null) { }

            public static byte[] Page(DbInventoryItem[] items, bool useBountyPoints)
            {
                using var server = new EpicTestServerScope();
                var viewer = (Viewer)RuntimeHelpers.GetUninitializedObject(typeof(Viewer));
                using var packet = new GSTCPPacketOut().Init((byte)eServerPackets.MarketExplorerWindow);
                WriteMarketExplorerPage(packet, viewer, items, 2, 4, useBountyPoints);
                packet.WritePacketLength();
                return packet.ToArray();
            }
        }

        private static DbInventoryItem Listing(string name, int count = 1, int pack = 1, int price = 500)
        {
            return new DbInventoryItem
            {
                Template = new DbItemTemplate { Id_nb = "test_listing", Name = name, PackSize = pack, Model = 345 },
                Count = count, OwnerLot = 1234, SellPrice = price
            };
        }

        // Parse each row independently of the formatter. The 1.130 reader abandons the entire page
        // if any one declared length exceeds 48 including the trailing zero.
        private static string[] ReadPage(DbInventoryItem[] items, bool useBountyPoints = false)
        {
            using var reader = new BinaryReader(new MemoryStream(Packets.Page(items, useBountyPoints)));
            reader.ReadUInt16(); // TCP size
            Assert.That(reader.ReadByte(), Is.EqualTo(0x1F));
            Assert.That(reader.ReadBytes(4), Is.EqualTo(new byte[] { (byte)items.Length, 2, 4, 0 }));
            var labels = new string[items.Length];
            for (int i = 0; i < items.Length; i++)
            {
                Assert.That(reader.ReadByte(), Is.EqualTo(i));
                reader.ReadBytes(12); // Level through bonus
                Assert.That(reader.ReadUInt16(), Is.EqualTo(items[i].Model));
                reader.ReadBytes(4); // Color and effect
                Assert.That(reader.ReadUInt16(), Is.EqualTo(items[i].OwnerLot));
                Assert.That(reader.ReadInt32(), Is.EqualTo(items[i].SellPrice));
                int length = reader.ReadInt32();
                Assert.That(length, Is.InRange(0, 48), $"Client rejects row {i}");
                labels[i] = length == 0 ? string.Empty : BaseServer.DefaultEncoding.GetString(reader.ReadBytes(length - 1));
                if (length != 0)
                    Assert.That(reader.ReadByte(), Is.Zero);
            }
            Assert.That(reader.BaseStream.Position, Is.EqualTo(reader.BaseStream.Length));
            return labels;
        }

        [Test]
        public void KeepsEverySlotReadableWithOneOverlongNameAtAnyPosition()
        {
            string exact = new string('é', 47);
            string over = new string('é', 48);
            for (int slot = 0; slot < 20; slot++)
            {
                var items = Enumerable.Range(0, 20).Select(i => Listing(i == slot ? over : exact, price: 300 + i)).ToArray();
                string[] labels = ReadPage(items);
                Assert.That(labels[slot], Is.EqualTo(new string('é', 34) + "..." + new string('é', 10)));
                Assert.That(labels.Where((_, i) => i != slot), Is.All.EqualTo(exact));
                Assert.That(items[slot].Name, Is.EqualTo(over));
                Assert.That(items[slot].Template.Id_nb, Is.EqualTo("test_listing"));
            }
        }

        [Test]
        public void PreservesDifferentVolumesAndDoesNotRenameItems()
        {
            string title = new string('A', 49) + " Volume ";
            var items = new[] { Listing("First"), Listing(title + "II"), Listing(title + "IV"), Listing("Last") };
            string[] labels = ReadPage(items);
            Assert.That(labels[0], Is.EqualTo("First"));
            Assert.That(labels[1], Does.EndWith(" Volume II"));
            Assert.That(labels[2], Does.EndWith(" Volume IV"));
            Assert.That(labels[3], Is.EqualTo("Last"));
            Assert.That(items[1].Template.Name, Is.EqualTo(title + "II"));
            Assert.That(items[2].Template.Name, Is.EqualTo(title + "IV"));
        }

        [TestCase(1, 1, false, 500, "", "")]
        [TestCase(10, 25, false, 500, "10 ", "")]
        [TestCase(10, 25, true, 500, "10 ", "")]
        [TestCase(1, 25, false, 500, "25 ", "")]
        [TestCase(1, 25, true, 0, "25 ", "")]
        [TestCase(1, 1, true, 500, "", "[500 BP")]
        [TestCase(1, 25, true, 500, "25 ", "[500 BP")]
        [TestCase(1, int.MaxValue, true, int.MaxValue, "2147483647 ", "[2147483647 BP")]
        public void BudgetsTheCompleteDisplayLabel(int count, int pack, bool bp, int price, string prefix, string suffix)
        {
            string exact = new string('x', 47 - prefix.Length - suffix.Length);
            var items = new[] { Listing(exact, count, pack, price), Listing(exact + "Z", count, pack, price) };
            string[] labels = ReadPage(items, bp);
            Assert.That(labels[0], Is.EqualTo(prefix + exact + suffix));
            Assert.That(labels[1], Does.StartWith(prefix + "x").And.Contain("...").And.EndWith("Z" + suffix));
            Assert.That(BaseServer.DefaultEncoding.GetByteCount(labels[1]), Is.EqualTo(47));
        }

        [Test]
        public void BountyPriceLeavesRoomForTheDistinctiveModifier()
        {
            const string prefix = "Duskwood Dragonsworn Riddled  ";
            var items = new[] { Listing(prefix + "Adroit Leaf Shield"), Listing(prefix + "Mighty Leaf Shield") };
            string[] labels = ReadPage(items, true);
            Assert.That(labels[0], Does.EndWith("Adroit Leaf Shield[500 BP"));
            Assert.That(labels[1], Does.EndWith("Mighty Leaf Shield[500 BP"));

            foreach (DbInventoryItem item in items)
                item.SellPrice = 1_000_000_000;
            labels = ReadPage(items, true);
            Assert.That(labels[0], Is.Not.EqualTo(labels[1]));
            foreach (string label in labels)
                Assert.That(label, Does.EndWith("Shield[1000000000 BP"));
        }

        [Test]
        public void EmptyPageAndEmptyNameKeepTheirOriginalEncoding()
        {
            Assert.That(ReadPage([]), Is.Empty);
            Assert.That(ReadPage([Listing(""), Listing("Café")]), Is.EqualTo(new[] { "", "Café" }));
        }
    }
}
