using System.Numerics;

namespace VlalStrike.Server;

/// <summary>
/// Walkable point graph built from the map's solid triangles.
/// Nodes sit on floor-like surfaces; links allow walking, stepping up,
/// dropping down and jumping. A* routes around walls and up ledges.
/// </summary>
public sealed class NavMesh
{
    public sealed class Node
    {
        public Vector3 Pos;
        public readonly List<Link> Links = new();
    }

    public readonly struct Link
    {
        public readonly int To;
        public readonly bool Jump;
        public readonly float Cost;

        public Link(int to, bool jump, float cost)
        {
            To = to;
            Jump = jump;
            Cost = cost;
        }
    }

    public Node[] Nodes = Array.Empty<Node>();

    private readonly Dictionary<(int X, int Z), List<int>> _byXZ = new();
    private float[] _g = Array.Empty<float>();
    private int[] _came = Array.Empty<int>();
    private bool[] _cameJump = Array.Empty<bool>();
    private int[] _seen = Array.Empty<int>();
    private int[] _closed = Array.Empty<int>();
    private int _query;
    private MapData? _map;

    private const float Step = 0.8f;
    private const float MaxStepUp = 0.45f;
    private const float MaxJumpUp = 1.38f;
    private const float MaxJumpDist = 2.7f;
    private const float MaxDrop = 6f;

