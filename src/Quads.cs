// Quads: many parts list their triangles in the order of their points (a, a+1, a+2 and a+2, a+1, a+3 for every square).
// When the file lost such triangles but kept their points, the triangles follow from the order and are put back.
using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        /// <summary>
        /// For damaged parts whose triangles nearly all follow the order of the points: points that no triangle uses any more,
        /// whose place is known, are joined again in that order (the seat of the McLaren 570S GT4, the wipers of the Hyundai i30).
        /// A rebuilt triangle is kept only when it is as short as the part's own triangles, faces the way its points do and,
        /// for a square, both halves lie flat together.
        /// </summary>
        void Quads()
        {
            foreach (var me in Meshes)
            {
                if (me == null || !me.Intact || me.PosAt < 0 || me.BoneAt >= 0 || string.IsNullOrEmpty(me.Note)) continue;
                if (!System.Text.RegularExpressions.Regex.IsMatch(me.Note, "gap|lost|left out")) continue;
                try { OneQuads(me); } catch (Exception) { }
            }
        }

        void OneQuads(Mesh me)
        {
            int N = me.VertexCount, T = me.IndexCount / 3, st = me.Stride; if (N < 16 || T < 40) return;
            byte* V = VertexData(me); uint* ix = IndexData(me);
            Func<int, Vec> pos = v => { float* f = (float*)(V + (long)v * st + me.PosAt); return new Vec(f[0], f[1], f[2]); };
            Func<int, Vec> dir = v => { if (me.NormalAt < 0) return new Vec(0, 0, 0); float* f = (float*)(V + (long)v * st + me.NormalAt); return new Vec(f[0], f[1], f[2]); };
            var used = new bool[N]; int live = 0, seq = 0; var len = new List<float>();
            for (int t = 0; t < T; t++)
            {
                uint p = ix[3 * t], q = ix[3 * t + 1], r = ix[3 * t + 2]; if (p >= N || q >= N || r >= N || p == q || q == r || p == r) continue;
                live++; used[p] = used[q] = used[r] = true;
                if (q == p + 1 && r == p + 2 || p == q + 1 && r == p + 1) { seq++; Vec a = pos((int)p), b = pos((int)q), c = pos((int)r); len.Add(Math.Max((a - b).Length, Math.Max((b - c).Length, (c - a).Length))); }
            }
            if (live < 40 || seq < live * 0.85 || len.Count < 30) return;
            int with = 0, against = 0;
            len.Sort(); float typical = len[len.Count / 2], limit = Math.Min(len[(int)(len.Count * 0.95)] * 1.5f, typical * 8); if (!(limit > 0)) return;
            Func<int, bool> known = v => { Vec p = pos(v); return !used[v] && !float.IsNaN(p.X) && !float.IsInfinity(p.X) && !(p.X == 0 && p.Y == 0 && p.Z == 0) && p.Length < 100; };
            // the direction a triangle faces, compared with the stored directions of its points: 1 along, -1 against, 0 unclear
            Func<int, int, int, Vec> face = (a, b, c) => Vec.Cross(pos(b) - pos(a), pos(c) - pos(a));
            Func<int, int, int, int> side = (a, b, c) =>
            {
                Vec n = face(a, b, c); float l = n.Length; if (!(l > 1e-12f)) return 0; if (me.NormalAt < 0) return 1; n = Times(n, 1 / l);
                float s = 0; foreach (int v in new[] { a, b, c }) { Vec d = dir(v); float dl = d.Length; if (dl > 1e-6f) s += Vec.Dot(n, d) / dl; }
                s /= 3; return s > 0.5f ? 1 : s < -0.5f ? -1 : 0;
            };
            // a rebuilt triangle belongs to the surface that is still there: each of its points has a kept point close by
            float cell = 3 * limit; var near = new HashSet<long>(); Func<Vec, int, long> key = (p, k) => { long x = (long)Math.Floor(p.X / cell) + (k % 3 - 1), y = (long)Math.Floor(p.Y / cell) + (k / 3 % 3 - 1), z = (long)Math.Floor(p.Z / cell) + (k / 9 - 1); return (x * 73856093L) ^ (y * 19349663L) ^ (z * 83492791L); };
            for (int v = 0; v < N; v++) if (used[v]) near.Add(key(pos(v), 13));
            Func<int, bool> close = v => { Vec p = pos(v); for (int k = 0; k < 27; k++) if (near.Contains(key(p, k))) return true; return false; };
            Func<int, int, int, bool> fine = (a, b, c) => { Vec x = pos(a), y = pos(b), z = pos(c); float m = Math.Max((x - y).Length, Math.Max((y - z).Length, (z - x).Length)); return m <= limit && m > 1e-6f && close(a) && close(b) && close(c); };
            // which way the part's own triangles face against their points
            for (int t = 0; t < T; t++) { uint p = ix[3 * t], q = ix[3 * t + 1], r = ix[3 * t + 2]; if (p >= N || q >= N || r >= N || p == q || q == r || p == r) continue; int sd = side((int)p, (int)q, (int)r); if (sd > 0) with++; else if (sd < 0) against++; }
            if (me.NormalAt >= 0 && Math.Max(with, against) < 3 * Math.Min(with, against)) return; int conv = against > with ? -1 : 1;
            var add = new List<uint>();
            for (int s0 = 0; s0 < N; s0++)
            {
                if (!known(s0)) continue; int s1 = s0; while (s1 < N && known(s1)) s1++; int L = s1 - s0;
                if (L >= 3)
                {   // the run of loose points is cut into squares and single triangles; the cut with the shortest edges wins
                    var cost = new double[L + 1]; var step = new int[L + 1]; var flip = new int[L + 1]; for (int k = 1; k <= L; k++) cost[k] = double.MaxValue;
                    for (int k = 0; k < L; k++)
                    {
                        if (cost[k] == double.MaxValue) continue; int i = s0 + k;
                        if (cost[k] + 1 < cost[k + 1]) { cost[k + 1] = cost[k] + 1; step[k + 1] = 1; }
                        if (k + 3 <= L && fine(i, i + 1, i + 2)) { int sd = side(i, i + 1, i + 2); if (sd != 0) { double c = cost[k] + 0.4 + Per(pos(i), pos(i + 1), pos(i + 2)) / (3 * typical) * 0.05; if (c < cost[k + 3]) { cost[k + 3] = c; step[k + 3] = 3; flip[k + 3] = sd; } } }
                        if (k + 4 <= L && fine(i, i + 1, i + 2) && fine(i + 2, i + 1, i + 3))
                        {
                            int a = side(i, i + 1, i + 2), b = side(i + 2, i + 1, i + 3); Vec n1 = Unit(face(i, i + 1, i + 2)), n2 = Unit(face(i + 2, i + 1, i + 3));
                            if (a != 0 && a == b && Vec.Dot(n1, n2) > 0.8f) { double c = cost[k] + Per(pos(i), pos(i + 1), pos(i + 3)) / (3 * typical) * 0.05; if (c < cost[k + 4]) { cost[k + 4] = c; step[k + 4] = 4; flip[k + 4] = a; } }
                        }
                    }
                    for (int k = L; k > 0; k -= step[k])
                    {
                        int i = s0 + k - step[k], f = flip[k];
                        if (step[k] == 3) Put(add, i, i + 1, i + 2, f * conv);
                        if (step[k] == 4) { Put(add, i, i + 1, i + 2, f * conv); Put(add, i + 2, i + 1, i + 3, f * conv); }
                    }
                }
                s0 = s1;
            }
            if (add.Count < 6) return;
            long vb = (long)N * st; var own = new NativeBuffer(vb + 4L * (me.IndexCount + add.Count)); NativeBuffer.Copy(V, own.Ptr, vb); NativeBuffer.Copy((byte*)ix, own.Ptr + vb, 4L * me.IndexCount);
            uint* o = (uint*)(own.Ptr + vb) + me.IndexCount; foreach (uint v in add) *o++ = v;
            if (me.Own != null) me.Own.Dispose(); me.Own = own; me.IndexCount += add.Count; me.LostTriangles = Math.Max(0, me.LostTriangles - add.Count / 3);
            me.Note += ", " + add.Count / 3 + " triangles put back between kept points in the order the part is built";
        }

        /// <summary>
        /// A part the game file damaged beyond reading (the right inner mirror of the Hyundai i30) whose partner on the other side
        /// came through whole, with the same points and triangles: it is made again as the mirror image of the partner,
        /// but only when that image lands exactly in the ball the file still stores for the lost part.
        /// </summary>
        void Rescue()
        {
            foreach (var m in Meshes)
            {
                if (m == null || m.Intact || m.Helper || m.Hint == null || m.PosAt < 0 || m.BoneAt >= 0 || m.VertexCount < 3 || m.IndexCount < 3) continue;
                float[] h = m.Hint; if (!(h[3] > 1e-4f)) continue;
                foreach (var q in Meshes)
                {
                    if (q == null || q == m || !q.Intact || q.Harm != null || q.LostTriangles != 0 || q.Stride != m.Stride || q.Decl != m.Decl || q.VertexCount != m.VertexCount || q.IndexCount != m.IndexCount || q.Name == null || m.Name == null) continue;
                    string a = m.Name.ToLowerInvariant(), b = q.Name.ToLowerInvariant(); if (a.Length != b.Length) continue; int diff = 0; for (int k = 0; k < a.Length; k++) if (a[k] != b[k]) diff++; if (diff == 0 || diff > 2) continue;
                    byte* U = VertexData(q); uint* jx = IndexData(q); int st = q.Stride, S = q.VertexCount; bool fine = true;
                    for (int k = 0; k < q.IndexCount && fine; k++) fine = jx[k] < S;
                    if (!fine) continue;
                    float[] w = q.Sphere; if (w == null) continue; double tol = 0.03 * h[3] + 0.002;
                    Func<double, double> off = sx => Math.Sqrt((sx * w[0] - h[0]) * (sx * w[0] - h[0]) + (w[1] - h[1]) * (w[1] - h[1]) + (w[2] - h[2]) * (w[2] - h[2]));
                    if (Math.Abs(w[3] - h[3]) > tol) continue;
                    // the ball the file keeps for the lost part must be the partner's ball: the same (an equal copy) or mirrored to the other side
                    bool same = off(1) <= tol, mirror = !same && off(-1) <= tol && Math.Abs(w[0]) > 4 * tol; if (!same && !mirror) continue;
                    // every direction stored in a point is mirrored too: positions, normals, tangents
                    var flip = new List<int>(); int at = 0; string layout = m.Decl.Substring(7); int sl = layout.IndexOf('/'); if (sl >= 0) layout = layout.Substring(0, sl);
                    foreach (System.Text.RegularExpressions.Match d in DeclItem.Matches(layout))
                    {
                        string k = d.Groups[1].Value; int c = d.Groups[4].Value == "" ? 1 : int.Parse(d.Groups[4].Value);
                        if (d.Groups[3].Value == "f" && c == 3 && (k == "p" || k == "n" || k == "t" || k == "bn")) flip.Add(at);
                        at += c * (d.Groups[3].Value == "f" ? 4 : d.Groups[3].Value == "ub" ? 1 : 2);
                    }
                    if (at != st || !flip.Contains(m.PosAt)) continue;
                    long vb = (long)S * st; var cp = new NativeBuffer(vb + 4L * q.IndexCount); NativeBuffer.Copy(U, cp.Ptr, vb);
                    if (mirror) for (int j = 0; j < S; j++) foreach (int u in flip) { float* g = (float*)(cp.Ptr + (long)j * st + u); g[0] = -g[0]; }
                    uint* oo = (uint*)(cp.Ptr + vb); for (int k = 0; k + 2 < q.IndexCount; k += 3) { oo[k] = jx[k]; oo[k + 1] = mirror ? jx[k + 2] : jx[k + 1]; oo[k + 2] = mirror ? jx[k + 1] : jx[k + 2]; }
                    if (m.Own != null) m.Own.Dispose(); m.Own = cp; m.Intact = true; m.Problem = null; m.Harm = null; m.LostTriangles = 0; m.Guessed = 0; m.Gaps = Math.Max(1, m.Gaps); m.Sphere = new[] { h[0], h[1], h[2], h[3] };
                    m.Note = "lost in the game file, made again as " + (mirror ? "the mirror image of " : "a copy of the equal part ") + q.Name.Split('/').Last().Replace("shape", ""); break;
                }
            }
        }

        static double Per(Vec a, Vec b, Vec c) { return (a - b).Length + (b - c).Length + (c - a).Length; }
        static void Put(List<uint> add, int a, int b, int c, int side) { if (side < 0) { int k = b; b = c; c = k; } add.Add((uint)a); add.Add((uint)b); add.Add((uint)c); }
    }
}
