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
            if (Path.IndexOf("\\car_models\\", StringComparison.OrdinalIgnoreCase) < 0 || Path.IndexOf("car_template", StringComparison.OrdinalIgnoreCase) < 0 && Path.IndexOf("cockpit_template", StringComparison.OrdinalIgnoreCase) < 0) return; var done = new HashSet<Mesh>();
            foreach (var mo in Models.Where(m => m.FileName.IndexOf("_LOD", StringComparison.Ordinal) > 0 || m.FileName.EndsWith("_cockpit", StringComparison.OrdinalIgnoreCase)))
            {
                var flat = new List<Mesh>(); var hung = new List<Mesh>(); foreach (var p in mo.Parts) { var m = mo.Meshes[p.Shape]; if (m == null || !m.Intact || m.Helper) continue; hung.Add(m); var w = mo.World(p.Node); if (Math.Abs(w[0] - 1) + Math.Abs(w[5] - 1) + Math.Abs(w[10] - 1) + Math.Abs(w[3]) + Math.Abs(w[7]) + Math.Abs(w[11]) < 1e-3) flat.Add(m); }
                foreach (var m in flat) if (m.NormalAt >= 0 && (m.IndexCount > 600 || m.IndexCount > 90 && m.LostTriangles > 0) && m.IndexCount < 400000 && done.Add(m)) { if (m.Gaps > 0 && !(complete.Contains(m) && m.LostTriangles == 0) && Environment.GetEnvironmentVariable("NOHALF") == null) try { OtherHalf(m); } catch (InvalidOperationException) { } try { CloseHoles(m, flat); } catch (InvalidOperationException) { } }
                // seats, mirrors and wheels have a place of their own: they are looked at by themselves
                foreach (var m in hung) if (m.Gaps > 0 && m.NormalAt >= 0 && (m.IndexCount > 600 || m.IndexCount > 90 && m.LostTriangles > 0) && m.IndexCount < 400000 && done.Add(m)) { if (m.Gaps > 0 && !(complete.Contains(m) && m.LostTriangles == 0) && Environment.GetEnvironmentVariable("NOHALF") == null) try { OtherHalf(m); } catch (InvalidOperationException) { } try { CloseHoles(m, new List<Mesh> { m }); } catch (InvalidOperationException) { } }
            }
        }

        /// <summary>The triangles of a part sorted into boxes, to find quickly what lies at a place.</summary>
        sealed class Boxes
        {
            public byte* At; public int Count; public Vec Low; public float Size; public int X, Y, Z; public List<int>[] Cell;
            public const float Edge = 0.005f;
            public int Of(float v, float low, int n) { int i = (int)Math.Floor((v - low) / Size); return i < 0 ? 0 : i >= n ? n - 1 : i; }
        }
        readonly Dictionary<Mesh, Boxes> boxes = new Dictionary<Mesh, Boxes>();
        Boxes BoxesOf(Mesh m)
        {
            byte* V = VertexData(m); Boxes b; if (boxes.TryGetValue(m, out b) && b.At == V && b.Count == m.IndexCount) return b; uint* ix = IndexData(m); int T = m.IndexCount / 3; b = new Boxes { At = V, Count = m.IndexCount };
            Vec lo = new Vec(1e9f, 1e9f, 1e9f), hi = new Vec(-1e9f, -1e9f, -1e9f); for (int i = 0; i < 3 * T; i++) { var p = PosOf(V, m, (int)ix[i]); if (!(Math.Abs(p.X) + Math.Abs(p.Y) + Math.Abs(p.Z) < 1e6f)) continue; lo = new Vec(Math.Min(lo.X, p.X), Math.Min(lo.Y, p.Y), Math.Min(lo.Z, p.Z)); hi = new Vec(Math.Max(hi.X, p.X), Math.Max(hi.Y, p.Y), Math.Max(hi.Z, p.Z)); }
            if (T == 0 || hi.X < lo.X) { b.Cell = new List<int>[1]; b.X = b.Y = b.Z = 1; b.Size = 1; return boxes[m] = b; }
            float e = Boxes.Edge; b.Low = new Vec(lo.X - e, lo.Y - e, lo.Z - e); float big = Math.Max(hi.X - lo.X, Math.Max(hi.Y - lo.Y, hi.Z - lo.Z)) + 2 * e; int n = Math.Max(1, Math.Min(48, (int)Math.Sqrt(T / 2.0) + 1)); b.Size = big / n; b.X = Math.Min(n, (int)((hi.X - lo.X + 2 * e) / b.Size) + 1); b.Y = Math.Min(n, (int)((hi.Y - lo.Y + 2 * e) / b.Size) + 1); b.Z = Math.Min(n, (int)((hi.Z - lo.Z + 2 * e) / b.Size) + 1); b.Cell = new List<int>[b.X * b.Y * b.Z];
            for (int t = 0; t < T; t++)
            {
                Vec p = PosOf(V, m, (int)ix[3 * t]), q = PosOf(V, m, (int)ix[3 * t + 1]), r = PosOf(V, m, (int)ix[3 * t + 2]); if (!(Math.Abs(p.X) + Math.Abs(q.X) + Math.Abs(r.X) < 1e6f)) continue;
                int x0 = b.Of(Math.Min(p.X, Math.Min(q.X, r.X)) - e, b.Low.X, b.X), x1 = b.Of(Math.Max(p.X, Math.Max(q.X, r.X)) + e, b.Low.X, b.X), y0 = b.Of(Math.Min(p.Y, Math.Min(q.Y, r.Y)) - e, b.Low.Y, b.Y), y1 = b.Of(Math.Max(p.Y, Math.Max(q.Y, r.Y)) + e, b.Low.Y, b.Y), z0 = b.Of(Math.Min(p.Z, Math.Min(q.Z, r.Z)) - e, b.Low.Z, b.Z), z1 = b.Of(Math.Max(p.Z, Math.Max(q.Z, r.Z)) + e, b.Low.Z, b.Z);
                for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++) { int k = (x * b.Y + y) * b.Z + z; if (b.Cell[k] == null) b.Cell[k] = new List<int>(4); b.Cell[k].Add(t); }
            }
            return boxes[m] = b;
        }

        /// <summary>True when the part has a surface at this place (tolerance up to 5 mm).</summary>
        bool Covered(Mesh m, Vec p, float tol)
        {
            var g = BoxesOf(m); float fx = (p.X - g.Low.X) / g.Size, fy = (p.Y - g.Low.Y) / g.Size, fz = (p.Z - g.Low.Z) / g.Size; if (!(fx >= 0 && fy >= 0 && fz >= 0 && fx < g.X && fy < g.Y && fz < g.Z)) return false; var l = g.Cell[((int)fx * g.Y + (int)fy) * g.Z + (int)fz]; if (l == null) return false;
            byte* V = g.At; uint* ix = IndexData(m); foreach (int t in l)
            {
                Vec a = PosOf(V, m, (int)ix[3 * t]), b = PosOf(V, m, (int)ix[3 * t + 1]), c = PosOf(V, m, (int)ix[3 * t + 2]);
                if (Math.Min(a.X, Math.Min(b.X, c.X)) > p.X + tol || Math.Max(a.X, Math.Max(b.X, c.X)) < p.X - tol || Math.Min(a.Y, Math.Min(b.Y, c.Y)) > p.Y + tol || Math.Max(a.Y, Math.Max(b.Y, c.Y)) < p.Y - tol || Math.Min(a.Z, Math.Min(b.Z, c.Z)) > p.Z + tol || Math.Max(a.Z, Math.Max(b.Z, c.Z)) < p.Z - tol) continue;
                if (PointTri(p, a, b, c) <= tol) return true;
            }
            return false;
        }
        /// <summary>Where the middle of a part can be: points at the same height and depth vote for the place halfway between them.</summary>
        static List<float> Middles(Grid g, float ball)
        {
            var r = new List<float> { 0 }; var votes = new Dictionary<int, int>(); var row = Enumerable.Range(0, g.At.Count).OrderBy(i => g.At[i].Y).ToList(); int step = Math.Max(1, row.Count / 3000);
            for (int i = 0; i < row.Count; i += step) { var p = g.At[row[i]]; int seen = 0; for (int j = i + 1; j < row.Count && seen < 400; j++, seen++) { var q = g.At[row[j]]; if (q.Y - p.Y > 0.001f) break; if (Math.Abs(p.Z - q.Z) > 0.001f || Math.Abs(p.X - q.X) < 0.004f) continue; int k = (int)Math.Round((p.X + q.X) / 2 / 0.002f), o; votes.TryGetValue(k, out o); votes[k] = o + 1; } }
            foreach (var kv in votes.OrderByDescending(v => v.Value).Take(3)) r.Add(kv.Key * 0.002f); r.Add(ball); return r;
        }
        /// <summary>
        /// Seats, wheels, wings and many other parts are the same on both sides of their own middle. Where one side lost triangles but still has
        /// the points, the other side tells how they are joined.
        /// </summary>
        void OtherHalf(Mesh m)
        {
            if (m.Whole && copied.Contains(m)) return; string bare = Bare(m); if (m.Sphere == null || m.BoneAt >= 0 || m.IndexCount > 200000 || bare.Contains("net") || bare.Contains("belt") || bare.Contains("strap") || bare.Contains("shadow") || bare.Contains("decal")) return;
            int N = m.VertexCount, T = m.IndexCount / 3, st = m.Stride; byte* V = VertexData(m); uint* ix = IndexData(m); var g = new Grid(); var id = new int[N]; for (int i = 0; i < N; i++) id[i] = -1; for (int i = 0; i < 3 * T; i++) { int v = (int)ix[i]; if (v < N && id[v] < 0) id[v] = g.Add(PosOf(V, m, v), 2e-4f); } int G = g.At.Count; if (G < 24) return;
            const float box = 0.01f; var bins = new Dictionary<long, List<int>>(Mix.It); Func<int, int, int, long> bin = (x, y, z) => ((long)(x + 100000) << 42) ^ ((long)(y + 100000) << 21) ^ (uint)(z + 100000); Func<float, int> cut = v => (int)Math.Floor(v / box);
            for (int i = 0; i < G; i++) { var p = g.At[i]; long k = bin(cut(p.X), cut(p.Y), cut(p.Z)); List<int> l; if (!bins.TryGetValue(k, out l)) bins[k] = l = new List<int>(); l.Add(i); }
            Func<Vec, float, int> near = (p, tol) => { int r = -1; float low = tol; int x = cut(p.X), y = cut(p.Y), z = cut(p.Z); for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++) for (int e = -1; e <= 1; e++) { List<int> l; if (!bins.TryGetValue(bin(x + a, y + b, z + e), out l)) continue; foreach (int i in l) { float w = (g.At[i] - p).Length; if (w <= low) { low = w; r = i; } } } return r; };
            float plane = 0, best = 0; int[] twin = null; foreach (float start in Middles(g, m.Sphere[0]))
            {
                float c = start; int[] tw = null; float share = 0; for (int go = 0; go < 3; go++)
                {
                    float tol = go == 0 ? 0.0095f : Math.Max(0.004f, Math.Min(0.0095f, m.Sphere[3] * 0.016f)); tw = new int[G]; int hit = 0; double sum = 0; for (int i = 0; i < G; i++) { var p = g.At[i]; tw[i] = near(new Vec(2 * c - p.X, p.Y, p.Z), tol); if (tw[i] >= 0) { hit++; sum += (g.At[tw[i]].X + p.X) / 2; } } share = hit / (float)G; if (hit < G * 0.5f) break; c = (float)(sum / hit);
                }
                if (share > best) { best = share; plane = c; twin = tw; }
            }
            if (HoleLog != null && Environment.GetEnvironmentVariable("HALFLOG") != null) HoleLog("TRY " + bare + " alike " + best.ToString("0.00") + " plane " + plane.ToString("0.000") + " points " + G);
            if (best < 0.75f) return; var have = new HashSet<string>(); Func<int, int, int, string> name = (a, b, c) => { var q = new[] { a, b, c }; Array.Sort(q); return q[0] + " " + q[1] + " " + q[2]; }; for (int t = 0; t < T; t++) have.Add(name(id[ix[3 * t]], id[ix[3 * t + 1]], id[ix[3 * t + 2]]));
            var todo = new List<int[]>(); double all = 0, empty = 0; for (int t = 0; t < T; t++)
            {
                int a = id[ix[3 * t]], b = id[ix[3 * t + 1]], c = id[ix[3 * t + 2]]; if (a == b || b == c || a == c) continue; Vec pa = g.At[a], pb = g.At[b], pc = g.At[c]; float area = Vec.Cross(pb - pa, pc - pa).Length; if (!(area > 2e-7f)) continue; all += area; int x = twin[a], y = twin[b], z = twin[c]; if (x < 0 || y < 0 || z < 0 || x == y || y == z || x == z || have.Contains(name(x, y, z))) continue;
                Vec qa = g.At[x], qb = g.At[y], qc = g.At[z]; var mid = Times(qa + qb + qc, 1 / 3f); int bare3 = 0; foreach (var q in new[] { mid, Times(mid + qa, 0.5f), Times(mid + qb, 0.5f), Times(mid + qc, 0.5f) }) if (!Covered(m, q, 0.003f)) bare3++; if (bare3 < 3) continue; have.Add(name(x, y, z)); todo.Add(new[] { t, x, y, z }); empty += area;
            }
            // much more than was lost: then the halves are really different
            if (HoleLog != null && Environment.GetEnvironmentVariable("HALFLOG") != null) HoleLog("GOT " + bare + " " + todo.Count + " area " + (empty / all).ToString("0.000"));
            if (todo.Count == 0 || empty > all * 0.25 || todo.Count > T / 5 + 4) return; var at = new List<int>[G]; for (int i = 0; i < N; i++) if (id[i] >= 0) { if (at[id[i]] == null) at[id[i]] = new List<int>(); at[id[i]].Add(i); }
            var add = new List<uint>(); foreach (var q in todo)
            {
                var pick = new int[3]; float mu = 0, mv = 0; for (int go = 0; go < 3; go++)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        Vec want = new Vec(0, 0, 0); if (m.NormalAt >= 0) { float* f = (float*)(V + (long)ix[3 * q[0] + k] * st + m.NormalAt); want = Unit(new Vec(-f[0], f[1], f[2])); } float low = float.MaxValue;
                        foreach (int v in at[q[k + 1]]) { float e = 0; if (m.NormalAt >= 0) { float* f = (float*)(V + (long)v * st + m.NormalAt); e = 1 - Vec.Dot(want, Unit(new Vec(f[0], f[1], f[2]))); } if (go > 0 && m.UvAt >= 0) { float r, s; m.Uv(V + (long)v * st, out r, out s); e += 2 * (Math.Abs(r - mu) + Math.Abs(s - mv)); } if (e < low) { low = e; pick[k] = v; } }
                    }
                    if (m.UvAt < 0) break; var us = new float[3]; var vs = new float[3]; for (int k = 0; k < 3; k++) m.Uv(V + (long)pick[k] * st, out us[k], out vs[k]); Array.Sort(us); Array.Sort(vs); mu = us[1]; mv = vs[1];
                }
                add.Add((uint)pick[0]); add.Add((uint)pick[2]); add.Add((uint)pick[1]);
            }
            if (HoleLog != null) HoleLog("HALF " + bare + " " + todo.Count + " of " + T + ", alike " + best.ToString("0.00") + ", area " + (empty / all).ToString("0.000"));
            long vb = (long)N * st; var own = new NativeBuffer(vb + 4L * (3 * T + add.Count)); NativeBuffer.Copy(V, own.Ptr, vb); NativeBuffer.Copy((byte*)ix, own.Ptr + vb, 12L * T); uint* o = (uint*)(own.Ptr + vb) + 3 * T; foreach (uint v in add) *o++ = v; if (m.Own != null) m.Own.Dispose(); m.Own = own; m.IndexCount = 3 * T + add.Count; m.LostTriangles = Math.Max(0, m.LostTriangles - todo.Count);
            m.Note = (string.IsNullOrEmpty(m.Note) ? "" : m.Note + ", ") + todo.Count + " triangles joined like on the other half";
        }
        /// <summary>A hole left by the damage: triangles are still missing, the same place on the other half is closed, or the edge has points that were made again.</summary>
        bool Torn(Mesh m, List<int> loop, int at, List<Vec> mids, List<float> wides, List<float> planes, List<Vec> inner, int spare, int[] id)
        {
            if (spare < loop.Count - 2) return false; bool closed = false; foreach (float x in planes)
            {
                var o = new Vec(2 * x - mids[at].X, mids[at].Y, mids[at].Z); bool self = (o - mids[at]).Length < 0.01f + 0.15f * wides[at]; if (self) continue;
                for (int k = 0; k < mids.Count; k++) if (k != at && (mids[k] - o).Length < 0.01f + 0.15f * wides[at] && wides[k] > 0.6f * wides[at] && wides[k] < 1.6f * wides[at]) return false;      /* open on both sides: made like that */
                if (inner.Count(c => Covered(m, new Vec(2 * x - c.X, c.Y, c.Z), 0.005f)) >= inner.Count * 0.8f) closed = true;
            }
            if (closed) return true; if (m.Shaky == null) return false; var on = new HashSet<int>(loop); return m.Shaky.Any(v => v >= 0 && v < id.Length && on.Contains(id[v]));
        }
        void CloseHoles(Mesh m, List<Mesh> others)
        {
            if (m.Whole && copied.Contains(m)) return; int N = m.VertexCount, T = m.IndexCount / 3, st = m.Stride; byte* V = VertexData(m); uint* ix = IndexData(m); var spot = new Grid(); var id = new int[N]; for (int i = 0; i < N; i++) id[i] = spot.Add(PosOf(V, m, i), 2e-4f);
            var count = new Dictionary<long, int>(Mix.It); Func<int, int, long> key = (a, b) => a < b ? (long)a << 32 | (uint)b : (long)b << 32 | (uint)a;
            for (int t = 0; t < T; t++) for (int k = 0; k < 3; k++) { long e = key(id[ix[3 * t + k]], id[ix[3 * t + (k + 1) % 3]]); int c; count.TryGetValue(e, out c); count[e] = c + 1; }
            var next = new Dictionary<int, int>(); var many = new HashSet<int>();
            for (int t = 0; t < T; t++) for (int k = 0; k < 3; k++) { int a = id[ix[3 * t + k]], b = id[ix[3 * t + (k + 1) % 3]]; if (a == b || count[key(a, b)] != 1) continue; if (next.ContainsKey(b)) many.Add(b); next[b] = a; }       // around the hole the other way
            var seen = new HashSet<int>(); var add = new List<uint>(); Dictionary<int, List<int>> at = null;
            var rings = new List<List<int>>(); foreach (int s in next.Keys.ToList())
            {
                if (seen.Contains(s)) continue; var loop = new List<int>(); int x = s; while (loop.Count < 32 && !many.Contains(x) && seen.Add(x)) { loop.Add(x); if (!next.TryGetValue(x, out x)) break; } if (loop.Count >= 3 && loop.Count <= 30 && x == s) rings.Add(loop);
            }
            string bare = Bare(m); int spare = m.Gaps > 0 && !bare.Contains("net") && !bare.Contains("belt") && !bare.Contains("strap") && !bare.Contains("shadow") ? m.LostTriangles : 0, spent = 0; var planes = new List<float> { 0 }; if (m.Sphere != null && Math.Abs(m.Sphere[0]) > 0.05f) planes.Add(m.Sphere[0]);
            var mids = rings.Select(l => { var c = new Vec(0, 0, 0); foreach (int i in l) c = c + spot.At[i]; return Times(c, 1f / l.Count); }).ToList(); var wides = rings.Select(l => l.Max(i => l.Max(j => (spot.At[i] - spot.At[j]).Length))).ToList();
            for (int at0 = 0; at0 < rings.Count; at0++)
            {
                var loop = rings[at0];
                var p = loop.Select(i => spot.At[i]).ToArray(); int n = p.Length; float span = 0; foreach (var a in p) foreach (var b in p) span = Math.Max(span, (a - b).Length); if (span > 0.8f || span < 0.004f) continue; bool half = n <= 10 && span <= 0.4f && span >= 0.01f && !p.Any(a => Math.Abs(a.X) < 0.05f); if (!half && spare - spent < n - 2) continue;
                // smallest surface across the hole
                var cost = new double[n, n]; var mid = new int[n, n]; for (int len = 2; len < n; len++) for (int i = 0; i + len < n; i++) { int j = i + len; cost[i, j] = double.MaxValue; for (int k = i + 1; k < j; k++) { double c = cost[i, k] + cost[k, j] + Vec.Cross(p[k] - p[i], p[j] - p[i]).Length; if (c < cost[i, j]) { cost[i, j] = c; mid[i, j] = k; } } }
                if (cost[0, n - 1] < (spare - spent >= n - 2 ? 4e-6 : 4e-5)) continue; var tris = new List<int[]>(); var work = new Stack<int[]>(); work.Push(new[] { 0, n - 1 }); while (work.Count > 0) { var q = work.Pop(); if (q[1] - q[0] < 2) continue; int k = mid[q[0], q[1]]; tris.Add(new[] { q[0], k, q[1] }); work.Push(new[] { q[0], k }); work.Push(new[] { k, q[1] }); }
                var inner = tris.Select(q => Times(p[q[0]] + p[q[1]] + p[q[2]], 1 / 3f)).ToList();
                half = half && inner.All(c => Covered(m, new Vec(-c.X, c.Y, c.Z), 0.004f)); if (!half && !Torn(m, loop, at0, mids, wides, planes, inner, spare - spent, id)) continue; if (others.Any(o => inner.Any(c => Covered(o, c, 0.004f)))) continue;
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
                // the edge of a real hole lies in one surface; the rim of a pipe or a box does not
                if (!half && Enumerable.Range(0, n).Count(i => Math.Abs(Vec.Dot(Unit(dir(pick[i])), face)) > 0.45f) < n * 0.8f) continue; if (spare > 0) spent += tris.Count;
                foreach (var q in tris) foreach (int i in q) add.Add((uint)pick[i]);
                if (HoleLog != null) HoleLog(m.Name.Substring(m.Name.LastIndexOf('/') + 1) + " " + tris.Count + " at " + p[0].X.ToString("0.00") + " " + p[0].Y.ToString("0.00") + " " + p[0].Z.ToString("0.00") + " size " + span.ToString("0.000"));
            }
            if (add.Count == 0) return; long vb = (long)N * st; var own = new NativeBuffer(vb + 4L * (m.IndexCount + add.Count)); NativeBuffer.Copy(V, own.Ptr, vb); NativeBuffer.Copy((byte*)ix, own.Ptr + vb, 4L * m.IndexCount); uint* o2 = (uint*)(own.Ptr + vb) + m.IndexCount; foreach (uint v in add) *o2++ = v;
            if (m.Own != null) m.Own.Dispose(); m.Own = own; m.IndexCount += add.Count; m.LostTriangles = Math.Max(0, m.LostTriangles - spent); m.Note = (string.IsNullOrEmpty(m.Note) ? "" : m.Note + ", ") + add.Count / 3 + " triangles added that are missing in the game (copied from the other side)";
        }
    }
}