// Some bodies have a small hole on one side only, also in the game: the triangles were never there.
// It is closed when the other side of the car is closed at that place and no other part covers it.
using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        internal static Action<string> HoleLog;
        static float PointTri(Vec p, Vec a, Vec b, Vec c)
        {
            Vec u = b - a, v = c - a, w = p - a; double uu = Vec.Dot(u, u), uv = Vec.Dot(u, v), vv = Vec.Dot(v, v), wu = Vec.Dot(w, u), wv = Vec.Dot(w, v), d = uu * vv - uv * uv; if (d < 1e-18) return float.MaxValue;
            double s = (vv * wu - uv * wv) / d, t = (uu * wv - uv * wu) / d; if (s < -0.001 || t < -0.001 || s + t > 1.001) return float.MaxValue; return (w - Times(u, (float)s) - Times(v, (float)t)).Length;
        }

        void CloseHoles()
        {
            if (Path.IndexOf("\\car_models\\", StringComparison.OrdinalIgnoreCase) < 0 || Path.IndexOf("car_template", StringComparison.OrdinalIgnoreCase) < 0) return; var done = new HashSet<Mesh>();
            foreach (var mo in Models.Where(m => m.FileName.IndexOf("_LOD", StringComparison.Ordinal) > 0))
            {
                var flat = new List<Mesh>(); foreach (var p in mo.Parts) { var m = mo.Meshes[p.Shape]; if (m == null || !m.Intact || m.Helper) continue; var w = mo.World(p.Node); if (Math.Abs(w[0] - 1) + Math.Abs(w[5] - 1) + Math.Abs(w[10] - 1) + Math.Abs(w[3]) + Math.Abs(w[7]) + Math.Abs(w[11]) < 1e-3) flat.Add(m); }
                foreach (var m in flat) if (m.NormalAt >= 0 && m.IndexCount > 600 && m.IndexCount < 400000 && done.Add(m)) try { CloseHoles(m, flat); } catch (InvalidOperationException) { }
            }
        }

        bool Covered(Mesh m, Vec p, float tol)
        {
            byte* V = VertexData(m); uint* ix = IndexData(m); for (int t = 0; t < m.IndexCount / 3; t++)
            {
                Vec a = PosOf(V, m, (int)ix[3 * t]), b = PosOf(V, m, (int)ix[3 * t + 1]), c = PosOf(V, m, (int)ix[3 * t + 2]);
                if (Math.Min(a.X, Math.Min(b.X, c.X)) > p.X + tol || Math.Max(a.X, Math.Max(b.X, c.X)) < p.X - tol || Math.Min(a.Y, Math.Min(b.Y, c.Y)) > p.Y + tol || Math.Max(a.Y, Math.Max(b.Y, c.Y)) < p.Y - tol || Math.Min(a.Z, Math.Min(b.Z, c.Z)) > p.Z + tol || Math.Max(a.Z, Math.Max(b.Z, c.Z)) < p.Z - tol) continue;
                if (PointTri(p, a, b, c) <= tol) return true;
            }
            return false;
        }

        void CloseHoles(Mesh m, List<Mesh> others)
        {
            int N = m.VertexCount, T = m.IndexCount / 3, st = m.Stride; byte* V = VertexData(m); uint* ix = IndexData(m); var spot = new Grid(); var id = new int[N]; for (int i = 0; i < N; i++) id[i] = spot.Add(PosOf(V, m, i), 2e-4f);
            var count = new Dictionary<long, int>(Mix.It); Func<int, int, long> key = (a, b) => a < b ? (long)a << 32 | (uint)b : (long)b << 32 | (uint)a;
            for (int t = 0; t < T; t++) for (int k = 0; k < 3; k++) { long e = key(id[ix[3 * t + k]], id[ix[3 * t + (k + 1) % 3]]); int c; count.TryGetValue(e, out c); count[e] = c + 1; }
            var next = new Dictionary<int, int>(); var many = new HashSet<int>();
            for (int t = 0; t < T; t++) for (int k = 0; k < 3; k++) { int a = id[ix[3 * t + k]], b = id[ix[3 * t + (k + 1) % 3]]; if (a == b || count[key(a, b)] != 1) continue; if (next.ContainsKey(b)) many.Add(b); next[b] = a; }       // around the hole the other way
            var seen = new HashSet<int>(); var add = new List<uint>(); Dictionary<int, List<int>> at = null;
            foreach (int s in next.Keys.ToList())
            {
                if (seen.Contains(s)) continue; var loop = new List<int>(); int x = s; while (loop.Count < 12 && !many.Contains(x) && seen.Add(x)) { loop.Add(x); if (!next.TryGetValue(x, out x)) break; } if (loop.Count < 3 || loop.Count > 10 || x != s) continue;
                var p = loop.Select(i => spot.At[i]).ToArray(); int n = p.Length; float span = 0; foreach (var a in p) foreach (var b in p) span = Math.Max(span, (a - b).Length); if (span > 0.4f || span < 0.01f || p.Any(a => Math.Abs(a.X) < 0.05f)) continue;
                // smallest surface across the hole
                var cost = new double[n, n]; var mid = new int[n, n]; for (int len = 2; len < n; len++) for (int i = 0; i + len < n; i++) { int j = i + len; cost[i, j] = double.MaxValue; for (int k = i + 1; k < j; k++) { double c = cost[i, k] + cost[k, j] + Vec.Cross(p[k] - p[i], p[j] - p[i]).Length; if (c < cost[i, j]) { cost[i, j] = c; mid[i, j] = k; } } }
                if (cost[0, n - 1] < 4e-5) continue; var tris = new List<int[]>(); var work = new Stack<int[]>(); work.Push(new[] { 0, n - 1 }); while (work.Count > 0) { var q = work.Pop(); if (q[1] - q[0] < 2) continue; int k = mid[q[0], q[1]]; tris.Add(new[] { q[0], k, q[1] }); work.Push(new[] { q[0], k }); work.Push(new[] { k, q[1] }); }
                var inner = tris.Select(q => Times(p[q[0]] + p[q[1]] + p[q[2]], 1 / 3f)).ToList();
                if (!inner.All(c => Covered(m, new Vec(-c.X, c.Y, c.Z), 0.004f))) continue; if (others.Any(o => inner.Any(c => Covered(o, c, 0.004f)))) continue;
                // a lamp or a lining that starts at the edge means that the hole is meant to be there
                bool lined = false; foreach (var o in others) { if (o == m) continue; byte* W = VertexData(o); int hit = 0; for (int i = 0; i < n; i++) for (int v = 0; v < o.VertexCount; v++) if ((PosOf(W, o, v) - p[i]).Length < 0.0015f) { hit++; break; } if (hit * 2 >= n) { lined = true; break; } } if (lined) continue;
                if (at == null) { at = new Dictionary<int, List<int>>(); for (int i = 0; i < N; i++) { List<int> l; if (!at.TryGetValue(id[i], out l)) at[id[i]] = l = new List<int>(); l.Add(i); } }
                // of the points at each corner take the ones whose direction and picture place belong together
                var face = new Vec(0, 0, 0); foreach (var q in tris) face = face + Vec.Cross(p[q[1]] - p[q[0]], p[q[2]] - p[q[0]]); face = Unit(face); Func<int, Vec> dir = v => { float* f = (float*)(V + (long)v * st + m.NormalAt); return new Vec(f[0], f[1], f[2]); };
                float side = loop.Sum(i => at[i].Select(v => Vec.Dot(dir(v), face)).OrderByDescending(d => Math.Abs(d)).First()) < 0 ? -1 : 1; var pick = new int[n]; float mu = 0, mv = 0; Func<int, float[]> uv = v => { float a = 0, b = 0; if (m.UvAt >= 0) m.Uv(V + (long)v * st, out a, out b); return new[] { a, b }; };
                for (int go = 0; go < 3; go++)
                {
                    for (int i = 0; i < n; i++) { float top = at[loop[i]].Max(v => Vec.Dot(dir(v), face) * side); pick[i] = at[loop[i]].Where(v => Vec.Dot(dir(v), face) * side > top - 0.1f).OrderBy(v => go == 0 ? 0 : Math.Abs(uv(v)[0] - mu) + Math.Abs(uv(v)[1] - mv)).First(); }
                    mu = pick.Select(v => uv(v)[0]).OrderBy(a => a).ElementAt(n / 2); mv = pick.Select(v => uv(v)[1]).OrderBy(a => a).ElementAt(n / 2);
                }
                foreach (var q in tris) foreach (int i in q) add.Add((uint)pick[i]);
                if (HoleLog != null) HoleLog(m.Name.Substring(m.Name.LastIndexOf('/') + 1) + " " + tris.Count + " at " + p[0].X.ToString("0.00") + " " + p[0].Y.ToString("0.00") + " " + p[0].Z.ToString("0.00") + " size " + span.ToString("0.000"));
            }
            if (add.Count == 0) return; long vb = (long)N * st; var own = new NativeBuffer(vb + 4L * (m.IndexCount + add.Count)); NativeBuffer.Copy(V, own.Ptr, vb); NativeBuffer.Copy((byte*)ix, own.Ptr + vb, 4L * m.IndexCount); uint* o2 = (uint*)(own.Ptr + vb) + m.IndexCount; foreach (uint v in add) *o2++ = v;
            if (m.Own != null) m.Own.Dispose(); m.Own = own; m.IndexCount += add.Count; m.Note = (string.IsNullOrEmpty(m.Note) ? "" : m.Note + ", ") + add.Count / 3 + " triangles added that are missing in the game (copied from the other side)";
        }
    }
}