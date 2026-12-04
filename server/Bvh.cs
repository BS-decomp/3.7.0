using System.Numerics;

namespace VlalStrike.Server;

public sealed class Bvh
{
    private struct Node
    {
        public Vector3 Min;
        public Vector3 Max;
        public int Left;
        public int Right;
        public int Start;
        public int Count;
    }

    private readonly Tri[] _tris;
    private readonly int[] _order;
    private Node[] _nodes = new Node[64];
    private int _nodeCount;

    public Bvh(Tri[] tris)
    {
        _tris = tris;
        _order = new int[tris.Length];
        for (int i = 0; i < _order.Length; i++) _order[i] = i;

        if (tris.Length == 0)
        {
            _nodes[0] = new Node { Min = Vector3.Zero, Max = Vector3.Zero, Left = -1, Right = -1, Start = 0, Count = 0 };
            _nodeCount = 1;
            return;
        }

        BuildNode(0, tris.Length, 0);
    }

    private int BuildNode(int start, int count, int depth)
    {
        Vector3 min = new(float.MaxValue);
        Vector3 max = new(float.MinValue);
        Vector3 cmin = new(float.MaxValue);
        Vector3 cmax = new(float.MinValue);
        for (int i = start; i < start + count; i++)
        {
            ref Tri t = ref _tris[_order[i]];
            min = Vector3.Min(min, t.Min);
            max = Vector3.Max(max, t.Max);
            Vector3 c = (t.Min + t.Max) * 0.5f;
            cmin = Vector3.Min(cmin, c);
            cmax = Vector3.Max(cmax, c);
        }

        int nodeIndex = _nodeCount++;
        if (nodeIndex >= _nodes.Length) Array.Resize(ref _nodes, _nodes.Length * 2);

        bool leaf = count <= 8 || depth >= 26;
        if (leaf)
        {
            _nodes[nodeIndex] = new Node { Min = min, Max = max, Left = -1, Right = -1, Start = start, Count = count };
            return nodeIndex;
        }

        Vector3 extent = cmax - cmin;
        int axis = extent.X > extent.Y ? (extent.X > extent.Z ? 0 : 2) : (extent.Y > extent.Z ? 1 : 2);
        Array.Sort(_order, start, count, Comparer<int>.Create((a, b) =>
        {
            Vector3 ca = (_tris[a].Min + _tris[a].Max) * 0.5f;
            Vector3 cb = (_tris[b].Min + _tris[b].Max) * 0.5f;
            float va = axis == 0 ? ca.X : (axis == 1 ? ca.Y : ca.Z);
            float vb = axis == 0 ? cb.X : (axis == 1 ? cb.Y : cb.Z);
            return va.CompareTo(vb);
        }));

        int mid = count / 2;
        int left = BuildNode(start, mid, depth + 1);
        int right = BuildNode(start + mid, count - mid, depth + 1);
        _nodes[nodeIndex] = new Node { Min = min, Max = max, Left = left, Right = right, Start = 0, Count = 0 };
        return nodeIndex;
    }

    public bool Raycast(Vector3 origin, Vector3 direction, float maxDistance, out float distance, out Vector3 normal)
    {
        distance = maxDistance;
        normal = Vector3.Zero;
        if (_tris.Length == 0) return false;

        Vector3 inv = new(
            direction.X != 0 ? 1f / direction.X : float.PositiveInfinity,
            direction.Y != 0 ? 1f / direction.Y : float.PositiveInfinity,
            direction.Z != 0 ? 1f / direction.Z : float.PositiveInfinity);

        bool hit = false;
        Span<int> stack = stackalloc int[128];
        int sp = 0;
        stack[sp++] = 0;

        while (sp > 0)
        {
            int ni = stack[--sp];
            ref Node node = ref _nodes[ni];
            if (!HitBox(node.Min, node.Max, origin, inv, distance)) continue;

            if (node.Count > 0)
            {
                for (int i = node.Start; i < node.Start + node.Count; i++)
                {
                    ref Tri t = ref _tris[_order[i]];
                    if (!HitTriangle(origin, direction, t, out float td, out Vector3 n)) continue;
                    if (td >= distance) continue;
                    distance = td;
                    normal = n;
                    hit = true;
                }
            }
            else
            {
                if (sp + 2 >= stack.Length) continue;
                stack[sp++] = node.Left;
                stack[sp++] = node.Right;
            }
        }
        return hit;
    }

    public void Query(Vector3 min, Vector3 max, List<int> results)
    {
        results.Clear();
        if (_tris.Length == 0) return;

        Span<int> stack = stackalloc int[128];
        int sp = 0;
        stack[sp++] = 0;
        while (sp > 0)
        {
            int ni = stack[--sp];
            ref Node node = ref _nodes[ni];
            if (!Overlaps(node.Min, node.Max, min, max)) continue;

            if (node.Count > 0)
            {
                for (int i = node.Start; i < node.Start + node.Count; i++)
                    results.Add(_order[i]);
            }
            else
            {
                if (sp + 2 >= stack.Length) continue;
                stack[sp++] = node.Left;
                stack[sp++] = node.Right;
            }
        }
    }

    private static bool HitBox(Vector3 min, Vector3 max, Vector3 origin, Vector3 inv, float maxT)
    {
        float t1 = (min.X - origin.X) * inv.X;
        float t2 = (max.X - origin.X) * inv.X;
        float tmin = MathF.Min(t1, t2);
        float tmax = MathF.Max(t1, t2);

        t1 = (min.Y - origin.Y) * inv.Y;
        t2 = (max.Y - origin.Y) * inv.Y;
        tmin = MathF.Max(tmin, MathF.Min(t1, t2));
        tmax = MathF.Min(tmax, MathF.Max(t1, t2));

        t1 = (min.Z - origin.Z) * inv.Z;
        t2 = (max.Z - origin.Z) * inv.Z;
        tmin = MathF.Max(tmin, MathF.Min(t1, t2));
        tmax = MathF.Min(tmax, MathF.Max(t1, t2));

        return tmax >= MathF.Max(tmin, 0f) && tmin < maxT;
    }

    private static bool Overlaps(Vector3 amin, Vector3 amax, Vector3 bmin, Vector3 bmax)
    {
        return amin.X <= bmax.X && amax.X >= bmin.X &&
               amin.Y <= bmax.Y && amax.Y >= bmin.Y &&
               amin.Z <= bmax.Z && amax.Z >= bmin.Z;
    }

    private static bool HitTriangle(Vector3 origin, Vector3 dir, in Tri t, out float distance, out Vector3 normal)
    {
        distance = 0;
        normal = t.Normal;
        Vector3 e1 = t.B - t.A;
        Vector3 e2 = t.C - t.A;
        Vector3 p = Vector3.Cross(dir, e2);
        float det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-8f) return false;

        float inv = 1f / det;
        Vector3 s = origin - t.A;
        float u = Vector3.Dot(s, p) * inv;
        if (u < 0f || u > 1f) return false;

        Vector3 q = Vector3.Cross(s, e1);
        float v = Vector3.Dot(dir, q) * inv;
        if (v < 0f || u + v > 1f) return false;

        distance = Vector3.Dot(e2, q) * inv;
        if (distance < 0f) return false;
        if (Vector3.Dot(normal, dir) > 0f) normal = -normal;
        return true;
    }
}
