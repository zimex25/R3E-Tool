// Copies: a damaged part whose points are numbered like those of another part is made whole number by number: nothing has to be guessed.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        readonly HashSet<Mesh> copied = new HashSet<Mesh>(), complete = new HashSet<Mesh>();   // complete: its own triangles are all there, a second layer must not be laid over them

        void Copies()
        {
            if (NoDonors || Environment.GetEnvironmentVariable("NOCOPIES") != null) return; string full = System.IO.Path.GetFullPath(Path); int cut = full.ToLowerInvariant().LastIndexOf("\\car_models\\", StringComparison.Ordinal); if (cut < 0) return; string root = full.Substring(0, cut + 12), here = full.Substring(cut + 12); const string end = "_template.kluns.public"; if (!here.EndsWith(end, StringComparison.OrdinalIgnoreCase)) return; here = here.Substring(0, here.Length - end.Length);
            var open = new Dictionary<string, Archive>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (string line in copies)
                {
                    if (!line.StartsWith(here + "|", StringComparison.OrdinalIgnoreCase)) continue; var q = line.Split('|');
                    foreach (var m in Meshes.Where(z => z != null && Bare(z) == q[1] && !z.Helper && z.PosAt >= 0 && z.BoneAt < 0).Distinct().ToList())
                    {
                        if (m.Intact && (m.Gaps == 0 || m.Stored > 0 && Math.Abs(m.Stored - m.IndexCount / 3) <= 3)) continue; if (m.Exact && m.Intact && m.Note != null && m.Note.Contains("round gauge glass")) continue;
                        try { if (!Shifted(m, q, root, end, here, open)) Copy(m, q, root, end, here, open); } catch (InvalidOperationException) { } catch (IndexOutOfRangeException) { }
                    }
                }
            }
            finally { foreach (var x in open.Values) if (x != null) x.Dispose(); }
        }

        Archive Sister(string name, string root, string end, string here, Dictionary<string, Archive> open)
        {
            if (name.Equals(here, StringComparison.OrdinalIgnoreCase)) return PlainSelf(); Archive y; if (open.TryGetValue(name, out y)) return y; bool was = rawOpen; rawOpen = true; try { string f = root + name + end; y = File.Exists(f) ? Open(f) : null; } catch (Exception) { y = null; } finally { rawOpen = was; } open[name] = y; return y;
        }

        /// <summary>The copy is whole. Behind a gap the points here are numbered with a shift, so a run of good points is tried against every place in the copy;
        /// the best one tells how the copy must be moved. It counts when nearly all good points then lie on points of the copy.</summary>
        bool Shifted(Mesh m, string[] q, string root, string end, string here, Dictionary<string, Archive> open)
        {
            var self = PlainSelf(); if (self == null) return false; var raw = self.Meshes[Meshes.IndexOf(m)]; if (raw == null || Bare(raw) != Bare(m)) return false;
            for (int d = 2; d + 1 < q.Length; d += 2)
            {
                var y = Sister(q[d], root, end, here, open); if (y == null) continue; var o = y.Meshes.FirstOrDefault(z => z != null && z != raw && Bare(z) == q[d + 1] && z.Intact && z.Gaps == 0 && z.PosAt >= 0); if (o == null) continue; var his = Plain(y, o); int N = his.P.Length; if (N < 12) continue; double big = 0; var c0 = his.P[0]; foreach (var p in his.P) big = Math.Max(big, (p - c0).Len);
                double tol = 0.004 * big + 0.0003; bool dirsKnown = o.NormalAt >= 0 && m.NormalAt >= 0; double[] best = null; int most = 0, of = 0; Archive src = null; Mesh from = null; Cover.Sheet mine = null; List<int> left = null; var grid = new Dictionary<long, List<int>>(Mix.It); double cell = 2 * tol; Func<double, double, double, long> spot = (X, Y, Z) => (long)Math.Floor(X / cell) * 73856093L ^ (long)Math.Floor(Y / cell) * 19349663L ^ (long)Math.Floor(Z / cell) * 83492791L;
                foreach (bool now in new[] { false, true })
                {
                    var a = now ? this : self; var t = now ? m : raw; if (t.PosAt < 0 || a.VertexData(t) == null || now && !t.Intact) continue; var sheet = Plain(a, t); var lost = new HashSet<int>(t.LostSet ?? new int[0]); if (t.Shaky != null) lost.UnionWith(t.Shaky); var good = Enumerable.Range(0, Math.Min(t.VertexCount, sheet.P.Length)).Where(i => !lost.Contains(i) && sheet.P[i].Len < 50 && sheet.P[i].Len > 1e-6 && (t.NormalAt < 0 || Math.Abs(sheet.D[i].Len - 1) < 0.05)).ToList(); if (good.Count < 12) continue;
                    var runs = new List<List<int>>(); for (int least = 11; least >= 7 && runs.Count == 0; least -= 2) for (int i = 0; i < good.Count;) { int j = i; while (j + 1 < good.Count && good[j + 1] == good[j] + 1) j++; for (int k = i; k + least <= j; k += Math.Max(6, (j - i) / 6)) runs.Add(good.GetRange(k, Math.Min(18, j - k + 1))); i = j + 1; } if (runs.Count > 24) runs = runs.Where((r, i) => i % (runs.Count / 24 + 1) == 0).ToList();
                    foreach (var run in runs)
                    {
                        double span = run.Max(i => (sheet.P[i] - sheet.P[run[0]]).Len); if (span < 0.02 * big) continue; double low = 1e9; double[] keep = null; for (int e = 0; e + run.Count <= N; e++)
                        {
                            // the distances inside the run must be the same (or all stretched alike)
                            double r1 = 0, r2 = 0; bool no = false; for (int k = 1; k < run.Count; k++) { double u = (sheet.P[run[k]] - sheet.P[run[0]]).Len, v = (his.P[e + k] - his.P[e]).Len; r1 += u; r2 += v; } if (r2 < 1e-6) continue; double z = r1 / r2; if (z < 0.6 || z > 1.7) continue; for (int k = 1; k < run.Count && !no; k++) if (Math.Abs((sheet.P[run[k]] - sheet.P[run[0]]).Len - z * (his.P[e + k] - his.P[e]).Len) > 0.12 * span + tol) no = true; if (no) continue;
                            var A = Affine(his, sheet.P, sheet.D, run, dirsKnown ? 0.15 * big : 0, e - run[0]); if (A == null) continue; double off = 0; for (int k = 0; k < run.Count; k++) off = Math.Max(off, (Moved(A, his.P[e + k]) - sheet.P[run[k]]).Len); if (off < low) { low = off; keep = A; }
                        }
                        if (keep == null || low > tol) continue;
                        for (int turn = 0; turn < 4; turn++)
                        {   // all points: each one to the closest point of the copy, then the place once more from all of them
                            var A = keep; grid.Clear(); var there = his.P.Select(p => Moved(A, p)).ToArray(); for (int i = 0; i < N; i++) { long k = spot(there[i].X, there[i].Y, there[i].Z); List<int> l; if (!grid.TryGetValue(k, out l)) grid[k] = l = new List<int>(2); l.Add(i); }
                            double reach = turn == 0 ? 2 * tol : tol; var pairs = new List<int[]>(); int hit = 0; foreach (int i in good) { int c = Nearest(sheet.P[i], sheet.D[i], there, his.D, A, grid, spot, tol); if (c < 0) continue; if ((there[c] - sheet.P[i]).Len < tol) hit++; pairs.Add(new[] { i, c }); } if (hit > most) { most = hit; best = A; of = good.Count; src = a; from = t; mine = sheet; left = good; }
                            if (pairs.Count < 12) break; var idx = pairs.Select(p => p[0]).ToList(); var map = pairs.ToDictionary(p => p[0], p => p[1]); keep = AffineOf(his, sheet, pairs, dirsKnown ? 0.1 * big : 0); if (keep == null) break;
                        }
                        if (most > 0.97 * of) break;
                    }
                    if (best != null && most > 0.9 * of) break;
                }
                if (Cover.Log != null) Cover.Log("copy " + Bare(m) + " shifted like " + q[d] + " " + q[d + 1] + ": " + most + " of " + of + " points"); if (best == null || most < 0.8 * of || most < 12) continue;
                double det = best[0] * (best[5] * best[10] - best[6] * best[9]) - best[1] * (best[4] * best[10] - best[6] * best[8]) + best[2] * (best[4] * best[9] - best[5] * best[8]); if (Math.Abs(det) < 0.2 || Math.Abs(det) > 5) continue; var tris = AllOf(y, o); int st = from.Stride; byte* V = src.VertexData(from); long vb = (long)N * st; var buf = new NativeBuffer(vb + 12L * tris.Count);
                var at = his.P.Select(p => Moved(best, p)).ToArray(); var dir = his.D.Select(n => { var e = new Knit.V3(best[0] * n.X + best[1] * n.Y + best[2] * n.Z, best[4] * n.X + best[5] * n.Y + best[6] * n.Z, best[8] * n.X + best[9] * n.Y + best[10] * n.Z); double l = e.Len; return l > 1e-9 ? e.By(1 / l) : n; }).ToArray(); var likes = new int[N]; var own = new bool[N];
                for (int i = 0; i < N; i++) { double top = 1e9; foreach (int k in left) { double z = (mine.P[k] - at[i]).Len + 0.02 * big * (1 - (mine.D[k].X * dir[i].X + mine.D[k].Y * dir[i].Y + mine.D[k].Z * dir[i].Z)); if (z < top) { top = z; likes[i] = k; } } own[i] = (mine.P[likes[i]] - at[i]).Len < tol && mine.D[likes[i]].X * dir[i].X + mine.D[likes[i]].Y * dir[i].Y + mine.D[likes[i]].Z * dir[i].Z > 0.9; }
                bool uv = from.UvAt >= 0 && o.UvAt >= 0; if (uv) { int same = 0, all = 0; for (int i = 0; i < N; i++) if (own[i]) { all++; if (Math.Abs(mine.U[likes[i]] - his.U[i]) + Math.Abs(mine.W[likes[i]] - his.W[i]) < 0.02) same++; } uv = same > 0.7 * all; } double[] spread = null; if (!uv && from.UvAt >= 0) spread = Places(at, dir, likes, own, mine, left, big);
                for (int i = 0; i < N; i++)
                {
                    byte* to = buf.Ptr + (long)i * st; NativeBuffer.Copy(V + (long)likes[i] * st, to, st); float* f = (float*)(to + from.PosAt); f[0] = (float)at[i].X; f[1] = (float)at[i].Y; f[2] = (float)at[i].Z; if (from.NormalAt >= 0 && !own[i]) { f = (float*)(to + from.NormalAt); f[0] = (float)dir[i].X; f[1] = (float)dir[i].Y; f[2] = (float)dir[i].Z; }
                    if (uv) { if (from.UvHalf) { ushort* h = (ushort*)(to + from.UvAt); h[0] = ToHalf((float)his.U[i]); h[1] = ToHalf((float)(1 - his.W[i])); } else { f = (float*)(to + from.UvAt); f[0] = (float)his.U[i]; f[1] = (float)(1 - his.W[i]); } }
                    else if (spread != null && !own[i]) { if (from.UvHalf) { ushort* h = (ushort*)(to + from.UvAt); h[0] = ToHalf((float)spread[2 * i]); h[1] = ToHalf((float)(1 - spread[2 * i + 1])); } else { f = (float*)(to + from.UvAt); f[0] = (float)spread[2 * i]; f[1] = (float)(1 - spread[2 * i + 1]); } }
                }
                uint* w = (uint*)(buf.Ptr + vb); foreach (var t in tris) { *w++ = (uint)t[0]; *w++ = (uint)t[det < 0 ? 2 : 1]; *w++ = (uint)t[det < 0 ? 1 : 2]; }
                double x0 = at.Min(p => p.X), x1 = at.Max(p => p.X), y0 = at.Min(p => p.Y), y1 = at.Max(p => p.Y), z0 = at.Min(p => p.Z), z1 = at.Max(p => p.Z); int posAt = from.PosAt, normalAt = from.NormalAt, uvAt = from.UvAt; bool uvHalf = from.UvHalf; if (m.Own != null) m.Own.Dispose(); m.Own = buf; m.Stride = st; m.PosAt = posAt; m.NormalAt = normalAt; m.UvAt = uvAt; m.UvHalf = uvHalf; m.VertexCount = N; m.IndexCount = 3 * tris.Count; m.LostSet = null; m.Shaky = null; m.Rebuilt = null; m.Harm = null; m.Intact = true; m.Problem = null; m.Gaps = Math.Max(1, m.Gaps); m.Guessed = m.LostTriangles = 0; m.Stored = tris.Count; m.Whole = m.Exact = true; m.Sphere = new[] { (float)(x0 + x1) / 2, (float)(y0 + y1) / 2, (float)(z0 + z1) / 2, (float)Gap(x1 - x0, y1 - y0, z1 - z0) / 2 };
                m.Note = "made whole from the same part elsewhere: " + q[d + 1].Replace("shape", "") + (y == self ? "" : " of " + q[d].Substring(q[d].IndexOf((char)92) + 1).Replace((char)92, (char)32)) + (uv || from.UvAt < 0 ? "" : ", picture places from the points beside"); return true;
            }
            return false;
        }

        /// <summary>A part put in from elsewhere (b, laid out like s) gets the picture places that this part still has.</summary>
        void OwnPlaces(Mesh m, Mesh s, NativeBuffer b)
        {
            var self = PlainSelf(); if (self == null || s.UvAt < 0 || s.NormalAt < 0) return; var raw = self.Meshes[Meshes.IndexOf(m)]; if (raw == null || raw.PosAt < 0 || raw.UvAt < 0 || self.VertexData(raw) == null) return; var sheet = Plain(self, raw); var lost = new HashSet<int>(raw.LostSet ?? new int[0]); if (raw.Shaky != null) lost.UnionWith(raw.Shaky);
            int N = s.VertexCount; var at = new Knit.V3[N]; var dir = new Knit.V3[N]; for (int i = 0; i < N; i++) { float* f = (float*)(b.Ptr + (long)i * s.Stride + s.PosAt), n = (float*)(b.Ptr + (long)i * s.Stride + s.NormalAt); at[i] = new Knit.V3(f[0], f[1], f[2]); dir[i] = new Knit.V3(n[0], n[1], n[2]); }
            double big = at.Max(p => (p - at[0]).Len), tol = 0.03 * big; var good = Enumerable.Range(0, Math.Min(raw.VertexCount, sheet.P.Length)).Where(i => !lost.Contains(i) && at.Any(p => (p - sheet.P[i]).Len < tol)).ToList(); if (Cover.Log != null) Cover.Log("own places " + Bare(m) + ": " + good.Count + " points, " + good.Count(i => at.Any(p => (p - sheet.P[i]).Len < 0.004 * big)) + " exact"); if (good.Count < 9) return;
            var likes = new int[N]; var own = new bool[N]; for (int i = 0; i < N; i++) { double top = 1e9; foreach (int k in good) { double z = (sheet.P[k] - at[i]).Len; if (z < top) { top = z; likes[i] = k; } } own[i] = top < 0.002 * big; }
            var uv = Places(at, dir, likes, own, sheet, good, big); for (int i = 0; i < N; i++) { byte* to = b.Ptr + (long)i * s.Stride + s.UvAt; float u = (float)uv[2 * i], w = (float)(1 - uv[2 * i + 1]); if (s.UvHalf) { ((ushort*)to)[0] = ToHalf(u); ((ushort*)to)[1] = ToHalf(w); } else { ((float*)to)[0] = u; ((float*)to)[1] = w; } }
        }

        /// <summary>Picture places of the points that were lost: the places of the good points around are carried on in a straight line.</summary>
        static double[] Places(Knit.V3[] at, Knit.V3[] dir, int[] likes, bool[] own, Cover.Sheet mine, List<int> good, double big)
        {
            var r = new double[2 * at.Length]; for (int i = 0; i < at.Length; i++)
            {
                r[2 * i] = mine.U[likes[i]]; r[2 * i + 1] = mine.W[likes[i]]; if (own[i]) continue; var near = good.Select(k => new { k, z = (mine.P[k] - at[i]).Len + 0.1 * big * (1 - (mine.D[k].X * dir[i].X + mine.D[k].Y * dir[i].Y + mine.D[k].Z * dir[i].Z)) }).OrderBy(q => q.z).Take(9).ToList(); double h = near[near.Count / 2].z + 1e-9;
                // least squares: place = a + b * (point - here), with b held a little small
                var M = new double[4, 6]; foreach (var q in near) { double w = 1 / (0.05 + q.z * q.z / (h * h)); var e = (mine.P[q.k] - at[i]).By(1 / h); var v = new[] { 1, e.X, e.Y, e.Z, mine.U[q.k], mine.W[q.k] }; for (int a = 0; a < 4; a++) for (int c = 0; c < 6; c++) M[a, c] += w * v[a] * v[c]; } for (int a = 1; a < 4; a++) M[a, a] += 0.02;
                bool ok = true; for (int a = 0; a < 4 && ok; a++) { int top = a; for (int c = a + 1; c < 4; c++) if (Math.Abs(M[c, a]) > Math.Abs(M[top, a])) top = c; if (Math.Abs(M[top, a]) < 1e-9) { ok = false; break; } for (int c = 0; c < 6; c++) { double t = M[a, c]; M[a, c] = M[top, c]; M[top, c] = t; } for (int d = 0; d < 4; d++) if (d != a) { double t = M[d, a] / M[a, a]; for (int c = a; c < 6; c++) M[d, c] -= t * M[a, c]; } }
                if (ok) { double u = M[0, 4] / M[0, 0], w = M[0, 5] / M[0, 0]; if (!double.IsNaN(u + w)) { r[2 * i] = u; r[2 * i + 1] = w; } }
            }
            return r;
        }

        static int Nearest(Knit.V3 p, Knit.V3 n, Knit.V3[] there, Knit.V3[] dirs, double[] A, Dictionary<long, List<int>> grid, Func<double, double, double, long> spot, double tol)
        {
            int best = -1; double top = 1e9; var seen = new HashSet<long>(); for (int q = 0; q < 8; q++) { List<int> l; long key = spot(p.X + ((q & 1) == 0 ? -tol : tol), p.Y + ((q & 2) == 0 ? -tol : tol), p.Z + ((q & 4) == 0 ? -tol : tol)); if (!seen.Add(key) || !grid.TryGetValue(key, out l)) continue; foreach (int i in l) { double d = (there[i] - p).Len; if (d > 2 * tol) continue; var e = dirs[i]; double x = A[0] * e.X + A[1] * e.Y + A[2] * e.Z, y = A[4] * e.X + A[5] * e.Y + A[6] * e.Z, z = A[8] * e.X + A[9] * e.Y + A[10] * e.Z, len = Gap(x, y, z); d += 0.3 * tol * (1 - (len < 1e-9 ? 0 : (x * n.X + y * n.Y + z * n.Z) / len)); if (d < top) { top = d; best = i; } } } return best;
        }
        static double[] AffineOf(Cover.Sheet his, Cover.Sheet mine, List<int[]> pairs, double lift) { var a = new Cover.Sheet { P = pairs.Select(p => his.P[p[1]]).ToArray(), D = pairs.Select(p => his.D[p[1]]).ToArray() }; return Affine(a, pairs.Select(p => mine.P[p[0]]).ToArray(), pairs.Select(p => mine.D[p[0]]).ToArray(), Enumerable.Range(0, pairs.Count).ToList(), lift); }

        void Copy(Mesh m, string[] q, string root, string end, string here, Dictionary<string, Archive> open)
        {
            var self = PlainSelf(); if (self == null) return; var s = self.Meshes[Meshes.IndexOf(m)]; if (s == null || Bare(s) != Bare(m) || s.PosAt < 0 || self.VertexData(s) == null) return; int N = s.VertexCount, T = s.IndexCount / 3, st = s.Stride; if (N < 24 || T < 8) return;
            var mine = Plain(self, s); var bad = new bool[N]; if (s.LostSet != null) foreach (int i in s.LostSet) if (i < N) bad[i] = true; bool hasBall = s.Sphere != null && s.Sphere[3] > 1e-4f && s.Sphere[3] < 50; for (int i = 0; i < N; i++) { var p = mine.P[i]; if (!(p.Len < 50) || p.Len < 1e-6 || !(Math.Abs(mine.D[i].Len - 1) < 0.1)) bad[i] = true; }
            Func<int, int, int, long[]> key = (a, b, c) => { long x = Math.Min(a, Math.Min(b, c)), z = Math.Max(a, Math.Max(b, c)), y = (long)a + b + c - x - z; return new[] { x << 40 | y << 20 | z }; }; if (N >= 1 << 20) return;
            var have = new Dictionary<long, int[]>(); if (s.Intact) foreach (var t in Certain(self, s).T) if (!bad[t[0]] && !bad[t[1]] && !bad[t[2]]) have[key(t[0], t[1], t[2])[0]] = t; int own = have.Count; var spots = (Knit.V3[])mine.P.Clone(); var dirs = (Knit.V3[])mine.D.Clone(); var U = (double[])mine.U.Clone(); var W = (double[])mine.W.Clone(); var filled = new List<int>(); var from = new List<string>(); bool whole = false;
            for (int d = 2; d + 1 < q.Length && !whole; d += 2)
            {
                var y = Sister(q[d], root, end, here, open); if (y == null) continue;
                var o = y.Meshes.FirstOrDefault(z => z != null && z != s && Bare(z) == q[d + 1] && z.Intact && z.VertexCount == N && z.IndexCount == 3 * T); if (o == null) continue; var his = Plain(y, o); var lost = new bool[N]; if (o.LostSet != null) foreach (int i in o.LostSet) if (i < N) lost[i] = true; for (int i = 0; i < N; i++) if (!(his.P[i].Len < 50) || his.P[i].Len < 1e-6) lost[i] = true;
                var both = Enumerable.Range(0, N).Where(i => !bad[i] && !lost[i]).ToList(); if (both.Count < 8) continue; double big = 0; var c0 = his.P[both[0]]; foreach (int i in both) big = Math.Max(big, (his.P[i] - c0).Len); if (big < 1e-4) continue; bool dirsKnown = o.NormalAt >= 0 && s.NormalAt >= 0;
                double[] A = null; double tol = 0.004 * big + 0.0004; int fit = 0; var use = both; for (int turn = 0; turn < 5; turn++) { A = Affine(his, spots, dirs, use, dirsKnown ? 0.15 * big : 0); if (A == null) break; var B = A; var off = both.Select(i => (Moved(B, his.P[i]) - spots[i]).Len).ToList(); fit = off.Count(z => z < tol); double lim = Math.Max(tol, 2.5 * off.OrderBy(z => z).ElementAt(off.Count / 2)); use = both.Where((i, k) => off[k] < lim).ToList(); if (use.Count < 8) { A = null; break; } }
                if (Cover.Log != null) Cover.Log("copy " + Bare(m) + " like " + q[d] + " " + q[d + 1] + ": " + fit + " of " + both.Count + " points, gaps there " + o.Gaps); if (A == null || fit < 0.9 * both.Count) continue;
                double det = A[0] * (A[5] * A[10] - A[6] * A[9]) - A[1] * (A[4] * A[10] - A[6] * A[8]) + A[2] * (A[4] * A[9] - A[5] * A[8]); if (Math.Abs(det) < 0.2 || Math.Abs(det) > 5) continue; var gives = o.Gaps == 0 ? AllOf(y, o) : Certain(y, o).T; if (gives.Count == 0) continue;
                // do both list the same triangles where both are whole?
                var his1 = new HashSet<long>(gives.Select(t => key(t[0], t[1], t[2])[0])); if (o.Gaps == 0) { int same = have.Keys.Count(k => his1.Contains(k)); if (Cover.Log != null) Cover.Log("  same triangles " + same + " of " + have.Count); if (have.Count > 8 && same < 0.6 * have.Count) continue; have.Clear(); whole = true; }
                bool uvSame = m.UvAt >= 0 && o.UvAt >= 0 && both.Count(i => Math.Abs(his.U[i] - mine.U[i]) + Math.Abs(his.W[i] - mine.W[i]) < 0.02) > 0.8 * both.Count; int more = 0; var need = new HashSet<int>(gives.SelectMany(t => t));
                foreach (int i in need) if (bad[i] && !lost[i])
                    {
                        spots[i] = Moved(A, his.P[i]); var n = his.D[i]; var e = new Knit.V3(A[0] * n.X + A[1] * n.Y + A[2] * n.Z, A[4] * n.X + A[5] * n.Y + A[6] * n.Z, A[8] * n.X + A[9] * n.Y + A[10] * n.Z); double l = e.Len; dirs[i] = l > 1e-9 ? e.By(1 / l) : n; bad[i] = false; filled.Add(i); U[i] = uvSame ? his.U[i] : double.NaN; W[i] = uvSame ? his.W[i] : double.NaN;
                    }
                foreach (var t in gives) { if (bad[t[0]] || bad[t[1]] || bad[t[2]]) continue; long k = key(t[0], t[1], t[2])[0]; if (!have.ContainsKey(k)) { have[k] = det < 0 ? new[] { t[0], t[2], t[1] } : t; more++; } }
                if (more > 0) from.Add(Bare(o).Replace("shape", "") + (y == self ? "" : " of " + q[d].Substring(q[d].IndexOf('\\') + 1).Replace('\\', ' '))); if (have.Count >= T) whole = true;
            }
            int now = m.Intact ? m.IndexCount / 3 : 0; if (Cover.Log != null) Cover.Log("copy " + Bare(m) + " certain " + own + " now " + have.Count + " of " + T + ", before " + now + (whole ? " whole" : "")); if (from.Count == 0 || !whole && (have.Count <= now || have.Count < 0.6 * T)) return;
            // everything else of a point that was lost comes from the closest one that was not
            var good = Enumerable.Range(0, N).Where(i => !bad[i] && !filled.Contains(i)).ToList(); if (good.Count == 0) return; copied.Add(m); byte* V = self.VertexData(s); long vb = (long)N * st; var buf = new NativeBuffer(vb + 12L * have.Count); NativeBuffer.Copy(V, buf.Ptr, vb);
            foreach (int i in filled)
            {
                int like = good[0]; double top = 1e9; foreach (int k in good) { double z = (spots[k] - spots[i]).Len + 0.01 * (1 - (dirs[k].X * dirs[i].X + dirs[k].Y * dirs[i].Y + dirs[k].Z * dirs[i].Z)); if (z < top) { top = z; like = k; } }
                byte* to = buf.Ptr + (long)i * st; NativeBuffer.Copy(V + (long)like * st, to, st); float* f = (float*)(to + s.PosAt); f[0] = (float)spots[i].X; f[1] = (float)spots[i].Y; f[2] = (float)spots[i].Z; if (s.NormalAt >= 0) { f = (float*)(to + s.NormalAt); f[0] = (float)dirs[i].X; f[1] = (float)dirs[i].Y; f[2] = (float)dirs[i].Z; }
                if (s.UvAt >= 0 && !double.IsNaN(U[i])) { if (s.UvHalf) { ushort* h = (ushort*)(to + s.UvAt); h[0] = ToHalf((float)U[i]); h[1] = ToHalf((float)(1 - W[i])); } else { f = (float*)(to + s.UvAt); f[0] = (float)U[i]; f[1] = (float)(1 - W[i]); } }
            }
            uint* w = (uint*)(buf.Ptr + vb); foreach (var t in have.Values) foreach (int v in t) *w++ = (uint)v; if (m.Own != null) m.Own.Dispose(); m.Own = buf; m.Stride = st; m.PosAt = s.PosAt; m.NormalAt = s.NormalAt; m.UvAt = s.UvAt; m.UvHalf = s.UvHalf; m.VertexCount = N; m.IndexCount = 3 * have.Count; m.LostSet = Enumerable.Range(0, N).Where(i => bad[i]).ToArray(); m.Shaky = null; m.Rebuilt = null; m.Harm = null; m.Intact = true; m.Problem = null; m.Gaps = Math.Max(1, m.Gaps); m.Guessed = 0; m.Stored = whole ? have.Count : T; m.LostTriangles = Math.Max(0, T - have.Count); m.Whole = whole; m.Exact = whole; m.Note = "made whole from the same part elsewhere: " + string.Join(", ", from);
            double x0 = 1e9, y0 = 1e9, z0 = 1e9, x1 = -1e9, y1 = -1e9, z1 = -1e9; foreach (var t in have.Values) foreach (int v in t) { var p = spots[v]; x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); z0 = Math.Min(z0, p.Z); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); z1 = Math.Max(z1, p.Z); } if (m.Sphere == null || whole) m.Sphere = new[] { (float)(x0 + x1) / 2, (float)(y0 + y1) / 2, (float)(z0 + z1) / 2, (float)Gap(x1 - x0, y1 - y0, z1 - z0) / 2 };
        }

        static List<int[]> AllOf(Archive x, Mesh s) { uint* ix = x.IndexData(s); var r = new List<int[]>(); for (int t = 0; t < s.IndexCount / 3; t++) { int a = (int)ix[3 * t], b = (int)ix[3 * t + 1], c = (int)ix[3 * t + 2]; if (a < s.VertexCount && b < s.VertexCount && c < s.VertexCount && a != b && b != c && a != c) r.Add(new[] { a, b, c }); } return r; }
        static Knit.V3 Moved(double[] a, Knit.V3 p) { return new Knit.V3(a[0] * p.X + a[1] * p.Y + a[2] * p.Z + a[3], a[4] * p.X + a[5] * p.Y + a[6] * p.Z + a[7], a[8] * p.X + a[9] * p.Y + a[10] * p.Z + a[11]); }
        /// <summary>The move, turn and stretch that brings the points of the copy onto the points with the same numbers here. The directions take part as points a little above the surface, so a flat part is held too.</summary>
        static double[] Affine(Cover.Sheet his, Knit.V3[] spots, Knit.V3[] dirs, List<int> use, double lift, int shift = 0)
        {
            var M = new double[4, 4]; var R = new double[4, 3]; Knit.V3 mid = new Knit.V3(0, 0, 0), mid2 = mid; foreach (int i in use) { mid = mid + his.P[i + shift]; mid2 = mid2 + spots[i]; } mid = mid.By(1.0 / use.Count); mid2 = mid2.By(1.0 / use.Count);
            Action<Knit.V3, Knit.V3, double> add = (p, r, w) => { var a = new[] { p.X, p.Y, p.Z, 1 }; var b = new[] { r.X, r.Y, r.Z }; for (int i = 0; i < 4; i++) { for (int j = 0; j < 4; j++) M[i, j] += w * a[i] * a[j]; for (int j = 0; j < 3; j++) R[i, j] += w * a[i] * b[j]; } };
            foreach (int i in use) { var p = his.P[i + shift] - mid; var r = spots[i] - mid2; add(p, r, 1); if (lift > 0 && his.D[i + shift].Len > 0.5) add(p + his.D[i + shift].By(lift), r + dirs[i].By(lift), 0.02); }
            for (int c = 0; c < 4; c++) { int top = c; for (int r = c + 1; r < 4; r++) if (Math.Abs(M[r, c]) > Math.Abs(M[top, c])) top = r; if (Math.Abs(M[top, c]) < 1e-12) return null; for (int j = 0; j < 4; j++) { double z = M[c, j]; M[c, j] = M[top, j]; M[top, j] = z; } for (int j = 0; j < 3; j++) { double z = R[c, j]; R[c, j] = R[top, j]; R[top, j] = z; } for (int r = 0; r < 4; r++) if (r != c) { double k = M[r, c] / M[c, c]; for (int j = 0; j < 4; j++) M[r, j] -= k * M[c, j]; for (int j = 0; j < 3; j++) R[r, j] -= k * R[c, j]; } }
            var A = new double[12]; for (int j = 0; j < 3; j++) { for (int i = 0; i < 3; i++) A[4 * j + i] = R[i, j] / M[i, i]; double t = R[3, j] / M[3, 3]; A[4 * j + 3] = t + (j == 0 ? mid2.X : j == 1 ? mid2.Y : mid2.Z) - (A[4 * j] * mid.X + A[4 * j + 1] * mid.Y + A[4 * j + 2] * mid.Z); } return A;
        }
    }
}