    public static NavMesh Build(MapData map)
    {
        NavMesh nav = new() { _map = map };
        Dictionary<(int X, int Z, int Y), int> index = new();
        List<Node> nodes = new();
        List<int> cache = new();

        foreach (Tri tri in map.Solid)
        {
            if (tri.Normal.Y < 0.5f) continue;

            float minX = MathF.Min(tri.A.X, MathF.Min(tri.B.X, tri.C.X));
            float maxX = MathF.Max(tri.A.X, MathF.Max(tri.B.X, tri.C.X));
            float minZ = MathF.Min(tri.A.Z, MathF.Min(tri.B.Z, tri.C.Z));
            float maxZ = MathF.Max(tri.A.Z, MathF.Max(tri.B.Z, tri.C.Z));

            int ix0 = (int)MathF.Floor(minX / Step);
            int ix1 = (int)MathF.Ceiling(maxX / Step);
            int iz0 = (int)MathF.Floor(minZ / Step);
            int iz1 = (int)MathF.Ceiling(maxZ / Step);

            for (int ix = ix0; ix <= ix1; ix++)
            {
                float x = ix * Step;
                for (int iz = iz0; iz <= iz1; iz++)
                {
                    float z = iz * Step;
                    if (!PointInTriangle(x, z, tri, out float y)) continue;

                    int iy = (int)MathF.Round(y / 0.40f);
                    (int, int, int) key = (ix, iz, iy);
                    if (index.ContainsKey(key)) continue;

                    Vector3 pos = new(x, y + 0.02f, z);
                    if (!Collision.TryFit(map, ref pos, cache, 0.14f)) continue;
                    if (!map.TryGroundHeight(pos, 0.12f, 0.5f, out float ground)) continue;
                    if (MathF.Abs(ground - y) > 0.26f) continue;

                    index[key] = nodes.Count;
                    nodes.Add(new Node { Pos = new Vector3(x, ground + 0.02f, z) });
                }
            }
        }

        // Small platforms can fall between grid points; add triangle centroids too.
        foreach (Tri tri in map.Solid)
        {
            if (tri.Normal.Y < 0.5f) continue;
            Vector3 center = (tri.A + tri.B + tri.C) / 3f;
            int ix = (int)MathF.Round(center.X / Step);
            int iz = (int)MathF.Round(center.Z / Step);
            int iy = (int)MathF.Round(center.Y / 0.40f);
            (int, int, int) key = (ix, iz, iy);
            if (index.ContainsKey(key)) continue;

            Vector3 pos = new(center.X, center.Y + 0.02f, center.Z);
            if (!Collision.TryFit(map, ref pos, cache, 0.14f)) continue;
            if (!map.TryGroundHeight(pos, 0.12f, 0.5f, out float ground)) continue;
            if (MathF.Abs(ground - center.Y) > 0.26f) continue;

            index[key] = nodes.Count;
            nodes.Add(new Node { Pos = new Vector3(center.X, ground + 0.02f, center.Z) });
        }
        nav.Nodes = nodes.ToArray();

        for (int i = 0; i < nav.Nodes.Length; i++)
        {
            Node node = nav.Nodes[i];
            int ix = (int)MathF.Round(node.Pos.X / Step);
            int iz = (int)MathF.Round(node.Pos.Z / Step);
            if (!nav._byXZ.TryGetValue((ix, iz), out List<int>? list))
            {
                list = new List<int>();
                nav._byXZ[(ix, iz)] = list;
            }
            list.Add(i);
        }

        for (int i = 0; i < nav.Nodes.Length; i++)
        {
            Node a = nav.Nodes[i];
            int ix = (int)MathF.Round(a.Pos.X / Step);
            int iz = (int)MathF.Round(a.Pos.Z / Step);

            for (int dx = -3; dx <= 3; dx++)
            {
                for (int dz = -3; dz <= 3; dz++)
                {
                    if (!nav._byXZ.TryGetValue((ix + dx, iz + dz), out List<int>? list)) continue;
                    foreach (int j in list)
                    {
                        if (j <= i) continue;
                        Node b = nav.Nodes[j];
                        float ddx = b.Pos.X - a.Pos.X;
                        float ddz = b.Pos.Z - a.Pos.Z;
                        float hd2 = ddx * ddx + ddz * ddz;
                        if (hd2 > MaxJumpDist * MaxJumpDist || hd2 < 0.05f) continue;

                        float hd = MathF.Sqrt(hd2);
                        float dy = b.Pos.Y - a.Pos.Y;
                        if (dy > MaxJumpUp || dy < -MaxDrop) continue;

                        bool ground = GroundContinuous(map, a.Pos, b.Pos, cache);
                        bool walk = ground && dy <= MaxStepUp && dy >= -0.55f;
                        bool gapJump = !ground && dy >= -0.35f && dy <= MaxJumpUp && hd <= 2.45f;
                        bool upJump = dy > MaxStepUp && dy <= MaxJumpUp && hd <= MaxJumpDist;
                        bool drop = dy < -0.55f;

                        bool jump = false;
                        if (walk)
                        {
                            // plain walk / stairs
                        }
                        else if (gapJump || upJump)
                        {
                            if (!JumpClear(map, a.Pos, b.Pos, cache)) continue;
                            jump = true;
                        }
                        else if (drop)
                        {
                            // walking off a ledge; gravity does the rest
                        }
                        else
                        {
                            continue;
                        }

                        float cost = hd + MathF.Abs(dy) * 0.40f + (jump ? 1.4f : 0f) + (drop ? 0.5f : 0f);
                        a.Links.Add(new Link(j, jump, cost));

                        bool reverseJump = jump && !walk && dy >= -0.35f && dy <= 0.35f;
                        b.Links.Add(new Link(i, reverseJump, cost));
                    }
                }
            }
        }

        return nav;
    }

    /// <summary>
    /// Finds a route to a point. Start and goal nodes are chosen with a height
    /// penalty so a player standing on a platform is not replaced by the floor
    /// directly underneath it.
    /// </summary>
    public bool FindPath(Vector3 from, Vector3 to, List<Vector3> path, List<bool> jumps)
    {
        path.Clear();
        jumps.Clear();
        if (Nodes.Length == 0) return false;

        List<int> starts = NearestNodes(from, 3.2f, 2.2f, 2);
        if (starts.Count == 0) starts = NearestNodes(from, 6.0f, 4.0f, 2);
        if (starts.Count == 0) return false;

        List<int> goals = NearestNodes(to, 5.0f, 2.8f, 8);
        if (goals.Count == 0) goals = NearestNodes(to, 7.0f, 5.0f, 8);
        if (goals.Count == 0) return false;

        foreach (int start in starts)
        {
            foreach (int goal in goals)
            {
                if (TryAStar(start, goal, out List<int> seq, out List<bool> seqJump))
                {
                    BuildSmoothedPath(seq, seqJump, path, jumps);
                    return path.Count > 0;
                }
            }
        }
        return false;
    }

