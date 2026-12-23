using System.Reflection;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture, NonParallelizable]
    public class UT_ChatGroupCommands
    {
        private sealed class Server : GameServer
        {
            private static readonly IObjectDatabase Empty = DispatchProxy.Create<IObjectDatabase, UT_UnobservedConcentration.EmptyReads>();
            protected override IObjectDatabase DataBaseImpl => Empty;
        }

        private GameServer _previousServer;

        [OneTimeSetUp]
        public void InstallDouble()
        {
            _previousServer = GameServer.Instance;
            GameServer.LoadTestDouble((Server)RuntimeHelpers.GetUninitializedObject(typeof(Server)));
        }

        [OneTimeTearDown]
        public void RestoreServer() => GameServer.LoadTestDouble(_previousServer);

        [Test]
        public void TauntUsesTheClientByte() => Assert.That((byte)eEmote.Taunt, Is.EqualTo(26));

        private sealed class Messages : BotDummyPacketLib, IPacketLib
        {
            public string Last;
            void IPacketLib.SendMessage(string message, eChatType type, eChatLoc loc) => Last = message;
        }

        private sealed class Member : GamePlayer
        {
            private Member() : base(null, null) { }
            public override GameClient Client => Connection;
            public GameClient Connection;
            public override IPacketLib Out => Client.Out;
            public override string Name => "Member";

            public static Member Create()
            {
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                var member = (Member)RuntimeHelpers.GetUninitializedObject(typeof(Member));
                typeof(GameLiving).GetField("<TempProperties>k__BackingField", flags).SetValue(member, new PropertyCollection());
                var client = (GameClient)RuntimeHelpers.GetUninitializedObject(typeof(GameClient));
                typeof(GameClient).GetField("<Player>k__BackingField", flags).SetValue(client, member);
                // Skip command throttling without creating a region.
                typeof(GameClient).GetField("<Account>k__BackingField", flags).SetValue(client, new DbAccount { PrivLevel = 2 });
                client.Out = new Messages();
                member.Connection = client;
                return member;
            }
        }

        [Test]
        public void CountIncludesLeaderAndOnlyLeaderCanDisband()
        {
            var leader = Member.Create();
            var member = Member.Create();
            var group = new ChatGroup();
            group.AddPlayer(leader, true);
            group.AddPlayer(member, false);
            var command = new ChatGroupSetupCommandHandler();
            command.OnCommand(member.Client, new[] { "/cg", "count" });
            Assert.That(((Messages)member.Out).Last, Does.Contain("2"));
            command.OnCommand(member.Client, new[] { "/cg", "disband" });
            Assert.That(group.Members.Count, Is.EqualTo(2));
            command.OnCommand(leader.Client, new[] { "/cg", "disband" });
            Assert.That(group.Members.Count, Is.Zero);
            foreach (var player in new[] { leader, member })
                Assert.That(player.TempProperties.GetProperty<ChatGroup>(ChatGroup.CHATGROUP_PROPERTY), Is.Null);
            Assert.That(group.AddPlayer(member, false), Is.False);
        }
    }
}
