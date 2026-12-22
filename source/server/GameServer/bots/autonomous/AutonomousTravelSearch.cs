using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;

namespace DOL.GS;

/// <summary>
/// DR-680/682. One bot's unfinished crossing, approach or transport choice. Replay the planner's
/// normal candidate order on each turn, retaining only exact geometry answers. A pause
/// unwinds before any caller can record a failed crossing, road or service.
/// </summary>
public sealed class AutonomousTravelSearch
{
    public const int SliceMilliseconds = 20;
    public const int QueriesPerSlice = 24;
    public const int RetryMilliseconds = 100;
    private sealed class Pause : Exception { }

    // The caller owns the work between turns. Only synchronous corridor and road
    // checks inside Run participate, even if the next turn runs on another thread.
    [ThreadStatic] private static AutonomousTravelSearch _active;
    internal static AutonomousTravelSearch For(IPathfindingMgr nav) =>
        ReferenceEquals(_active?._nav, nav) ? _active : null;

    private readonly IPathfindingMgr _nav;
    private readonly Zone _zone;
    private readonly Vector3 _from, _goal;
    internal Vector3 Goal => _goal;
    internal AutonomousZoneBoundaryRouting.Step? AvoidReverseOf;
    internal bool MatchesOrigin(IPathfindingMgr nav, Zone zone, Vector3 from) =>
        _nav == nav && _zone == zone && _from == from && !Expired;
    private long _started;
    internal bool Expired => Stopwatch.GetElapsedTime(_started).TotalSeconds >= 30;
    private int _queries;
    private Func<bool> _formationDeadline;
    private readonly record struct Proof(Zone Zone, AutonomousCorridorCache.Key Key, bool Door);
    private Dictionary<Proof, bool> _answers;
    private Proof _partial;
    private Vector3[] _visited;
    private int _count;

    private AutonomousTravelSearch(IPathfindingMgr nav, Zone zone, Vector3 from, Vector3 goal)
    {
        _nav = nav;
        _zone = zone;
        _from = from;
        _goal = goal;
    }

    /// <returns>True or false for a completed search, null to resume on the next turn.</returns>
    public static bool? Run(ref AutonomousTravelSearch pending, IPathfindingMgr nav,
        Zone zone, Vector3 from, Vector3 goal, Func<bool> plan) =>
        TryRun(ref pending, nav, zone, from, goal, plan, out bool found) ? found : null;

    // A completed comparison can legitimately choose no ride. Keep that distinct
    // from pausing before every candidate has been priced and checked.
    internal static bool TryChoose<T>(ref AutonomousTravelSearch pending, GameBot bot, Vector3 goal,
        Func<T> plan, out T choice) where T : class =>
        TryRun(ref pending, PathfindingProvider.Instance, bot.CurrentZone, new(bot.X, bot.Y, bot.Z),
            goal, plan, out choice);

    private static bool TryRun<T>(ref AutonomousTravelSearch pending, IPathfindingMgr nav,
        Zone zone, Vector3 from, Vector3 goal, Func<T> plan, out T result)
    {
        var work = pending;
        pending = null;
        if (work == null || !work.MatchesOrigin(nav, zone, from) || work._goal != goal)
            work = new(nav, zone, from, goal);

        var previous = _active;
        _active = work;
        work._started = Stopwatch.GetTimestamp();
        work._queries = 0;
        try
        {
            result = plan();
            return true;
        }
        catch (Pause)
        {
            pending = work;
            result = default;
            return false;
        }
        finally { _active = previous; }
    }

    // The shared ticket network is built once under a region cache lock. A pause
    // there would force every waiting bot to restart the same cold build.
    internal static T BuildShared<T>(Func<T> build)
    {
        var previous = _active;
        _active = null;
        try { return build(); }
        finally { _active = previous; }
    }

    // New groups are provisional. Their roster may change before the next
    // pass, so keep only completed shared corridor proofs on deferral.
    public static T PlanFormation<T>(IPathfindingMgr nav, Func<bool> expired, Func<T> plan) where T : class
    {
        var previous = _active;
        _active = new AutonomousTravelSearch(nav, null, default, default) { _formationDeadline = expired };
        try { return plan(); }
        catch (Pause) { return null; }
        finally { _active = previous; }
    }

    internal bool TryGet(Zone zone, AutonomousCorridorCache.Key key, bool door, out bool answer)
    {
        answer = false;
        return _answers != null && _answers.TryGetValue(new(zone, key, door), out answer);
    }

    internal void Remember(Zone zone, AutonomousCorridorCache.Key key, bool door, bool answer)
    {
        // The shared zone cache can evict the beginning of a long search between turns.
        // Keep a private copy for this request only, never an answer for changed geometry.
        if (_formationDeadline != null || NavigationGeometryRevision.Read(zone) != key.Revision) return;
        _answers ??= new();
        // The planner bounds the number of candidates. Truncating the memo halfway
        // through one of those lists would repeat the same tail on every turn.
        _answers.TryAdd(new(zone, key, door), answer);
    }

    // A corridor may take up to 16 native queries. Keep its actual visited points so
    // resuming preserves both the segment limit and the existing cycle check.
    internal int Resume(Zone zone, AutonomousCorridorCache.Key key, Span<Vector3> visited)
    {
        if (_count == 0 || _partial != new Proof(zone, key, false)) return 1;
        _visited.AsSpan(0, _count).CopyTo(visited);
        int count = _count;
        _count = 0;
        return count;
    }

    internal void BeforeQuery(Zone zone, AutonomousCorridorCache.Key key, ReadOnlySpan<Vector3> visited = default)
    {
        if (_formationDeadline != null)
        {
            if (_formationDeadline()) throw new Pause();
            return;
        }
        // Always allow one new query, even if reconstructing candidates took a whole slice.
        if (_queries > 0 && (_queries >= QueriesPerSlice ||
            Stopwatch.GetElapsedTime(_started).TotalMilliseconds >= SliceMilliseconds))
        {
            if (visited.Length > 1)
            {
                _partial = new(zone, key, false);
                _visited ??= new Vector3[17];
                visited.CopyTo(_visited);
                _count = visited.Length;
            }
            throw new Pause();
        }
        _queries++;
    }
}
