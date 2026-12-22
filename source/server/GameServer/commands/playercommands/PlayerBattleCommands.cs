using System;
using System.Linq;

namespace DOL.GS.Commands
{
    /// <summary>DR-609: wave survival at the player's spot (WaveSurvivalEvent).</summary>
    [CmdAttribute("&wavestart", ePrivLevel.Player, "Hold your spot against waves of enemy-realm bots (4, 8, 12...)",
        "/wavestart [waves 1-50] [alb|mid|hib]", "/wavestart status", "/wavestop")]
    public sealed class WaveStartCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client?.Player;
            if (player == null) return; // no spam guard: a quick "status" or a repeat must still get its answer
            WaveSurvivalEvent running = PlayerEventArmy.Find<WaveSurvivalEvent>(player);
            if (args.Length > 1 && args[1].Equals("status", StringComparison.OrdinalIgnoreCase))
            {
                DisplayMessage(client, running == null ? "You have no wave survival running."
                    : $"Wave {running.Wave} of {running.Waves}: {running.Alive} attackers alive, {running.Queued} still coming, {running.Killed} fallen.");
                return;
            }
            if (running != null)
            {
                DisplayMessage(client, $"Your wave survival is already running (wave {running.Wave} of {running.Waves}). Use /wavestop to end it.");
                return;
            }
            if (!player.IsAlive)
            {
                DisplayMessage(client, "You cannot start a wave survival while dead.");
                return;
            }
            int waves = WaveSurvivalEvent.DefaultWaves;
            eRealm only = eRealm.None;
            foreach (string arg in args.Skip(1))
            {
                if (int.TryParse(arg, out int n)) waves = n;
                else if (PlayerEventArmy.ParseRealm(arg) is var realm && realm != eRealm.None && realm != player.Realm) only = realm;
                else { DisplaySyntax(client); return; }
            }
            var ev = WaveSurvivalEvent.Create(player, waves, only);
            PlayerEventArmy.Add(ev);
            DisplayMessage(client, $"Wave survival started here: {ev.Waves} waves of " +
                $"{string.Join(" and ", ev.Attackers.Select(GlobalConstants.RealmToName))} attackers at level {ev.Level}. " +
                $"Wave 1 comes in {WaveSurvivalEvent.FirstWaveMilliseconds / 1000} seconds. Use /wavestop to end it.");
        }
    }

    [CmdAttribute("&wavestop", ePrivLevel.Player, "End your wave survival and remove its attackers", "/wavestop")]
    public sealed class WaveStopCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            WaveSurvivalEvent running = PlayerEventArmy.Find<WaveSurvivalEvent>(client?.Player);
            if (running == null) { DisplayMessage(client, "You have no wave survival running."); return; }
            running.End("stopped by /wavestop");
        }
    }

    /// <summary>DR-576: a keep defence against 200 level 50 attackers with siege engines (KeepDefenseEvent).</summary>
    [CmdAttribute("&defstart", ePrivLevel.Player, "Call 200 level 50 enemy bots with siege engines on a keep your realm holds",
        "/defstart [alb|mid|hib] [keep name]", "/defstart status", "/defstop")]
    public sealed class DefStartCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client?.Player;
            if (player == null) return; // no spam guard: a quick "status" or a repeat must still get its answer
            KeepDefenseEvent running = PlayerEventArmy.Any<KeepDefenseEvent>();
            if (args.Length > 1 && args[1].Equals("status", StringComparison.OrdinalIgnoreCase))
            {
                DisplayMessage(client, running == null ? "No keep attack is running."
                    : $"{GlobalConstants.RealmToName(running.Attacker)} on {running.Keep.Name}: {running.Alive} attackers in the field, " +
                      $"{running.Left} still to come, {running.Killed} fallen, {(GameLoop.GameLoopTime - running.StartedTick) / 60_000} of " +
                      $"{KeepDefenseEvent.LimitMinutes} minutes.");
                return;
            }
            if (running != null)
            {
                DisplayMessage(client, $"A keep attack is already running ({GlobalConstants.RealmToName(running.Attacker)} on " +
                    $"{running.Keep.Name}, called by {running.Starter.Name}). Only one runs at a time.");
                return;
            }
            eRealm attacker = eRealm.None;
            string[] rest = args.Skip(1).ToArray();
            if (rest.Length > 0 && PlayerEventArmy.ParseRealm(rest[0]) is var named && named != eRealm.None)
            {
                attacker = named;
                rest = rest.Skip(1).ToArray();
            }
            var keep = KeepDefenseEvent.FindKeep(player, string.Join(" ", rest));
            string refusal = KeepDefenseEvent.Refusal(keep != null, AutonomousRvrKeepPolicy.IsSiegeObjective(keep), keep?.Realm ?? eRealm.None, player.Realm);
            if (refusal != null) { DisplayMessage(client, refusal); return; }
            eRealm[] enemies = PlayerEventArmy.EnemiesOf(keep.Realm);
            if (attacker == keep.Realm) { DisplayMessage(client, "A realm does not attack its own keep."); return; }
            if (attacker == eRealm.None) attacker = enemies[Random.Shared.Next(enemies.Length)];
            var ev = KeepDefenseEvent.Create(player, keep, attacker);
            PlayerEventArmy.Add(ev);
            GameWideAnnouncements.Queue(AnnouncementKind.RvrBattleground,
                $"{KeepDefenseEvent.ArmySize} {GlobalConstants.RealmToName(attacker)} attackers with siege engines march on {keep.Name}!");
            DisplayMessage(client, $"{GlobalConstants.RealmToName(attacker)} attacks {keep.Name}: {KeepDefenseEvent.ArmySize} level 50 " +
                $"attackers in waves of {KeepDefenseEvent.WaveSize}, the first in {KeepDefenseEvent.FirstWaveMilliseconds / 1000} seconds, " +
                $"for up to {KeepDefenseEvent.LimitMinutes} minutes. Use /defstop to call it off.");
        }
    }

    [CmdAttribute("&defstop", ePrivLevel.Player, "Call off the keep attack and remove its attackers and siege engines", "/defstop")]
    public sealed class DefStopCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            KeepDefenseEvent running = PlayerEventArmy.Any<KeepDefenseEvent>();
            if (running == null) { DisplayMessage(client, "No keep attack is running."); return; }
            running.End($"called off by {client.Player.Name}");
        }
    }
}
