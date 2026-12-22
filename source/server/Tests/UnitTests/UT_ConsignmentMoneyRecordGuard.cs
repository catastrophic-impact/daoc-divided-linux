using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using DOL.Database;
using DOL.GS.ServerRules;
using NUnit.Framework;

namespace DOL.GS.Tests
{
    /// <summary>
    /// Port of the consignment money-row guard from Living Server #562 (commit 930ffa0a39, OpenDAoC-Core e540603f9):
    /// a consignment merchant whose DbHouseConsignmentMerchant row is missing must not throw after the buyer paid,
    /// and must say so before any money moves. Real players only (bots don't use consignment merchants).
    /// </summary>
    [TestFixture, NonParallelizable]
    public sealed class UT_ConsignmentMoneyRecordGuard
    {
        private static readonly IObjectDatabase EmptyDatabase = DispatchProxy.Create<IObjectDatabase, EmptyReadDatabase>();
        private GameServer _previousServer;

        private sealed class InertServer : GameServer
        {
            protected override IServerRules ServerRulesImpl => new NormalServerRules();
            protected override IObjectDatabase DataBaseImpl => EmptyDatabase;
        }

        /// <summary>Finds nothing: every select is empty, so a consignment merchant's money row is missing.</summary>
        public class EmptyReadDatabase : DispatchProxy
        {
            protected override object Invoke(MethodInfo method, object[] args)
            {
                if (method.ReturnType == typeof(bool))
                    return true;
                if (method.ReturnType.IsGenericType && typeof(IEnumerable).IsAssignableFrom(method.ReturnType))
                    return Activator.CreateInstance(typeof(List<>).MakeGenericType(method.ReturnType.GetGenericArguments()[0]));
                return null;
            }
        }

        [SetUp]
        public void SetUp()
        {
            _previousServer = GameServer.Instance;
            GameServer.LoadTestDouble((InertServer)RuntimeHelpers.GetUninitializedObject(typeof(InertServer)));
        }

        [TearDown]
        public void TearDown() => GameServer.LoadTestDouble(_previousServer);

        [Test]
        public void WithoutMoneyRow_KeepsItsMoneyAndSaysSo()
        {
            GameConsignmentMerchant merchant = UninitializedMerchant<GameConsignmentMerchant>(money: 5_000);

            Assert.That(merchant.HasMoneyRecord(), Is.False);
            Assert.DoesNotThrow(() => merchant.TotalMoney += 1_000, "the buy path adds the price after the buyer paid; this used to throw");
            Assert.DoesNotThrow(() => merchant.TotalMoney = 0);
            Assert.That(merchant.TotalMoney, Is.EqualTo(5_000), "money that can't be saved isn't changed in memory either");
            Assert.That(GameConsignmentMerchant.MONEY_RECORD_MISSING_MESSAGE, Does.Contain("could not be loaded"));
        }

        [Test]
        public void WithMoneyRow_SavesTheNewAmount()
        {
            DbHouseConsignmentMerchant row = new() { HouseNumber = 7, Money = 5_000 };
            RowMerchant merchant = UninitializedMerchant<RowMerchant>(money: 5_000);
            merchant.Row = row;

            Assert.That(merchant.HasMoneyRecord(), Is.True);
            merchant.TotalMoney += 1_000;

            Assert.That(merchant.TotalMoney, Is.EqualTo(6_000));
            Assert.That(row.Money, Is.EqualTo(6_000));
        }

        public sealed class RowMerchant : GameConsignmentMerchant
        {
            public DbHouseConsignmentMerchant Row;
            protected override DbHouseConsignmentMerchant LoadMoneyRecord() => Row;
        }

        private static T UninitializedMerchant<T>(long money) where T : GameConsignmentMerchant
        {
            T merchant = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(GameConsignmentMerchant).GetField("_moneyLock", instance)!.SetValue(merchant, new Lock());
            typeof(GameConsignmentMerchant).GetField("_money", instance)!.SetValue(merchant, money);
            return merchant;
        }
    }
}
