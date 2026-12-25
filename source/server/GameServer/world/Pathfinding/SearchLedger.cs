using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DOL.GS
{
    /// <summary>
    /// daoc-divided-linux: every navmesh path search of a probe run (DAOC_PATHPROBE=1), totalled by who asked and the
    /// code path. Unlike PATHPROBE/NAV_SLOW nothing is sampled or hidden under a time limit. The totals since server
    /// start are rewritten to logs/searches.tsv every 2 seconds; tools/search_report.py reads it.
    /// </summary>
    public static class SearchLedger
    {
        // A search is over budget when any of these is reached. Tiles and time depend on what is already loaded, the
        // distance does not.
        public const int LongDistance = 6_000, WideTiles = 500, SlowMilliseconds = 20;

        public sealed class Row { public long Calls, Over, Far, Wide, Slow, Incomplete, Cut, Refused, Tiles; public double Ms, MaxMs; }

        private static readonly object Gate = new();
        private static readonly Dictionary<(string Who, string Path), Row> Rows = new();
        // A timer, not the next search, writes the file: the last searches of a run must not be lost.
        private static readonly System.Threading.Timer Writer = new(static _ => Write(), null, 2_000, 2_000);

        public static void Add(Row row, double distance, long tiles, double ms, bool incomplete, bool limited = false)
        {
            bool far = distance >= LongDistance, wide = tiles >= WideTiles, slow = ms >= SlowMilliseconds;
            row.Calls++;
            if (far) row.Far++;
            if (wide) row.Wide++;
            if (slow) row.Slow++;
            if (far || wide || slow) row.Over++;
            if (incomplete) row.Incomplete++;
            // Incomplete under a limit: either the limit cut it off or there is no way. Where a path is missing.
            if (incomplete && limited) row.Cut++;
            row.Tiles += tiles;
            row.Ms += ms;
            row.MaxMs = Math.Max(row.MaxMs, ms);
        }

        public static void Record(double distance, long tiles, double ms, bool incomplete, bool limited)
        {
            string who = NavQueryProfile.Actor switch { null => "server", GameBot => "bot", _ => "npc" };
            string path = NavQueryProfile.AskerPath();
            lock (Gate)
            {
                if (!Rows.TryGetValue((who, path), out Row row))
                    Rows[(who, path)] = row = new Row();
                Add(row, distance, Math.Max(0, tiles), ms, incomplete, limited);
            }
        }

        /// <summary>A long search a bot asked for and did not get: listed by who asked, never counted as a search.</summary>
        public static void Refuse()
        {
            var key = ("bot", NavQueryProfile.AskerPath());
            lock (Gate)
            {
                if (!Rows.TryGetValue(key, out Row row)) Rows[key] = row = new Row();
                row.Refused++;
            }
        }

        private static void Write()
        {
            lock (Gate)
            {
                try { File.WriteAllText(Path.Combine("..", "logs", "searches.tsv"), Dump()); }
                catch (IOException) { }
            }
        }

        private static string Dump()
        {
            var text = new StringBuilder("who\tcalls\tover\tfar\twide\tslow\tincomplete\tcut\trefused\ttiles\tms\tmaxMs\tpath\n");
            foreach (var (key, r) in Rows.OrderByDescending(p => p.Value.Ms))
                text.Append(FormattableString.Invariant(
                    $"{key.Who}\t{r.Calls}\t{r.Over}\t{r.Far}\t{r.Wide}\t{r.Slow}\t{r.Incomplete}\t{r.Cut}\t{r.Refused}\t{r.Tiles}\t{r.Ms:F0}\t{r.MaxMs:F0}\t{key.Path}\n"));
            return text.ToString();
        }
    }
}
