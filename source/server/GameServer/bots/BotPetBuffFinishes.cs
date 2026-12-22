using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// The last finished cast of each pet buff and the pet it went to (DR-011). A Druid recast its pet procs (Touch, Clutch,
    /// Embrace of Nature) right after they finished, because its check still saw the pet without them. Pure.
    /// </summary>
    public sealed class BotPetBuffFinishes
    {
        private readonly Dictionary<int, (long Tick, object Pet)> _last = new();

        public void Note(int spellId, object pet, long now)
        {
            if (pet != null)
                _last[spellId] = (now, pet);
        }

        /// <summary>Cast to the end on this same pet less than <paramref name="milliseconds"/> ago. A resummoned pet is another object.</summary>
        public bool Within(int spellId, object pet, long now, long milliseconds) =>
            pet != null && _last.TryGetValue(spellId, out var last) && ReferenceEquals(last.Pet, pet) && now - last.Tick < milliseconds;
    }
}