    private bool TryAStar(int start, int goal, out List<int> seq, out List<bool> seqJump)
    {
        seq = new List<int>();
        seqJump = new List<bool>();
        EnsureArrays();
        _query++;
        PriorityQueue<int, float> open = new();
        _seen[start] = _query;
        _closed[start] = 0;
        _g[start] = 0f;
        _came[start] = -1;
        _cameJump[start] = false;
        open.Enqueue(start, Heuristic(start, goal));

        int expanded = 0;
        while (open.TryDequeue(out int current, out _))
        {
            if (_closed[current] == _query) continue;
            _closed[current] = _query;
            if (current == goal) break;
            if (++expanded > 20000) return false;

            foreach (Link link in Nodes[current].Links)
            {
                if (_closed[link.To] == _query) continue;
                float next = _g[current] + link.Cost;
                if (_seen[link.To] == _query && next >= _g[link.To]) continue;
                _seen[link.To] = _query;
                _g[link.To] = next;
                _came[link.To] = current;
                _cameJump[link.To] = link.Jump;
                open.Enqueue(link.To, next + Heuristic(link.To, goal));
            }
        }

        if (_closed[goal] != _query) return false;

        List<int> reversed = new();
        for (int node = goal; node != -1; node = _came[node])
        {
            reversed.Add(node);
            if (reversed.Count > 20000) break;
        }
        reversed.Reverse();
        seq.AddRange(reversed);
        seqJump.Add(false);
        for (int i = 1; i < reversed.Count; i++) seqJump.Add(_cameJump[reversed[i]]);
        return true;
    }

    private void BuildSmoothedPath(List<int> seq, List<bool> seqJump, List<Vector3> path, List<bool> jumps)
    {
        if (seq.Count == 0) return;
        path.Add(Nodes[seq[0]].Pos);
        jumps.Add(false);
        if (seq.Count == 1) return;

        int cur = 0;
        while (cur < seq.Count - 1)
        {
            int best = cur + 1;
            for (int k = cur + 2; k < seq.Count && k <= cur + 5; k++)
            {
                bool hasJump = false;
                for (int m = cur + 1; m <= k; m++)
                {
                    if (seqJump[m]) { hasJump = true; break; }
                }
                if (hasJump) break;
                if (!WalkLine(Nodes[seq[cur]].Pos, Nodes[seq[k]].Pos)) break;
                best = k;
            }
            path.Add(Nodes[seq[best]].Pos);
            jumps.Add(seqJump[best]);
            cur = best;
        }
    }

    private bool WalkLine(Vector3 a, Vector3 b)
    {
        if (_map == null) return true;
        return GroundContinuous(_map, a, b, new List<int>());
    }

    /// <summary>Nearest node with a vertical penalty; best matches the caller's level.</summary>
    public int NearestNode(Vector3 position, float maxDistance, float maxHeight)
    {
        List<int> list = NearestNodes(position, maxDistance, maxHeight, 1);
        return list.Count > 0 ? list[0] : -1;
    }

    public List<int> NearestNodes(Vector3 position, float maxDistance, float maxHeight, int count)
    {
        List<(int Index, float Score)> best = new(count + 1);
        for (int i = 0; i < Nodes.Length; i++)
        {
            Vector3 node = Nodes[i].Pos;
            float dy = MathF.Abs(node.Y - position.Y);
            if (dy > maxHeight) continue;
            float dx = node.X - position.X;
            float dz = node.Z - position.Z;
            float hd = MathF.Sqrt(dx * dx + dz * dz);
            if (hd > maxDistance) continue;
            float score = hd + dy * 2.4f;
            if (best.Count == count && score >= best[^1].Score) continue;
            int at = best.Count;
            while (at > 0 && best[at - 1].Score > score) at--;
            best.Insert(at, (i, score));
            if (best.Count > count) best.RemoveAt(best.Count - 1);
        }
        List<int> result = new(best.Count);
        foreach ((int index, _) in best) result.Add(index);
        return result;
    }

