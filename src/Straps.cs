// Straps: window nets and belts are made of thin ribbons; a damaged one gets wide triangles spanned across it.
using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        /// <summary>
        /// A part that is built only of thin ribbons (the window net of the Citroen C-Elysee: straps a few millimetres wide)
        /// and that was damaged in the file: its triangles that are wide in every direction join points of different
        /// straps and stand as flat sheets across the net. They are left out. Only parts the repair knows to be damaged
        /// are looked at, and only when such triangles are a small share of the part.
        /// </summary>
        void Straps()
        {
            // only window nets: car bodies have thin triangles too, and there they belong
            var nets = new HashSet<Mesh>(); var name = new System.Text.RegularExpressions.Regex(@"(^|[/_])(window_?)?net(ting)?(_|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            foreach (var mo in Models) foreach (var p in mo.Parts) { string mat = mo.Materials[p.Material] ?? ""; mat = mat.Substring(mat.LastIndexOf('/') + 1); if (name.IsMatch(mat) && mo.Meshes[p.Shape] != null) nets.Add(mo.Meshes[p.Shape]); }
            foreach (var me in nets)
            {
                if (!me.Intact || me.PosAt < 0 || me.BoneAt >= 0 || string.IsNullOrEmpty(me.Note)) continue;
                if (!System.Text.RegularExpressions.Regex.IsMatch(me.Note, "gap|lost|left out|fitted|joined|estimated")) continue;
                try { if (Environment.GetEnvironmentVariable("NOLOST") == null) LostStraps(me); } catch (Exception) { }
                try { OneStrap(me); } catch (Exception) { }
            }
        }

        /// <summary>
        /// A net is many equal straps of eight points. When all points of one strap are lost, a sound strap close to it in the list
        /// shows how it is built, and its ends belong on corners of the crossings: the corners that no other strap uses yet.
        /// </summary>
        void LostStraps(Mesh me)
        {
            if (me.LostSet == null || me.UvAt < 0 || me.NormalAt < 0 || me.Own == null) return;
            const int B = 8; int N = me.VertexCount, T = me.IndexCount / 3, st = me.Stride; byte* V = VertexData(me); uint* ix = IndexData(me);
            var lost = new bool[N]; foreach (int v in me.LostSet) if (v >= 0 && v < N) lost[v] = true;
            Func<int, Vec> pos = v => { float* f = (float*)(V + (long)v * st + me.PosAt); return new Vec(f[0], f[1], f[2]); };
            var tu = new float[N]; var tv = new float[N]; for (int i = 0; i < N; i++) me.Uv(V + (long)i * st, out tu[i], out tv[i]);
            Func<int, int, bool> kind = (a, b) => Math.Abs(tu[a] - tu[b]) < 0.012f && Math.Abs(tv[a] - tv[b]) < 0.012f;       // the same corner of the strap picture
            var at = new List<int>[N]; for (int t = 0; t < T; t++) for (int k = 0; k < 3; k++) { uint v = ix[3 * t + k]; if (v >= N) return; if (at[v] == null) at[v] = new List<int>(); if (!at[v].Contains(t)) at[v].Add(t); }
            // the triangles of a block of eight points, as numbers inside the block; null when it is joined to points outside
            Func<int, List<int[]>> block = b =>
            {
                var l = new List<int[]>(); var seen = new HashSet<int>();
                for (int v = b; v < b + B; v++) if (at[v] != null) foreach (int t in at[v]) { if (!seen.Add(t)) continue; var q = new[] { (int)ix[3 * t] - b, (int)ix[3 * t + 1] - b, (int)ix[3 * t + 2] - b }; if (q.Min() < 0 || q.Max() >= B) return null; l.Add(q); }
                return l;
            };
            Func<int[], int> code = q => q[0] * 64 + q[1] * 8 + q[2];
            var add = new List<uint>(); var gone = new HashSet<int>(); int made = 0;
            for (int b = 0; b + B <= N; b++)
            {
                bool all = true; for (int k = 0; k < B && all; k++) all = lost[b + k]; if (!all) continue; var left = block(b); if (left == null) continue;
                double best = 0.006; int from = -1; Vec[] put = null;
                for (int o = b % B; o + B <= N; o += B)
                {
                    if (Math.Abs(o - b) > 400) continue; bool ok = true; for (int k = 0; k < B && ok; k++) ok = !lost[o + k]; if (!ok) continue;
                    var tri = block(o); if (tri == null || tri.Count < 6) continue; var have = new HashSet<int>(tri.Select(code)); if (!left.All(q => have.Contains(code(q)))) continue; if (Enumerable.Range(0, B).Any(k => at[o + k] == null)) continue;
                    // corners of crossings on which the sound strap stands, and all corners of the same kind that are still free
                    var free = new List<int>[B]; var P = new Vec[B]; for (int k = 0; k < B && ok; k++)
                    {
                        P[k] = pos(o + k); int c = -1; for (int v = 0; v < N && c < 0; v++) if ((v < o || v >= o + B) && !lost[v] && !kind(v, o + k) && (pos(v) - P[k]).Length < 0.0004f) c = v; if (c < 0) { ok = false; break; }
                        free[k] = new List<int>(); for (int v = 0; v < N; v++)
                        {
                            if (lost[v] || !kind(v, c)) continue; Vec p = pos(v); bool taken = false; for (int w = 0; w < N && !taken; w++) taken = !lost[w] && w != v && kind(w, o + k) && (pos(w) - p).Length < 0.0004f; if (!taken) free[k].Add(v);
                        }
                        ok = free[k].Count > 0;
                    }
                    if (!ok) continue;
                    foreach (int a in free[0])
                    {
                        Vec d = pos(a) - P[0]; var R = new Vec[B]; R[0] = pos(a); bool found = true;
                        for (int k = 1; k < B; k++) { Vec w = P[k] + d; float m = 0.03f; int pick = -1; foreach (int v in free[k]) { float l = (pos(v) - w).Length; if (l < m) { m = l; pick = v; } } if (pick < 0) { found = false; break; } R[k] = pos(pick); }
                        if (!found) continue; double err = 0; int n = 0; foreach (var q in tri) for (int k = 0; k < 3; k++) { int x = q[k], y = q[(k + 1) % 3]; err += Math.Abs((R[x] - R[y]).Length - (P[x] - P[y]).Length); n++; }
                        err /= n; if (err < best) { best = err; from = o; put = R; }
                    }
                }
                if (Environment.GetEnvironmentVariable("R3E_TRACE") != null) Console.Error.WriteLine("strap at " + b + (from < 0 ? " not found" : " like " + from + ", off " + best));
                if (from < 0) continue;
                for (int k = 0; k < B; k++) { NativeBuffer.Copy(V + (long)(from + k) * st, V + (long)(b + k) * st, st); float* f = (float*)(V + (long)(b + k) * st + me.PosAt); f[0] = put[k].X; f[1] = put[k].Y; f[2] = put[k].Z; lost[b + k] = false; me.Uv(V + (long)(b + k) * st, out tu[b + k], out tv[b + k]); if (at[b + k] != null) foreach (int t in at[b + k]) gone.Add(t); }
                foreach (var q in block(from)) foreach (int k in q) add.Add((uint)(b + k)); made++; b += B - 1;
            }
            if (made == 0) return;
            int keep = T - gone.Count; long vb = (long)N * st; var own = new NativeBuffer(vb + 12L * keep + 4L * add.Count); NativeBuffer.Copy(V, own.Ptr, vb); uint* o2 = (uint*)(own.Ptr + vb);
            for (int t = 0; t < T; t++) { if (gone.Contains(t)) continue; for (int k = 0; k < 3; k++) *o2++ = ix[3 * t + k]; } foreach (uint v in add) *o2++ = v;
            me.Own.Dispose(); me.Own = own; me.IndexCount = 3 * keep + add.Count; me.LostTriangles = Math.Max(0, me.LostTriangles - (add.Count / 3 - gone.Count)); me.Note += ", " + made + (made == 1 ? " lost strap" : " lost straps") + " built again between the free corners of the net";
        }
        void OneStrap(Mesh me)
        {
            int T = me.IndexCount / 3, N = me.VertexCount; if (T < 200) return;
            byte* V = VertexData(me); uint* ix = IndexData(me);
            Func<uint, Vec> pos = v => { float* f = (float*)(V + (long)v * me.Stride + me.PosAt); return new Vec(f[0], f[1], f[2]); };
            var lo = new float[T]; var hi = new float[T]; var square = new bool[T];
            for (int t = 0; t < T; t++)
            {
                uint a = ix[3 * t], b = ix[3 * t + 1], c = ix[3 * t + 2]; if (a >= N || b >= N || c >= N) { lo[t] = hi[t] = -1; continue; }
                Vec p = pos(a), q = pos(b), r = pos(c); float e0 = (q - p).Length, e1 = (r - q).Length, e2 = (p - r).Length;
                lo[t] = Math.Min(e0, Math.Min(e1, e2)); hi[t] = Math.Max(e0, Math.Max(e1, e2));
                // half of a rectangle: a wide strap or belt, made that way on purpose (the angle at the longest side is right)
                float m = hi[t], s1 = e0 + e1 + e2 - m - lo[t], s0 = lo[t]; square[t] = m > 0 && Math.Abs(s0 * s0 + s1 * s1 - m * m) < 0.07f * m * m;
            }
            var l = lo.Where(x => x > 0).OrderBy(x => x).ToList(); var h = hi.Where(x => x > 0).OrderBy(x => x).ToList(); if (l.Count < 200) return;
            float l50 = l[l.Count / 2], h50 = h[h.Count / 2];
            if (!(l50 < 0.01f && l50 < 0.35f * h50)) return;          // not made of thin ribbons
            float wide = Math.Max(10 * l50, 0.02f); var drop = new bool[T]; int n = 0;
            // corners of the thin straps: a sheet spanned between them is never a strap of its own
            var thin = new bool[N]; for (int t = 0; t < T; t++) if (lo[t] >= 0 && lo[t] <= wide) for (int k = 0; k < 3; k++) thin[ix[3 * t + k]] = true;
            for (int t = 0; t < T; t++)
            {
                if (!(lo[t] > wide && hi[t] > 5 * h50)) continue;
                bool touches = thin[ix[3 * t]] || thin[ix[3 * t + 1]] || thin[ix[3 * t + 2]];
                if (square[t] && !touches) continue;
                drop[t] = true; n++;
            }
            if (n == 0 || n > T * 0.12) return;
            int kept = 0; for (int t = 0; t < T; t++) { if (drop[t]) continue; for (int k = 0; k < 3; k++) ix[3 * kept + k] = ix[3 * t + k]; kept++; }
            me.IndexCount = kept * 3; me.LostTriangles += n; me.Note += ", " + n + " sheets spanned across its straps left out";
        }
    }
}
