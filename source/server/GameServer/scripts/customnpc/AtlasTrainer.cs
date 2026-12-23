/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 */
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DOL.GS;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS.Scripts
{
    /// <summary>
    /// The mother class for all class trainers
    /// </summary>
    public class AtlasTrainer : GameTrainer
    {
        /// <summary>
        /// Constructs a new GameTrainer
        /// </summary>
        public AtlasTrainer()
        {
        }
        /// <summary>
        /// Constructs a new GameTrainer that will also train Champion levels
        /// </summary>
        public AtlasTrainer(eChampionTrainerType championTrainerType)
        {
            m_championTrainerType = championTrainerType;
        }

        #region GetExamineMessages
        /// <summary>
        /// Adds messages to ArrayList which are sent when object is targeted
        /// </summary>
        /// <param name="player">GamePlayer that is examining this object</param>
        /// <returns>list with string messages</returns>
        public override IList GetExamineMessages(GamePlayer player)
        {
            string TrainerClassName = string.Empty;
            switch (player.Client.Account.Language)
            {
                case "DE":
                    {
                        var translation = (DbLanguageGameNpc)LanguageMgr.GetTranslation(player.Client.Account.Language, this);

                        if (translation != null)
                        {
                            int index = -1;
                            if (translation.GuildName.Length > 0)
                                index = translation.GuildName.IndexOf("-Ausbilder");
                            if (index >= 0)
                                TrainerClassName = translation.GuildName.Substring(0, index);
                        }
                        else
                        {
                            TrainerClassName = GuildName;
                        }
                    }
                    break;
                default:
                    {
                        int index = -1;
                        if (GuildName.Length > 0)
                            index = GuildName.IndexOf(" Trainer");
                        if (index >= 0)
                            TrainerClassName = GuildName.Substring(0, index);
                    }
                    break;
            }

            IList list = new ArrayList();
            list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.GetExamineMessages.YouTarget",
                                                GetName(0, false, player.Client.Account.Language, this)));
            list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.GetExamineMessages.YouExamine",
                                                GetName(0, false, player.Client.Account.Language, this), GetPronoun(0, true, player.Client.Account.Language),
                                                GetAggroLevelString(player, false), TrainerClassName));
            list.Add(LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.GetExamineMessages.RightClick"));
            return list;
        }
        #endregion

        public double GetOrbMultuplier(byte level)
        {
            double orbXPMultiplier = 0;
            if (level <= 4)
                orbXPMultiplier = 0.2;
            else if (level <= 9)
                orbXPMultiplier = 0.1;
            else if (level <= 19)
                orbXPMultiplier = 0.05;
            else if (level <= 35)
                orbXPMultiplier = 0.025;
            else if (level <= 45)
                orbXPMultiplier = 0.0125;
            else if (level <= 49)
                orbXPMultiplier = 0.00625;

            return orbXPMultiplier;
        }

        /// <summary>
        /// Offer training to the player.
        /// </summary>
        /// <param name="player"></param>
        protected override void OfferTraining(GamePlayer player)
        {
            // Left this here if messaging is ever requested

            //SayTo(player, eChatLoc.CL_ChatWindow, LanguageMgr.GetTranslation(player.Client.Account.Language, "GameTrainer.Train.WouldYouLikeTo"));
        }

        /// <summary>
        /// No trainer for disabled classes
        /// </summary>
        /// <returns></returns>
        public override bool AddToWorld()
        {
            // This may need to be checked for accuracy before pushing to the live server
            // Wasn't 100% about this due to differences in DB

            GameNpcInventoryTemplate template = new GameNpcInventoryTemplate();
            switch (Realm)
            {
                case eRealm.Albion:
                    Name = "Albion Trainer";
                    Model = 39;
                    template.AddNPCEquipment(eInventorySlot.HeadArmor, 1290);
                    template.AddNPCEquipment(eInventorySlot.TorsoArmor, 713);
                    template.AddNPCEquipment(eInventorySlot.ArmsArmor, 715);
                    template.AddNPCEquipment(eInventorySlot.LegsArmor, 714);
                    template.AddNPCEquipment(eInventorySlot.HandsArmor, 716);
                    template.AddNPCEquipment(eInventorySlot.FeetArmor, 717);
                    template.AddNPCEquipment(eInventorySlot.Cloak, 4105);
                    break;

                case eRealm.Midgard:
                    Name = "Midgard Trainer";
                    Model = 153;
                    template.AddNPCEquipment(eInventorySlot.HeadArmor, 1291);
                    template.AddNPCEquipment(eInventorySlot.TorsoArmor, 698);
                    template.AddNPCEquipment(eInventorySlot.ArmsArmor, 700);
                    template.AddNPCEquipment(eInventorySlot.LegsArmor, 699);
                    template.AddNPCEquipment(eInventorySlot.HandsArmor, 701);
                    template.AddNPCEquipment(eInventorySlot.FeetArmor, 702);
                    template.AddNPCEquipment(eInventorySlot.Cloak, 4107);
                    break;

                case eRealm.Hibernia:
                    Name = "Hibernia Trainer";
                    Model = 302;
                    Size = 55;
                    template.AddNPCEquipment(eInventorySlot.HeadArmor, 1292);
                    template.AddNPCEquipment(eInventorySlot.TorsoArmor, 739);
                    template.AddNPCEquipment(eInventorySlot.ArmsArmor, 741);
                    template.AddNPCEquipment(eInventorySlot.LegsArmor, 740);
                    template.AddNPCEquipment(eInventorySlot.HandsArmor, 742);
                    template.AddNPCEquipment(eInventorySlot.FeetArmor, 743);
                    template.AddNPCEquipment(eInventorySlot.Cloak, 4109);
                    break;
            }

            Inventory = template.CloseTemplate();
            Flags |= eFlags.PEACE;
            GuildName = "Master Trainer";
            Level = 75;

            return base.AddToWorld();
        }

        public override eQuestIndicator GetQuestIndicator(GamePlayer player)
	    {
		return eQuestIndicator.Lore;
	    }
    }

}
