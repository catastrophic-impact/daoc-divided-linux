using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Threading;

namespace DOL.GS;

/// <summary>
/// daoc-divided-linux: the walkable point of each camp anchor, kept between catalog rebuilds and server starts
/// (data/camp-points.txt). Working these out is tens of thousands of path queries, and they only depend on the mesh.
/// An anchor without a walkable point is remembered too, or it would be searched again on every rebuild. A zone's
/// entries are dropped when the size of its navmesh file changes. Delete the file to start over.
/// </summary>
public sealed class CampPointCache
{
    /// <summary>Raise when the way a camp point is chosen changes.</summary>
    private const string Header = "camp-points 1";
    private const int Capacity = 200_000;

    private readonly ConcurrentDictionary<(ushort Zone, int X, int Y, int Z), Vector3?> _points = new();
    private readonly Func<ushort, long> _meshSize;
    private int _changes;

    public CampPointCache(Func<ushort, long> meshSize) => _meshSize = meshSize;

    public int Count => _points.Count;

    /// <summary>True when the anchor is known; <paramref name="point"/> is null when it has no walkable point.</summary>
    public bool TryGet(ushort zone, int x, int y, int z, out Vector3? point) => _points.TryGetValue((zone, x, y, z), out point);

    public void Store(ushort zone, int x, int y, int z, Vector3? point)
    {
        if (_points.Count >= Capacity) _points.Clear();
        _points[(zone, x, y, z)] = point;
        Interlocked.Increment(ref _changes);
    }

    public void Load(string path)
    {
        if (!File.Exists(path)) return;
        var current = new Dictionary<ushort, bool>();
        var sizes = new Dictionary<ushort, long>();
        using var reader = new StreamReader(path);
        if (reader.ReadLine() != Header) return;
        for (string line = reader.ReadLine(); line != null; line = reader.ReadLine())
        {
            string[] f = line.Split(' ');
            // "m zone size" comes before that zone's anchors; "a zone x y z [px py pz]" is one anchor.
            if (f.Length == 3 && f[0] == "m" && ushort.TryParse(f[1], out ushort meshZone) && long.TryParse(f[2], out long size))
                current[meshZone] = size == _meshSize(meshZone);
            else if ((f.Length == 5 || f.Length == 8) && f[0] == "a" && ushort.TryParse(f[1], out ushort zone) &&
                     current.TryGetValue(zone, out bool same) && same &&
                     int.TryParse(f[2], out int x) && int.TryParse(f[3], out int y) && int.TryParse(f[4], out int z))
            {
                if (f.Length == 5) _points[(zone, x, y, z)] = null;
                else if (Number(f[5], out float px) && Number(f[6], out float py) && Number(f[7], out float pz))
                    _points[(zone, x, y, z)] = new Vector3(px, py, pz);
            }
        }
    }

    private static bool Number(string text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    /// <summary>Writes the file when something was added since the last save.</summary>
    public void SaveIfChanged(string path)
    {
        if (Interlocked.Exchange(ref _changes, 0) == 0) return;
        var byZone = new SortedDictionary<ushort, List<string>>();
        foreach (var (key, point) in _points)
        {
            if (!byZone.TryGetValue(key.Zone, out List<string> lines)) byZone[key.Zone] = lines = new();
            string line = $"a {key.Zone} {key.X} {key.Y} {key.Z}";
            if (point is Vector3 p) line += FormattableString.Invariant($" {p.X} {p.Y} {p.Z}");
            lines.Add(line);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
        using (var writer = new StreamWriter(path + ".tmp"))
        {
            writer.WriteLine(Header);
            foreach (var (zone, lines) in byZone)
            {
                writer.WriteLine($"m {zone} {_meshSize(zone)}");
                foreach (string line in lines) writer.WriteLine(line);
            }
        }
        File.Move(path + ".tmp", path, true);
    }
}
