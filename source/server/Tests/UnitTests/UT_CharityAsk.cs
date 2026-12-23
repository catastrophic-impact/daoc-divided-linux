using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace DOL.GS.Tests
{
    /// <summary>Reading a line that asks for gold or items (AutonomousCharityAsk).</summary>
    [TestFixture]
    public class UT_CharityAsk
    {
        [TestCase("spare some gold?")]
        [TestCase("can i have some coin")]
        [TestCase("gimme ur loot")]
        [TestCase("got any gold for me?")]
        [TestCase("i need money")]
        [TestCase("any spare change?")]
        [TestCase("can you spare a few silver")]
        [TestCase("plz gold")]
        [TestCase("lend me 5g")]
        [TestCase("give me something")]
        [TestCase("could i borrow some plat")]
        [TestCase("anyone got any armor for me?")]
        [TestCase("SPARE A COPPER??")]
        [TestCase("i need to borrow some gold")]
        [TestCase("i need some gold to buy my spells")]
        [TestCase("can i get some coin, im broke")]
        [TestCase("anyone have some plat to spare")]
        [TestCase("could someone give me a few coppers")]
        [TestCase("hey give me a sec. actually can you spare some silver?")]
        public void AskingForGoldOrItemsIsRead(string line) =>
            Assert.That(AutonomousCharityAsk.AsksForCharity(line), Is.True, line);

        [TestCase("give me a sec")]
        [TestCase("can i get an invite?")]
        [TestCase("u want some gold?")]
        [TestCase("here, take this")]
        [TestCase("i need a group")]
        [TestCase("anyone selling armor?")]
        [TestCase("i'll give you some gold")]
        [TestCase("nice armor")]
        [TestCase("lfg 20 cleric")]
        [TestCase("this is for you")]
        [TestCase("have some gold, friend")]
        [TestCase("you can have my old sword")]
        // 1.2 (the Easter egg inventory): an ordinary question with "need" or "can i get" in it asked for nothing.
        [TestCase("i need to repair my armor")]
        [TestCase("i need to change my spec")]
        [TestCase("can i get some help with this quest item")]
        [TestCase("we need something to do tonight")]
        [TestCase("i need a new weapon, where do i buy one")]
        [TestCase("i need 1 more for the group, anything works")]
        [TestCase("")]
        [TestCase(null)]
        public void OtherTalkIsNotAskingForCharity(string line) =>
            Assert.That(AutonomousCharityAsk.AsksForCharity(line), Is.False, line ?? "(null)");


    }
}