    public int RandomNode(Random rng) => Nodes.Length == 0 ? -1 : rng.Next(Nodes.Length);

    private void EnsureArrays()
    {
        if (_g.Length == Nodes.Length) return;
        _g = new float[Nodes.Length];
        _came = new int[Nodes.Length];
        _cameJump = new bool[Nodes.Length];
        _seen = new int[Nodes.Length];
        _closed = new int[Nodes.Length];
        _query = 0;
    }

    private float Heuristic(int from, int to)
    {
        Vector3 a = Nodes[from].Pos;
        Vector3 b = Nodes[to].Pos;
        float dx = a.X - b.X;
        float dz = a.Z - b.Z;
        return MathF.Sqrt(dx * dx + dz * dz) + MathF.Abs(a.Y - b.Y) * 0.55f;
    }

    /// <summary>True when the floor is continuous enough to walk between the points.</summary>
    private static bool GroundContinuous(MapData map, Vector3 a, Vector3 b, List<int> cache)
    {
        float top = MathF.Max(a.Y, b.Y);
        for (int k = 1; k <= 4; k++)
        {
            float t = k / 5f;
            Vector3 p = Vector3.Lerp(a, b, t);
            float expected = a.Y + (b.Y - a.Y) * t;

            Vector3 origin = new(p.X, expected + 0.55f, p.Z);
            if (!map.Bvh.Raycast(origin, -Vector3.UnitY, 1.15f, out float hit, out _)) return false;
            float ground = origin.Y - hit;
            if (MathF.Abs(ground - expected) > 0.42f) return false;

            Vector3 probe = new(p.X, ground + 0.06f, p.Z);
            if (!Collision.TryFit(map, ref probe, cache, 0.20f)) return false;
            if (map.Bvh.Raycast(probe + new Vector3(0f, 0.2f, 0f), Vector3.UnitY,
                    Collision.Height - 0.25f, out _, out _)) return false;

            // Make sure we did not just hit the top of a wall/roof far above the lower point.
            if (ground > top + 0.25f) return false;
        }
        return true;
    }

    private static bool JumpClear(MapData map, Vector3 a, Vector3 b, List<int> cache)
    {
        float top = MathF.Max(a.Y, b.Y);
        for (int k = 1; k <= 5; k++)
        {
            Vector3 p = Vector3.Lerp(a, b, k / 6f);
            Vector3 probe = new(p.X, top + 0.12f, p.Z);
            if (!Collision.TryFit(map, ref probe, cache, 0.28f)) return false;
        }

        if (!map.TryGroundHeight(b, 0.20f, 0.55f, out float land)) return false;
        if (MathF.Abs(land - b.Y) > 0.30f) return false;

        if (map.Bvh.Raycast(b + new Vector3(0f, 0.2f, 0f), Vector3.UnitY,
                Collision.Height - 0.25f, out _, out _)) return false;
        if (map.Bvh.Raycast(a + new Vector3(0f, 0.2f, 0f), Vector3.UnitY,
                Collision.Height - 0.25f, out _, out _)) return false;
        return true;
    }

    private static bool PointInTriangle(float px, float pz, in Tri t, out float y)
    {
        float ax = t.A.X, az = t.A.Z;
        float bx = t.B.X, bz = t.B.Z;
        float cx = t.C.X, cz = t.C.Z;

        float det = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
        if (MathF.Abs(det) < 1e-7f)
        {
            y = 0f;
            return false;
        }

        float l1 = ((bz - cz) * (px - cx) + (cx - bx) * (pz - cz)) / det;
        float l2 = ((cz - az) * (px - cx) + (ax - cx) * (pz - cz)) / det;
        float l3 = 1f - l1 - l2;
        if (l1 < -0.03f || l2 < -0.03f || l3 < -0.03f)
        {
            y = 0f;
            return false;
        }

        y = l1 * t.A.Y + l2 * t.B.Y + l3 * t.C.Y;
        return true;
    }
}
