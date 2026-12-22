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
 
using DOL.GS;
using DOL.Database;

namespace DOL.GS.SkillHandler
{
	//Memories of War: Upon reaching level 41, the Hero, Warrior and Armsman will begin to gain more magic resistance
	//as they progress towards level 50. Patch 1.84: "was not scaling correctly. This has been fixed and will now grant
	//20% value at level 50". The ability levels 1-10 come at levels 41-50, so 2% per level: 2% at 41, 20% at 50.
	//Owner decision 2026-12-05 (DR-648): this is the only tank magic resistance; the separate 15% absorption added for
	//DR-189 was the same 1.81 rule counted a second time and is gone.
	[SkillHandlerAttribute(Abilities.MemoriesOfWar)]
	public class MemoriesOfWar : StatChangingAbility
	{
		public MemoriesOfWar(DbAbility dba, int level)
			: base(dba, level, new eProperty[] {
							eProperty.Resist_Body,
							eProperty.Resist_Cold,
							eProperty.Resist_Energy,
							eProperty.Resist_Heat,
							eProperty.Resist_Matter,
							eProperty.Resist_Spirit, })
		{
		}

		public const int PercentPerLevel = 2, FullPercent = 20;

		// Ability level 10 (character level 50) is the cap.
		public override int GetAmountForLevel(int level)
		{
			return Math.Clamp(level * PercentPerLevel, 0, FullPercent);
		}
	}
}
