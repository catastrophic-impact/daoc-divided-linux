namespace DOL.GS;

/// <summary>Stable per-bot pseudo-randomness: the same id and salt always give the same value.</summary>
public static class BotHash
{
    /// <summary>A well-mixed 64-bit value from an id and a salt (SplitMix64).</summary>
    public static ulong Mix(long id, ulong salt)
    {
        unchecked
        {
            ulong z = (ulong)id + salt * 0x9E3779B97F4A7C15UL + 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }
}
