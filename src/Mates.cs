// The part on the other side of the car (mirror housing, lamp, door) is the same shape turned over, often turned a little as well.
// Both can be damaged, but in other places. Their triangles stand in the same order, also when the points are numbered another way.
using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        void UseMates(List<Mesh> todo, Dictionary<Mesh, bool[]> sure)
        {
            if (Environment.GetEnvironmentVariable("NOMATES") != null) return;
            var lost = todo.Where(m => m.Harm != null).ToDictionary(m => m, m => m.Harm.Points.Count);
            for (int round = 0; round < 2; round++) foreach (var m in todo)
                {
                    if (m.Harm == null || m.Own == null || m.BoneAt >= 0 || m.IndexCount < 60 || m.Harm.Points.Count == 0 && m.Harm.Ranges.Count == 0) continue;
                    foreach (var s in Meshes.Where(q => q != m && q.Intact && q.BoneAt < 0 && q.Stride == m.Stride && q.Decl == m.Decl && q.IndexCount == m.IndexCount && Math.Abs(q.VertexCount - m.VertexCount) <= 3 + m.VertexCount / 100).OrderBy(q => q.Harm == null ? 0 : q.Harm.Points.Count).Take(6).ToList())
                    {
                        bool[] d; sure.TryGetValue(m, out d); try { Mate(m, s, d, lost[m]); } catch (InvalidOperationException) { } if (m.Harm == null) break;
                    }
                }
        }

        void Mate(Mesh m, Mesh s, bool[] sure, int lostAtStart)
        {
            int N = m.VertexCount, S = s.VertexCount, T = m.IndexCount / 3, st = m.Stride; byte* V = VertexData(m), U = VertexData(s); uint* ix = IndexData(m), jx = IndexData(s); var h = m.Harm;
            var da = new bool[N]; foreach (int v in Doubtful(m)) da[v] = true; var db = new bool[S]; if (s.Harm != null) foreach (int v in Doubtful(s)) db[v] = true;
            var ga = new bool[T]; foreach (var r in h.Ranges) for (int t = r[0] / 3; t <= (r[1] - 1) / 3 && t < T; t++) ga[t] = true; var gb = new bool[T]; if (s.Harm != null) foreach (var r in s.Harm.Ranges) for (int t = r[0] / 3; t <= (r[1] - 1) / 3 && t < T; t++) gb[t] = true;
            for (int t = 0; t < T; t++) for (int k = 0; k < 3; k++) { if (ix[3 * t + k] >= N) ga[t] = true; if (jx[3 * t + k] >= S) gb[t] = true; }
            // the middles of the triangles do not depend on the numbers of the points
            Func<int, bool> whole = t => !ga[t] && !gb[t] && !da[ix[3 * t]] && !da[ix[3 * t + 1]] && !da[ix[3 * t + 2]] && !db[jx[3 * t]] && !db[jx[3 * t + 1]] && !db[jx[3 * t + 2]];
            var on = Enumerable.Range(0, T).Where(whole).ToList(); if (on.Count < 40 || on.Count < T * 0.3) return;
            // only triangles of the same size: a flat field of four points can be cut along the other diagonal over there
            Func<Vec, Vec, Vec, float[]> sides = (x, y, z) => { var l = new[] { (x - y).Length, (y - z).Length, (z - x).Length }; Array.Sort(l); return l; }; int both = on.Count;
            on = on.Where(t => { var x = sides(PosOf(V, m, (int)ix[3 * t]), PosOf(V, m, (int)ix[3 * t + 1]), PosOf(V, m, (int)ix[3 * t + 2])); var y = sides(PosOf(U, s, (int)jx[3 * t]), PosOf(U, s, (int)jx[3 * t + 1]), PosOf(U, s, (int)jx[3 * t + 2])); return Math.Abs(x[0] - y[0]) < 3e-4f && Math.Abs(x[1] - y[1]) < 3e-4f && Math.Abs(x[2] - y[2]) < 3e-4f; }).ToList(); if (on.Count < 40 || on.Count < both * 0.45) return; double size = m.Sphere == null ? 0.5 : Math.Max(0.02, m.Sphere[3]), tol = Math.Min(0.001, Math.Max(1e-4, size * 0.0004)); var move = new double[S][]; bool over = false; int turned = 0; var bent = new List<KeyValuePair<double[], List<int>>>(); var shape = new int[S];
            var ca = new byte[(long)T * st]; var cb = new byte[(long)T * st];
            fixed (byte* A = ca, B = cb)
            {
                foreach (int t in on) { Vec p = new Vec(), q = new Vec(); for (int k = 0; k < 3; k++) { p += PosOf(V, m, (int)ix[3 * t + k]); q += PosOf(U, s, (int)jx[3 * t + k]); } float* f = (float*)(A + (long)t * st + m.PosAt); f[0] = p.X / 3; f[1] = p.Y / 3; f[2] = p.Z / 3; f = (float*)(B + (long)t * st + m.PosAt); f[0] = q.X / 3; f[1] = q.Y / 3; f[2] = q.Z / 3; }
                // pieces that do not hang together can be turned by themselves (the housing and its screw)
                var up = Enumerable.Range(0, S).ToArray(); Func<int, int> root = x => { while (up[x] != x) x = up[x] = up[up[x]]; return x; };
                for (int t = 0; t < T; t++) if (!gb[t]) for (int k = 0; k < 3; k++) { int x = (int)jx[3 * t + k], y = (int)jx[3 * t + (k + 1) % 3]; if (!db[x] && !db[y]) up[root(x)] = root(y); }
                var spot0 = new Grid(); var first = new Dictionary<int, int>(); for (int j = 0; j < S; j++) { if (db[j]) continue; int g = spot0.Add(PosOf(U, s, j), 2e-5f), o; if (first.TryGetValue(g, out o)) up[root(j)] = root(o); else first[g] = j; }
                var left = on.GroupBy(t => root((int)jx[3 * t])).OrderByDescending(g => g.Count()).ToList(); int fitted = 0;
                while (left.Count > 0 && left[0].Count() >= 12)
                {
                    List<int> fits; var M = Affine(A, B, m, left[0].ToList(), out fits, tol); if (M == null || fits.Count < left[0].Count() * 0.9 || !Solid(M)) { if (left[0].Count() >= 40) { M = Affine(A, B, m, left[0].ToList(), out fits, Math.Min(0.01, size * 0.1)); if (M != null && fits.Count >= left[0].Count() * 0.9 && Solid(M)) bent.Add(new KeyValuePair<double[], List<int>>(M, left[0].ToList())); } left.RemoveAt(0); continue; }
                    double det = M[0] * (M[5] * M[10] - M[6] * M[9]) - M[1] * (M[4] * M[10] - M[6] * M[8]) + M[2] * (M[4] * M[9] - M[5] * M[8]); if (turned != 0 && det < 0 != over) { left.RemoveAt(0); continue; } over = det < 0; turned++;
                    foreach (var g in left.ToList())
                    {
                        int hit = 0; foreach (int t in g) if ((Map(M, PosOf(B, m, t)) - PosOf(A, m, t)).Length <= tol) hit++; if (g != left[0] && hit < g.Count() * 0.9) continue;
                        for (int j = 0; j < S; j++) if (root(j) == g.Key) move[j] = M; fitted += hit; if (g != left[0]) left.Remove(g);
                    }
                    left.RemoveAt(0);
                }
                foreach (int j in Enumerable.Range(0, S)) shape[j] = root(j);
                if (fitted < 40 && bent.Count == 0) return;
            }
            var want = new Vec[S]; var slack = new float[S]; for (int j = 0; j < S; j++) { slack[j] = (float)(2 * tol); if (move[j] != null) want[j] = Map(move[j], PosOf(U, s, j)); }
            // a piece that is bent a little against the other side: placed roughly, then corrected by the known points around each point
            foreach (var kv in bent)
            {
                var M = kv.Key; double det = M[0] * (M[5] * M[10] - M[6] * M[9]) - M[1] * (M[4] * M[10] - M[6] * M[8]) + M[2] * (M[4] * M[9] - M[5] * M[8]); if (turned != 0 && det < 0 != over) continue; bool flip = det < 0; var link = new Dictionary<int, Dictionary<int, int>>();
                foreach (int t in kv.Value)
                {
                    float best = float.MaxValue, second = float.MaxValue; int way = 0; for (int r = 0; r < 3; r++) { float d = 0; for (int k = 0; k < 3; k++) d += (PosOf(V, m, (int)ix[3 * t + k]) - Map(M, PosOf(U, s, (int)jx[3 * t + (flip ? (r - k + 3) % 3 : (r + k) % 3)]))).Length; if (d < best) { second = best; best = d; way = r; } else if (d < second) second = d; }
                    if (best > 0.6f * second) continue; for (int k = 0; k < 3; k++) { int i = (int)ix[3 * t + k], j = (int)jx[3 * t + (flip ? (way - k + 3) % 3 : (way + k) % 3)], o; Dictionary<int, int> l; if (!link.TryGetValue(j, out l)) link[j] = l = new Dictionary<int, int>(); l.TryGetValue(i, out o); l[i] = o + 1; }
                }
                var hold = new List<KeyValuePair<int, Vec>>(); foreach (var l in link) { int i = l.Value.OrderByDescending(q => q.Value).First().Key; hold.Add(new KeyValuePair<int, Vec>(l.Key, PosOf(V, m, i) - Map(M, PosOf(U, s, l.Key)))); } if (hold.Count < 30 || (long)hold.Count * S > 80000000) continue;      /* every point looks at every known one: too slow for the largest parts */
                var where = hold.Select(q => PosOf(U, s, q.Key)).ToArray();
                Func<Vec, bool, Vec> bend = (x, others) =>
                {   // the eight nearest known points; to test it, points at the same place are left out
                    var dist = new float[8]; var idx = new int[8]; int n8 = 0; float worst = float.MaxValue;
                    for (int q = 0; q < where.Length; q++)
                    {
                        float d = (where[q] - x).Length; if (others && d < 1e-5f || n8 == 8 && d >= worst) continue; int e = n8 < 8 ? n8++ : 7; while (e > 0 && dist[e - 1] > d) { dist[e] = dist[e - 1]; idx[e] = idx[e - 1]; e--; } dist[e] = d; idx[e] = q; worst = dist[n8 - 1];
                    }
                    float sum = 0; var v = new Vec(); for (int q = 0; q < n8; q++) { float w = 1 / (dist[q] * dist[q] + 1e-10f); sum += w; v += Times(hold[idx[q]].Value, w); } return Times(v, 1 / sum);
                };
                var err = hold.Select(q => (bend(PosOf(U, s, q.Key), true) - q.Value).Length).OrderBy(q => q).ToList(); if (err[err.Count / 2] > 0.0008f || err[err.Count * 9 / 10] > 0.004f || err[err.Count * 9 / 10] > size * 0.05) continue;
                int piece = shape[jx[3 * kv.Value[0]]]; over = flip; turned++; float s2 = Math.Min(0.0019f, Math.Max((float)(2 * tol), err[err.Count * 3 / 4])); for (int j = 0; j < S; j++) if (shape[j] == piece && !db[j]) { move[j] = M; want[j] = Map(M, PosOf(U, s, j)) + bend(PosOf(U, s, j), false); slack[j] = s2; }
            }
            if (turned == 0) return; for (int j = 0; j < S; j++) if (move[j] == null) db[j] = true;
            // which point here is which point there
            var there = new int[N]; for (int i = 0; i < N; i++) there[i] = -1; var here = new int[S]; for (int j = 0; j < S; j++) here[j] = -1;
            // known points: by their place. Lost ones: the triangles around them vote which point they are over there
            var spot = new Grid(); var cell = new int[S]; var at = new Dictionary<int, List<int>>(); for (int j = 0; j < S; j++) { cell[j] = -1; if (db[j]) continue; cell[j] = spot.Add(want[j], (float)tol); List<int> l; if (!at.TryGetValue(cell[j], out l)) at[cell[j]] = l = new List<int>(); l.Add(j); }
            var of = new int[N]; for (int i = 0; i < N; i++) { of[i] = da[i] ? -1 : spot.Find(PosOf(V, m, i), 0.0019f); if (of[i] >= 0 && (spot.At[of[i]] - PosOf(V, m, i)).Length > slack[at[of[i]][0]] + tol) of[i] = -1; }
            var exact = new Dictionary<int, int>[N]; Action<int, int> name = (i, j) => { if (exact[i] == null) exact[i] = new Dictionary<int, int>(); int o; exact[i].TryGetValue(j, out o); exact[i][j] = o + 1; };
            for (int need = 2; need >= 0;)
            {
                var votes = new Dictionary<int, Dictionary<int, int>>(); Action<int, int, int> vote = (i, g, w) => { Dictionary<int, int> l; if (!votes.TryGetValue(i, out l)) votes[i] = l = new Dictionary<int, int>(); int o; l.TryGetValue(g, out o); l[g] = o + w; };
                for (int t = 0; t < T; t++)
                {
                    if (ga[t] || gb[t]) continue; int way = -1, ways = 0; bool open = false; for (int k = 0; k < 3; k++) if (of[ix[3 * t + k]] < 0) open = true; if (!open) continue;
                    for (int r = 0; r < 3; r++)
                    {
                        int firm = 0; bool ok = true; for (int k = 0; k < 3 && ok; k++) { int i = (int)ix[3 * t + k], j = (int)jx[3 * t + (over ? (r - k + 3) % 3 : (r + k) % 3)]; if (of[i] < 0 || cell[j] < 0) continue; ok = of[i] == cell[j]; firm++; }
                        if (ok && firm > 0) { way = r; ways++; }
                    }
                    if (ways == 1) for (int k = 0; k < 3; k++) { int i = (int)ix[3 * t + k], j = (int)jx[3 * t + (over ? (way - k + 3) % 3 : (way + k) % 3)]; if (of[i] < 0 && cell[j] >= 0) vote(i, cell[j], 1); }
                    // two triangles together: the one point that is left over
                    for (int q = t - 1; q <= t + 1; q += 2)
                    {
                        if (q < 0 || q >= T || ga[q] || gb[q]) continue; var mine = new HashSet<int>(); var theirs = new HashSet<int>(); bool blind = false; for (int k = 0; k < 3; k++) { mine.Add((int)ix[3 * t + k]); mine.Add((int)ix[3 * q + k]); theirs.Add(cell[jx[3 * t + k]]); theirs.Add(cell[jx[3 * q + k]]); } blind = theirs.Contains(-1); if (blind || mine.Count != 4 || theirs.Count != 4 || mine.Count(i => of[i] < 0) != 1) continue;
                        int x = mine.First(i => of[i] < 0); bool all = true; foreach (int i in mine) if (i != x && !theirs.Remove(of[i])) all = false; if (all && theirs.Count == 1) vote(x, theirs.First(), 2);
                    }
                }
                // still undecided: two corners of one triangle are never the same point
                if (need == 0) for (int t = 0; t < T; t++) if (!ga[t]) for (int k = 0; k < 3; k++) { Dictionary<int, int> l; if (votes.TryGetValue((int)ix[3 * t + k], out l)) { l.Remove(of[ix[3 * t + (k + 1) % 3]]); l.Remove(of[ix[3 * t + (k + 2) % 3]]); } }
                int won = 0; foreach (var kv in votes) { var top = kv.Value.OrderByDescending(q => q.Value).ToList(); if (top.Count > 0 && top[0].Value >= Math.Max(1, need) && (top.Count == 1 || top[0].Value >= 2 * top[1].Value)) { of[kv.Key] = top[0].Key; won++; } }
                if (won == 0) need--; else need = 2;
            }
            // several points can share a place (edges of the picture): the triangles tell which one it is
            for (int t = 0; t < T; t++)
            {
                if (ga[t] || gb[t]) continue; for (int k = 0; k < 3; k++) for (int q = 0; q < 3; q++) { int i = (int)ix[3 * t + k], j = (int)jx[3 * t + q]; if (of[i] >= 0 && of[i] == cell[j]) name(i, j); }
            }
            for (int i = 0; i < N; i++) { if (of[i] < 0) continue; if (exact[i] != null) there[i] = exact[i].OrderByDescending(q => q.Value).First().Key; else if (at[of[i]].Count == 1) there[i] = at[of[i]][0]; if (there[i] >= 0 && here[there[i]] < 0) here[there[i]] = i; }
            // the place in the picture: the same, turned over or moved
            var a = new double[3, 5]; int n = 0; var known = Enumerable.Range(0, N).Where(i => !da[i] && there[i] >= 0 && (PosOf(V, m, i) - want[there[i]]).Length <= slack[there[i]] + tol).ToList(); double[] uvMap = null; if (known.Count < 20) return;
            if (m.UvAt >= 0)
            {
                foreach (int i in known) { float x, y, u, w; m.Uv(V + (long)i * st, out u, out w); s.Uv(U + (long)there[i] * st, out x, out y); double[] p = { x, y, 1 }; for (int r = 0; r < 3; r++) { for (int c = 0; c < 3; c++) a[r, c] += p[r] * p[c]; a[r, 3] += p[r] * u; a[r, 4] += p[r] * w; } n++; }
                for (int r = 0; r < 3; r++) a[r, r] += 1e-9; uvMap = Solve(a, 3, 2); if (uvMap == null) return; int ok = 0;
                foreach (int i in known) { float x, y, u, w; m.Uv(V + (long)i * st, out u, out w); s.Uv(U + (long)there[i] * st, out x, out y); if (Math.Abs(uvMap[0] * x + uvMap[1] * y + uvMap[2] - u) + Math.Abs(uvMap[3] * x + uvMap[4] * y + uvMap[5] - w) < 6e-3) ok++; } if (ok < n * 0.9) return;
            }
            // a copied point has to agree with the triangles around it; one that lies across them was matched wrongly
            if (m.NormalAt >= 0)
            {
                Func<int, bool> fresh = i => da[i] && there[i] >= 0 && !db[there[i]]; Func<int, Vec> spotOf = i => fresh(i) ? want[there[i]] : PosOf(V, m, i);
                Func<int, Vec> face = i => { float* f; if (!fresh(i)) { f = (float*)(V + (long)i * st + m.NormalAt); return new Vec(f[0], f[1], f[2]); } var M = move[there[i]]; f = (float*)(U + (long)there[i] * st + s.NormalAt); return new Vec((float)(M[0] * f[0] + M[1] * f[1] + M[2] * f[2]), (float)(M[4] * f[0] + M[5] * f[1] + M[6] * f[2]), (float)(M[8] * f[0] + M[9] * f[1] + M[10] * f[2])); };
                for (int go = 0; go < 4; go++)
                {
                    var good = new int[N]; var wrong = new int[N]; int freshAll = 0, drop = 0;
                    for (int t = 0; t < T; t++)
                    {
                        if (ga[t]) continue; int x = (int)ix[3 * t], y = (int)ix[3 * t + 1], z = (int)ix[3 * t + 2]; if (!fresh(x) && !fresh(y) && !fresh(z) || da[x] && !fresh(x) || da[y] && !fresh(y) || da[z] && !fresh(z)) continue;
                        Vec p = spotOf(x), n3 = Vec.Cross(spotOf(y) - p, spotOf(z) - p); float l = n3.Length; if (!(l > 1e-10f)) continue; float sum = 0; foreach (int i in new[] { x, y, z }) { var f = face(i); float lf = f.Length; sum += lf > 1e-6f ? Math.Abs(Vec.Dot(f, n3)) / (lf * l) : 1; }
                        foreach (int i in new[] { x, y, z }) if (sum < 1.35f) wrong[i]++; else good[i]++;
                    }
                    var bad = new List<int>(); for (int i = 0; i < N; i++) if (fresh(i)) { freshAll++; if (wrong[i] > good[i]) bad.Add(i); } foreach (int i in bad) { there[i] = -1; drop++; } if (drop * 3 > freshAll + 3) return; if (drop == 0) break;
                }
            }
            // half a repair would be in the way of the later steps, which can take the whole part from the other side
            if (h.Points.Count(i => there[i] < 0 || db[there[i]]) * 4 > lostAtStart) return;
            int put = 0, back = 0;
            for (int i = 0; i < N; i++)
            {
                int j = there[i]; if (j < 0 || db[j] || !da[i]) continue; byte* v = V + (long)i * st, u = U + (long)j * st;
                if (h.Points.Contains(i) || !((PosOf(V, m, i) - want[j]).Length <= slack[j] + tol))
                {
                    NativeBuffer.Copy(u, v, st); float* f = (float*)(v + m.PosAt); f[0] = want[j].X; f[1] = want[j].Y; f[2] = want[j].Z; put++;
                    var M = move[j]; foreach (int q in m.Units) { f = (float*)(v + q); double x = f[0], y = f[1], z = f[2], x2 = M[0] * x + M[1] * y + M[2] * z, y2 = M[4] * x + M[5] * y + M[6] * z, z2 = M[8] * x + M[9] * y + M[10] * z, l = Math.Sqrt(x2 * x2 + y2 * y2 + z2 * z2), l0 = Math.Sqrt(x * x + y * y + z * z); if (l < 1e-9) continue; f[0] = (float)(x2 * l0 / l); f[1] = (float)(y2 * l0 / l); f[2] = (float)(z2 * l0 / l); }
                    if (uvMap != null) { float x, y; s.Uv(u, out x, out y); SetUv(m, v, (float)(uvMap[0] * x + uvMap[1] * y + uvMap[2]), (float)(uvMap[3] * x + uvMap[4] * y + uvMap[5])); }
                }
                h.Points.Remove(i); h.Maybe.Remove(i); da[i] = false; if (sure != null && i < sure.Length) sure[i] = false;
            }
            for (int t = 0; t < T; t++) if (ga[t] && !gb[t]) { int p = here[jx[3 * t]], q = here[jx[3 * t + (over ? 2 : 1)]], r = here[jx[3 * t + (over ? 1 : 2)]]; if (p < 0 || q < 0 || r < 0) continue; ix[3 * t] = (uint)p; ix[3 * t + 1] = (uint)q; ix[3 * t + 2] = (uint)r; ga[t] = false; back++; }
            if (put == 0 && back == 0) return; h.Copies.RemoveAll(c => Enumerable.Range(c[0], c[1] - c[0]).All(i => i >= N || !da[i]));
            if (back > 0) { h.Ranges.Clear(); for (int t = 0; t < T; t++) if (ga[t]) { int e = t; while (e < T && ga[e]) e++; h.Ranges.Add(new[] { 3 * t, 3 * e }); t = e; } }
            string from = (s.Name ?? "").Split((char)47).Last(); if (h.Points.Count == 0 && h.Ranges.Count == 0) { m.Note = m.Gaps + (m.Gaps == 1 ? " gap" : " gaps") + " rebuilt from the same part on the other side" + (from == "" ? "" : ", " + from); m.Harm = null; m.LostTriangles = m.Guessed = 0; }
            else m.Note = (m.Note ?? "") + ", " + put + " points taken from the same part on the other side";
        }
    }
}