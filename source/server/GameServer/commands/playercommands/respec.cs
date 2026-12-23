using System;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&respec",
        ePrivLevel.Player,
        "Respecs the char",
        "/respec")]
    public class RespecCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;
            if (args.Length < 2)
            {
                if (!player.HasFreeRespec)
                {
                    int full = player.RespecAmountAllSkill + player.RespecAmountDOL;
                    DisplayMessage(client, $"Available respecs: {full} full, {player.RespecAmountSingleSkill} single-line, {player.RespecAmountRealmSkill} realm.");
                    if (player.HasFreeFullRespec)
                        DisplayMessage(client, "You also have a free level 5 full respec.");
                    DisplayMessage(client, "Give your trainer a respec stone to obtain another respec.");
                }

                if (player.HasLevelLineRespec)
                    DisplayMessage(client, "You have a free single-line respec until your next level.");
                DisplayMessage(client, "Use /respec buy anywhere to purchase a single-line respec.");
                DisplayMessage(client, "Target your trainer and use /respec ALL, /respec REALM or /respec <line name>.");
                return;
            }

            if (args[1].Equals("buy", StringComparison.OrdinalIgnoreCase))
            {
                if (!player.CanBuyRespec)
                {
                    DisplayMessage(client, "Use your existing single-line respec first.");
                    return;
                }

                byte level = player.Level;
                int bought = player.RespecBought;
                client.Out.SendCustomDialog($"Buy a single-line respec for {player.RespecCost} gold? " +
                    $"Next price at this level: {player.LineRespecPrice(bought + 1)} gold. Unused purchases expire on level-up.",
                    (p, response) =>
                    {
                        if (response == 1 && p == player)
                            DisplayMessage(client, p.TryBuyLineRespec(level, bought)
                                ? "Single-line respec purchased. Visit your trainer to use it."
                                : "Purchase failed. Check your funds, level and available respecs.");
                    });
                return;
            }

            if (player.TargetObject is not GameTrainer trainer || !trainer.CanTrain(player))
            {
                DisplayMessage(client, "You must be speaking with your trainer to respec.");
                return;
            }

            Func<GamePlayer, bool> apply;
            switch (args[1].ToLowerInvariant())
            {
                case "all":
                    if (!player.HasFreeFullRespec && player.RespecAmountAllSkill < 1 && player.RespecAmountDOL < 1)
                    {
                        DisplayMessage(client, "You don't seem to have any full skill respecs available.");
                        return;
                    }

                    apply = p => p.RespecAll();
                    break;
                case "realm":
                    if (!player.HasFreeRespec && player.RespecAmountRealmSkill < 1)
                    {
                        DisplayMessage(client, "You don't seem to have any realm skill respecs available.");
                        return;
                    }

                    apply = p => p.RespecRealm();
                    break;
                default:
                    if (!player.HasFreeLineRespec && player.RespecAmountSingleSkill < 1)
                    {
                        DisplayMessage(client, "You don't seem to have any single-line respecs available.");
                        return;
                    }

                    string lineName = string.Join(" ", args, 1, args.Length - 1);
                    Specialization specLine = player.GetSpecializationByName(lineName);
                    if (specLine == null)
                    {
                        DisplayMessage(client, $"No line with name '{lineName}' found.");
                        return;
                    }
                    if (specLine.Level < 2)
                    {
                        DisplayMessage(client, $"Level of {specLine.Name} line is less than 2.");
                        return;
                    }

                    apply = p => p.RespecSingle(specLine) > 0;
                    break;
            }

            // Each dialog owns exactly one request. A declined or superseded dialog leaves nothing queued.
            client.Out.SendCustomDialog("CAUTION: All respec changes are final with no second chance. Proceed carefully!",
                (p, response) => RespecDialogResponse(p, response, apply));
        }

        private void RespecDialogResponse(GamePlayer player, byte response, Func<GamePlayer, bool> apply)
        {
            if (response != 0x01)
                return;

            int specPoints = player.SkillSpecialtyPoints;
            int realmSpecPoints = player.RealmSpecialtyPoints;

            // The player's balance or grace period can change while the dialog is open.
            if (!apply(player))
            {
                DisplayMessage(player, "No respec was used. Check your respecs and trained abilities.");
                return;
            }

            // Assign full points returned
            if (player.SkillSpecialtyPoints > specPoints)
            {
                player.styleComponent.RemoveAllStyles(); // Kill styles
                DisplayMessage(player, "You regain " + (player.SkillSpecialtyPoints - specPoints) + " specialization points!");
            }
            if (player.RealmSpecialtyPoints > realmSpecPoints)
            {
                DisplayMessage(player, "You regain " + (player.RealmSpecialtyPoints - realmSpecPoints) + " realm specialization points!");
            }

            player.RefreshSpecDependantSkills(false);
            player.Out.SendUpdatePlayerSkills(true);
            player.Out.SendUpdatePoints();
            player.Out.SendUpdatePlayer();
            player.SendTrainerWindow();
            player.SaveIntoDatabase();

            ClearRelevantBuffs(player);
        }

        private static void ClearRelevantBuffs(GamePlayer player)
        {
            // Every buff casted on self.
            foreach (ECSGameEffect effect in player.effectListComponent.GetEffects())
            {
                if (effect.SpellHandler?.Caster == player)
                    effect.End();
            }

            // Every pulsing effect (not returned by GetEffects).
            foreach (ECSGameEffect effect in player.effectListComponent.GetPulseEffects())
            {
                if (effect.SpellHandler?.Caster == player)
                    effect.End();
            }

            // Every concentration buff casted on self or on other entities.
            foreach (ECSGameEffect effect in player.effectListComponent.GetConcentrationEffects())
                effect.End();

            // Kill the pet.
            // We could keep charmed pets alive, but since we had to cancel pulsing spells, they would end up attacking the player.
            player.ControlledBrain?.Body.Die(null);
        }
    }
}
