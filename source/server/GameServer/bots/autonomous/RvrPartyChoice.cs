using System;

namespace DOL.GS;

/// <summary>
/// Comparison only. The frontier scan supplies legal, visible enemies already noticed by this party.
/// These recommendations do not issue commands, change aggro, reserve control or start a retreat.
/// </summary>
public static class RvrPartyChoice
{
    public const int CallRadius = 2_500;
    public const long OpenerWindowMilliseconds = 8_000;

    [Flags]
    public enum Traits : ushort
    {
        None = 0,
        Priority = 1,           // Existing DR objective or operator protection takes precedence.
        SelfDefense = 2,        // Immediate danger, not just an enemy looking at the actor.
        ThreatensHealer = 4,
        Healer = 8,
        Caster = 16,
        Casting = 32,
        Held = 64,              // Already controlled or reserved for control.
        CanControl = 128,       // A ready controller can legally reach and affect this enemy.
        UnderFire = 256,        // Incoming damage, including pets or a damage effect.
        TargetsParty = 512,
    }

    /// <summary>
    /// Key is the positive region/object key. Distance is from the party centre, in world units.
    /// AlliesOn counts allies actively fighting this enemy. Reports counts independent sightings.
    /// Combine sightings into one candidate per key before selecting a target.
    /// </summary>
    public readonly record struct Candidate(long Key, int Distance, int HealthPercent, Traits Flags = Traits.None,
        int AlliesOn = 0, int Reports = 1);

    private static bool Free(in Candidate c) =>
        c.Key > 0 && c.HealthPercent is > 0 and <= 100 && c.Distance >= 0 && c.AlliesOn >= 0 && c.Reports > 0 &&
        (c.Flags & Traits.Held) == 0;

    /// <summary>Index of the shared target, or -1 if every candidate should be left alone.</summary>
    public static int Focus(ReadOnlySpan<Candidate> candidates)
    {
        int best = -1;
        for (int i = 0; i < candidates.Length; ++i)
        {
            ref readonly Candidate candidate = ref candidates[i];
            if (Free(candidate) && (best < 0 || Prefer(candidate, candidates[best], control: false)))
                best = i;
        }
        return best;
    }

    /// <summary>
    /// A separate opening control target, or -1. The caller gates the opening window and caster readiness.
    /// No area-effect geometry is inferred from a distance to the party.
    /// </summary>
    public static int Opener(ReadOnlySpan<Candidate> candidates, int focusIndex)
    {
        if ((uint)focusIndex >= (uint)candidates.Length || !Free(candidates[focusIndex]))
            return -1;
        long focusKey = candidates[focusIndex].Key;
        int best = -1;
        for (int i = 0; i < candidates.Length; ++i)
        {
            ref readonly Candidate candidate = ref candidates[i];
            if (!Free(candidate) || candidate.Key == focusKey || candidate.AlliesOn > 0 ||
                (candidate.Flags & (Traits.CanControl | Traits.UnderFire)) != Traits.CanControl)
                continue;
            if (best < 0 || Prefer(candidate, candidates[best], control: true))
                best = i;
        }
        return best;
    }

    // Keep hard obligations separate from the score so no amount of missing health or distance overrides one.
    private static int Priority(in Candidate c) =>
        ((c.Flags & Traits.Priority) != 0 ? 8 : 0) +
        ((c.Flags & Traits.SelfDefense) != 0 ? 4 : 0) +
        ((c.Flags & Traits.ThreatensHealer) != 0 ? 2 : 0) +
        (c.Distance <= CallRadius ? 1 : 0);

    private static bool Prefer(in Candidate candidate, in Candidate current, bool control)
    {
        int priority = Priority(candidate), other = Priority(current);
        if (priority != other)
            return priority > other;
        if (!control && candidate.AlliesOn != current.AlliesOn)
            return candidate.AlliesOn > current.AlliesOn;
        int score = Score(candidate, control), otherScore = Score(current, control);
        if (score != otherScore)
            return score > otherScore;
        if (candidate.Reports != current.Reports)
            return candidate.Reports > current.Reports;
        return candidate.Distance != current.Distance ? candidate.Distance < current.Distance : candidate.Key < current.Key;
    }

    // Living 1.2.3 first pick and hold order, in hundredths of a point. Control favours healers and
    // leaves wounded targets to the damage group. A stable key settles ties regardless of scan order.
    private static int Score(in Candidate c, bool control)
    {
        int role = (c.Flags & Traits.Healer) != 0 ? (control ? 100 : 90)
            : (c.Flags & Traits.Caster) != 0 ? (control ? 90 : 100)
            : control ? 50 : 40;
        int engaged = (c.Flags & Traits.TargetsParty) != 0 ? (control ? 10 : 5) : 0;
        int casting = (c.Flags & Traits.Casting) != 0 ? 10 : 0;
        int wounds = control ? 0 : (100 - c.HealthPercent) * 15;
        return (role + engaged + casting) * 100 + wounds;
    }

    /// <summary>
    /// Open-field comparison using nearby active combatants, including the asker, and the party's mean
    /// health. Exclude pets, engines and held enemies from the counts. Keep committed groups at their post.
    /// </summary>
    public static bool Disengage(int allies, int enemies, int healthPercent, bool healerReady, bool committed = false)
    {
        if (committed || allies <= 0 || enemies <= allies || healthPercent is <= 0 or > 100)
            return false;

        // Living's 25% health floor and 30% bad-odds threshold. With no opposing healer information,
        // reserve the 38% lost-fight threshold for an injured party with no healer ready.
        double friendly = allies * (0.25 + 0.75 * healthPercent / 100);
        double threshold = !healerReady && healthPercent <= 50 ? 0.38 : 0.30;
        return friendly / (friendly + enemies) < threshold;
    }
}
