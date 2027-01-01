using System;
using System.Linq;
using System.Text;
using System.Threading;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
    /// <summary>Ephemeral, owner-only player UI. No bot upkeep or persistent NPC records.</summary>
    public sealed class PlayerCharmSelectionMenu : GameNPC
    {
        public const int LifetimeMilliseconds = 600_000;
        public const int PageSize = 12;
        private const string MenuKey = "OfflineDAoC.PlayerCharmMenu";
        private const string ChoiceKey = "OfflineDAoC.PlayerCharmChoice";
        private sealed record Choice(int SpellId, int Level, ushort Region, long Expires, DbMob Template);
        private readonly GamePlayer _owner;
        private readonly Spell _spell;
        private readonly SpellLine _line;
        private DbMob[] _choices;
        private DbMinstrelPet[] _saved; // daoc-divided-linux: the collector's saved pets, parallel to _choices
        private bool _deleting;
        private readonly int _level;
        private readonly long _expires;
        private readonly GameObject _previousTarget;
        private ECSGameTimer _timer;
        private int _page;
        private int _closed;

        private PlayerCharmSelectionMenu(GamePlayer owner, Spell spell, SpellLine line, DbMob[] choices)
        {
            _owner = owner;
            _spell = spell;
            _line = line;
            _choices = choices;
            _level = owner.Level;
            _expires = GameLoop.GameLoopTime + LifetimeMilliseconds;
            _previousTarget = owner.TargetObject;
            Name = "Pet List";
            Realm = owner.Realm;
            Model = 150;
            Size = 1;
            Level = 1;
            Flags = eFlags.PEACE | eFlags.DONTSHOWNAME;
            LoadedFromScript = true;
            X = owner.X;
            Y = owner.Y;
            Z = owner.Z;
            CurrentRegion = owner.CurrentRegion;
        }

        public static bool Supports(GamePlayer owner, Spell spell) => spell?.SpellType == eSpellType.Charm &&
            spell.ID == CharmPets.SummonSpellId && CharmPets.IsCollector(owner);

        private static bool CanChoose(GamePlayer owner, Spell spell) => Supports(owner, spell) &&
            owner.IsAlive && owner.ObjectState == eObjectState.Active && owner.CurrentRegion != null &&
            !owner.CurrentRegion.IsCapitalCity && owner.ControlledBrain == null;

        /// <summary>Why the list did not open.</summary>
        public static string RefusalReason(bool hasPet) =>
            hasPet ? "Release your existing pet first." : "Use this while alive, outside a capital city.";

        public static void Open(GamePlayer owner, Spell spell, SpellLine line)
        {
            owner.TempProperties.GetProperty<PlayerCharmSelectionMenu>(MenuKey)?.Close();
            owner.TempProperties.RemoveProperty(ChoiceKey);
            if (!CanChoose(owner, spell))
            {
                Tell(owner, RefusalReason(owner.ControlledBrain != null));
                return;
            }
            DbMinstrelPet[] saved = CharmPets.List(owner);
            if (saved.Length == 0)
            {
                Tell(owner, "Your pet list is empty. Charm a monster to add it.");
                return;
            }
            var menu = new PlayerCharmSelectionMenu(owner, spell, line, saved.Select(CharmPets.Template).ToArray())
                { _saved = saved };
            if (!menu.AddToWorld())
            {
                menu.Delete();
                Tell(owner, "The pet list could not open. Please try again.");
                return;
            }
            owner.TempProperties.SetProperty(MenuKey, menu);
            menu._timer = new ECSGameTimer(menu, _ =>
            {
                if (!menu.IsCurrent()) { menu.Close(); return 0; }
                return 5000;
            }, 5000);
            menu.ShowPage();
        }

        private bool IsCurrent() => _closed == 0 && GameLoop.GameLoopTime < _expires &&
            CanChoose(_owner, _spell) && _owner.Level == _level &&
            _owner.CurrentRegion == CurrentRegion && _owner.IsWithinRadius(this, 512) &&
            _owner.Client?.ClientState == GameClient.eClientState.Playing;

        public static string ChoiceLabel(int index, string name) =>
            $"{index + 1}: {name.Replace('[', '(').Replace(']', ')').Replace('\n', ' ').Replace('\r', ' ')}";

        /// <summary>The saved pet list: pick one to summon, or switch to deleting entries.</summary>
        public static string BuildSavedPage(DbMob[] choices, int page, bool deleting)
        {
            int pages = Math.Max(1, (choices.Length + PageSize - 1) / PageSize);
            page = Math.Clamp(page, 0, pages - 1);
            var text = new StringBuilder(deleting
                ? "Choose a pet to DELETE from your list.\n"
                : "Choose a pet to summon. It stays in your list.\n");
            text.Append($"Page {page + 1}/{pages}\n\n");
            for (int i = page * PageSize; i < Math.Min(choices.Length, (page + 1) * PageSize); i++)
                text.Append('[').Append(SavedLabel(i, choices[i])).Append("]\n");
            if (page > 0) text.Append("[Previous]  ");
            if (page + 1 < pages) text.Append("[Next]  ");
            text.Append(deleting ? "[Back]  " : "[Delete a pet]  ");
            text.Append("[Cancel]");
            return text.ToString();
        }

        public static string SavedLabel(int index, DbMob mob) =>
            $"{ChoiceLabel(index, mob.Name)}, level {mob.Level} ({CharmCreatureRoles.Label(CharmCreatureRoles.Classify(mob))})";

        private void ShowPage()
        {
            _owner.TargetObject = this;
            _owner.Out.SendChangeTarget(this);
            _owner.Out.SendMessage(BuildSavedPage(_choices, _page, _deleting), eChatType.CT_Say, eChatLoc.CL_PopupWindow);
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!ReferenceEquals(source, _owner)) return false;
            if (!IsCurrent()) { Close(); return false; }
            if (text == "Cancel") { Close(); return true; }
            if (text == "Next" || text == "Previous")
            {
                _page = Math.Clamp(_page + (text == "Next" ? 1 : -1), 0, (_choices.Length - 1) / PageSize);
                ShowPage();
                return true;
            }
            if (text == "Delete a pet" || text == "Back")
            {
                _deleting = text != "Back";
                ShowPage();
                return true;
            }
            int index = -1;
            for (int i = _page * PageSize; i < Math.Min(_choices.Length, (_page + 1) * PageSize); i++)
                if (string.Equals(text, SavedLabel(i, _choices[i]), StringComparison.OrdinalIgnoreCase)) { index = i; break; }
            if (index < 0) return false;
            if (_deleting)
            {
                CharmPets.Delete(_saved[index]);
                Tell(_owner, $"{_saved[index].Name} is removed from your pet list.");
                _saved = _saved.Where((_, i) => i != index).ToArray();
                _choices = _choices.Where((_, i) => i != index).ToArray();
                if (_choices.Length == 0) { Close(); return true; }
                _page = Math.Min(_page, (_choices.Length - 1) / PageSize);
                ShowPage();
                return true;
            }
            // Recheck spell ownership after any training/respec while this menu was open.
            bool learned = _owner.GetAllUsableSkills().Any(entry => entry.Item1 is Spell known && known.ID == _spell.ID) ||
                _owner.GetAllUsableListSpells().Any(entry => entry.Item2.OfType<Spell>().Any(known => known.ID == _spell.ID));
            if (!learned) { Close(); Tell(_owner, "Summon Pet is no longer available."); return true; }
            if (!Close()) return false;
            _owner.TempProperties.SetProperty(ChoiceKey, new Choice(_spell.ID, _level, _owner.CurrentRegionID,
                GameLoop.GameLoopTime + 30_000, _choices[index]));
            if (!_owner.CastSpell(_spell, _line))
            {
                _owner.TempProperties.RemoveProperty(ChoiceKey);
                Tell(_owner, "The summon could not start. Cast Summon Pet again.");
            }
            return true;
        }

        public static DbMob TakeChoice(GamePlayer owner, Spell spell)
        {
            Choice choice = owner.TempProperties.GetProperty<Choice>(ChoiceKey);
            owner.TempProperties.RemoveProperty(ChoiceKey);
            return choice != null && choice.SpellId == spell.ID && choice.Level == owner.Level &&
                choice.Region == owner.CurrentRegionID && GameLoop.GameLoopTime < choice.Expires && CanChoose(owner, spell)
                ? choice.Template : null;
        }

        private bool Close()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0) return false;
            _timer?.Stop();
            _timer = null;
            if (ReferenceEquals(_owner.TempProperties.GetProperty<PlayerCharmSelectionMenu>(MenuKey), this))
                _owner.TempProperties.RemoveProperty(MenuKey);
            if (ReferenceEquals(_owner.TargetObject, this))
            {
                _owner.TargetObject = _previousTarget?.ObjectState == eObjectState.Active &&
                    _previousTarget.CurrentRegion == _owner.CurrentRegion ? _previousTarget : null;
                if (_owner.Client?.ClientState == GameClient.eClientState.Playing)
                    _owner.Out.SendChangeTarget(_owner.TargetObject);
            }
            Delete();
            return true;
        }

        private static void Tell(GamePlayer player, string text) =>
            player.Out.SendMessage(text, eChatType.CT_System, eChatLoc.CL_SystemWindow);
    }
}
