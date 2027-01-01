// Weave: a part can lose the places of many points while its list of triangles is still complete. Then it is known how every point hangs together
// with the others, and its place can be found: on the edge of the part beside it (both parts share the points of a seam), on the other half of
// the same part, or, when nothing knows it, smoothly between the points around it. No triangle is lost that way.
using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        sealed class Known { public uint[] Ix; public Knit.V3[] P, D; public bool[] Good; public HashSet<int> Given; }
        readonly Dictionary<Mesh, Known> ruledPoints = new Dictionary<Mesh, Known>();

        const double Few = 0.0003; const int Most = 70000; Dictionary<Mesh, Cover.Sheet> certain;
        Cover.Sheet CertainOf(Archive x, Mesh m) { Cover.Sheet s; if (certain == null) certain = new Dictionary<Mesh, Cover.Sheet>(); if (!certain.TryGetValue(m, out s)) certain[m] = s = Certain(x, m); return s; }
        bool smallOnes;
        /// <summary>Parts for which something real is there: the other side, the next detail level or the same part of another car shows them better than points guessed smoothly between the known ones. Looked at one by one.</summary>
        static readonly HashSet<string> NotWoven = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"raceroom\raceroom_fr2\car|lr_calipershape1", @"ford\ford_mustang_imsa_gto\cockpit|interiormirrorr_holdershape", @"ktm\ktm_xbowrr\cockpit|cockpit_repeatingshape1", @"ruf\rt12r\cockpit|interiormirrorr_holdershape", @"porsche\porsche_944turbocup\cockpit|interiormirrorl_holdershape",
            @"saleen\saleen_s7r\cockpit|interiormirrorrshape1", @"dtm\bmw_m4_dtm\cockpit|interiormirror_cockpitshape", @"dtm\bmw_m4_dtm\cockpit|interiormirrorr_holdershape", @"tatuus\tatuus_f4\cockpit|cockpit_repeatingshape2",
            @"ktm\ktm_xbowgt4\car|rr_wao_pushrod_ashape", @"audi\audi_r18\car|rf_diveplane_01_ashape", @"bmw\z4_2012\cockpit|interiormirrorr_holdershape", @"bmw\e90_320_tc\car|trunk_bshape1", @"dmd\dmd_p21\car|mirrorr_bshape",
            @"callaway\callaway_corvettec7r\car|glass_cockpitshape", @"koenigsegg\koenigsegg_ccgt\cockpit|interiormirrorr_holdershape", @"raceroom\raceroom_frj\cockpit|interiormirrorr_holdershape", @"audi\audi_r8lms2015\cockpit|cockpitmotecshape",
            @"aquila\aquila_cr1\car|lr_wheel_bshape",
            @"nissan\nissan_300zx\car|glass_cockpitshape",
            @"lynkco\lynkco_cyantcr\car|hood_bshape1",
            @"alfaromeo\alfaromeo_giuliettatcr\cockpit|interiormirrorrshape",
            @"carlsson\carlsson_slk_340_judd\car|fr_diveplane_02_bshape",
            @"carlsson\carlsson_slk_340_judd\car|bumper_bshape1",
            @"dtm\audi_v8_dtm\car|mirrorr_ashape",
            @"ford\gt\cockpit|cockpit_repeatingshape5",
            @"ford\ford_mustang_imsa_gto\car|splitter_ashape",
            @"ford\ford_mustang_imsa_gto\car|splitter_bshape1",
            @"dtm\opel_omega_evo_500_dtm\car|bumper_ashape",
            @"dtm\opel_omega_evo_500_dtm\car|bumper_bshape",
            @"zakspeed\zakspeed_capri\cockpit|interiormirrorr_holdershape",
            @"cadillac\cadillac_cts_v_r\cockpit|cockpit_repeatingshape6",
            @"cadillac\cadillac_cts_v_r\car|wing_bshape",
            @"porsche\porsche_964carreracup\cockpit|cockpit_repeatingshape3",
            @"dtm\mercedes_amgc63dtm2016\car|mirrorl_ashape",
            @"lamborghini\lamborghini_temerariogt3\car|glass_cockpitshape",
            @"audi\audi_tt_rs_vln\car|bumper_bshape",
            @"ruf\rt12r\cockpit|interiormirrorl_holdershape",
            @"volvo\volvo_wtcc2016tc1\car|wing_bshape1",
            @"bmw\bmw_m1_procar\cockpit|cockpit_repeatingshape7",
            @"mistral\mistral_m530\car|splitter_ashape1",
            @"raceroom\raceroom_fr3\car|rr_calipershape",
            @"raceroom\raceroom_fr3\car|rf_calipershape",
            @"ruf\rt12r\cockpit|cockpit_repeatingshape5",
        };
        bool Woven(Mesh m) { string p = System.IO.Path.GetFullPath(Path).Replace((char)47, (char)92); var q = p.Split((char)92); if (q.Length < 3) return true; string f = q[q.Length - 1]; int c = f.IndexOf("_template", StringComparison.OrdinalIgnoreCase); return !NotWoven.Contains(q[q.Length - 3] + "\\" + q[q.Length - 2] + "\\" + (c < 0 ? f : f.Substring(0, c)) + "|" + Bare(m)); }

        void Weaves(bool small)
        {
            if (Environment.GetEnvironmentVariable("NOWEAVE") != null) return; smallOnes = small; Archive self = null;
            foreach (var m in Meshes.Where(z => z != null && !z.Helper && z.PosAt >= 0 && z.BoneAt < 0 && z.Gaps > 0 && !(z.Whole && copied.Contains(z)) && (z.LostSet != null || copied.Contains(z) && Bare(z).Contains("wiper")) && z.VertexCount < Most && Woven(z)).Distinct().ToList())
            {
                try { if (self == null && (self = PlainSelf()) == null) return; var raw = self.Meshes[Meshes.IndexOf(m)]; if (raw == null || Bare(raw) != Bare(m) || raw.PosAt < 0 || raw.Gaps == 0 || self.VertexData(raw) == null || self.IndexData(raw) == null || raw.Harm != null && raw.Harm.Ranges.Count > 0 && !(ruledPoints.ContainsKey(m) && ruledPoints[m].Ix != null)) continue; var clock = System.Diagnostics.Stopwatch.StartNew(); Weave(m, self, raw); if (Cover.Log != null && clock.ElapsedMilliseconds > 300) Cover.Log("weave time " + Bare(m) + " " + clock.ElapsedMilliseconds + " of " + m.VertexCount); }
                catch (Exception e) { if (!(e is InvalidOperationException || e is IndexOutOfRangeException || e is ArgumentException || e is KeyNotFoundException)) throw; if (Cover.Log != null) Cover.Log("weave " + Bare(m) + " " + e); }
            }
        }

        static long Way2(int a, int b) { return (long)a << 32 | (uint)b; }
        static long Cell(Knit.V3 p, double e) { return (long)Math.Floor(p.X / e) * 73856093L ^ (long)Math.Floor(p.Y / e) * 19349663L ^ (long)Math.Floor(p.Z / e) * 83492791L; }

        void Weave(Mesh m, Archive self, Mesh raw)
        {
            int N = raw.VertexCount, T = raw.IndexCount / 3; Known k0; ruledPoints.TryGetValue(m, out k0); var ix = new uint[3 * T]; { uint* w0 = self.IndexData(raw); for (int i = 0; i < 3 * T; i++) ix[i] = k0 != null && k0.Ix != null ? k0.Ix[i] : w0[i]; } if (T < 8) return; var tri = new int[T][]; for (int t = 0; t < T; t++) { tri[t] = new[] { (int)ix[3 * t], (int)ix[3 * t + 1], (int)ix[3 * t + 2] }; if (tri[t].Any(v => v < 0 || v >= N)) return; }
            var mine = CertainOf(self, raw); var good = Sane(raw, mine); var P = mine.P; var D = mine.D; var given = new HashSet<int>(); if (k0 != null) { P = k0.P; D = k0.D; good = k0.Good; given = k0.Given; } P = (Knit.V3[])P.Clone(); D = (Knit.V3[])D.Clone(); good = (bool[])good.Clone(); var U = (double[])mine.U.Clone(); var W = (double[])mine.W.Clone(); var from = Enumerable.Range(0, N).Select(i => good[i] && !given.Contains(i) ? i : -1).ToArray(); var loose = Align(tri, ref P, ref D, ref U, ref W, ref good, ref from, Bare(m), raw.NormalAt >= 0); Doubtful(tri, P, good, raw.Sphere, Bare(m)); var had = (bool[])good.Clone();
            int sure = tri.Count(t => t.All(v => good[v])), lost = good.Count(z => !z); if (T - sure < (Bare(m).Contains("wiper") ? 1 : Math.Max(8, Few * T)) || N - lost < 12 || sure < 0.04 * T || sure < 5 || smallOnes != (T - sure < 0.06 * T)) return; bool complete = m.Intact && m.LostTriangles == 0 && m.IndexCount / 3 >= T - T / 500; if (Cover.Log != null) Cover.Log("weave try " + Bare(m) + " " + lost + " of " + N + ", " + sure + " of " + T); double big = raw.Sphere != null && raw.Sphere[3] > 1e-3f && raw.Sphere[3] < 50 ? 2 * raw.Sphere[3] : 0; if (big == 0) return;
            
            if (N > 20000)
            {   // in a big part: is there anything to win? Triangles of loose pieces of which nothing is known cannot be made
                var one = new int[N]; for (int i = 0; i < N; i++) one[i] = i; Func<int, int> top0 = i => { while (one[i] != i) i = one[i] = one[one[i]]; return i; }; foreach (var t in tri) { int a = top0(t[0]); one[top0(t[1])] = a; one[top0(t[2])] = top0(t[0]); }
                var known = new int[N]; for (int i = 0; i < N; i++) if (good[i]) known[top0(i)]++; int can = tri.Count(t => t.All(v => good[v]) || known[top0(t[0])] >= 3); if (can < T && can <= (m.Intact ? m.IndexCount / 3 : 0)) return;
            }
            // the numbers must be right: most edges of the certain triangles are short and shared
            var longest = tri.Where(t => t.All(v => good[v])).Select(t => Math.Max((P[t[0]] - P[t[1]]).Len, Math.Max((P[t[1]] - P[t[2]]).Len, (P[t[2]] - P[t[0]]).Len))).OrderBy(z => z).ToArray(); double reach = longest[(int)(0.98 * (longest.Length - 1))];
            // open edges: used by one triangle; with the way round
            var use = new Dictionary<long, int>(); foreach (var t in tri) for (int k = 0; k < 3; k++) { long e = Way2(t[k], t[(k + 1) % 3]); int c; use.TryGetValue(e, out c); use[e] = c + 1; }
            var next = new Dictionary<int, List<int>>(); Action<Dictionary<int, List<int>>, int, int> link = (g, a, b) => { List<int> l; if (!g.TryGetValue(a, out l)) g[a] = l = new List<int>(2); if (!l.Contains(b)) l.Add(b); }; foreach (var e in use.Keys) { int a = (int)(e >> 32), b = (int)(uint)e; if (a == b || use.ContainsKey(Way2(b, a))) continue; link(next, a, b); link(next, b, a); }
            double tol = 0.0004 * big; int seam = 0, half = 0;
            // the edges of the parts beside it
            var P2 = new List<Knit.V3>(); var D2 = new List<Knit.V3>(); var next2 = new Dictionary<int, List<int>>(); var grid = new Dictionary<long, List<int>>(); double cell = 4 * tol; Func<Knit.V3, int> find = p => { for (int q = 0; q < 8; q++) { List<int> l; if (grid.TryGetValue(Cell(new Knit.V3(p.X + ((q & 1) == 0 ? -tol : tol), p.Y + ((q & 2) == 0 ? -tol : tol), p.Z + ((q & 4) == 0 ? -tol : tol)), cell), out l)) foreach (int e in l) if ((P2[e] - p).Len < tol) return e; } return -1; };
            Func<Knit.V3, int> put = p => { int e = find(p); if (e >= 0) return e; long c = Cell(p, cell); List<int> l; if (!grid.TryGetValue(c, out l)) grid[c] = l = new List<int>(2); l.Add(P2.Count); P2.Add(p); return P2.Count - 1; };
            float[] b0 = raw.Sphere; foreach (var o in self.Meshes.Where(z => z != null && z != raw && z.Intact && z.PosAt >= 0 && z.BoneAt < 0 && z.Sphere != null && z.IndexCount < 60000 && Gap(z.Sphere[0] - b0[0], z.Sphere[1] - b0[1], z.Sphere[2] - b0[2]) < z.Sphere[3] + b0[3] && z.Sphere[3] < 3 * b0[3]).Distinct())
            {
                var s = CertainOf(self, o); var id = new Dictionary<int, int>(); foreach (var t in s.T) foreach (int v in t) if (!id.ContainsKey(v)) id[v] = put(s.P[v]); var u2 = new HashSet<long>(); foreach (var t in s.T) for (int k = 0; k < 3; k++) u2.Add(Way2(id[t[k]], id[t[(k + 1) % 3]])); foreach (long e in u2) { int a = (int)(e >> 32), b = (int)(uint)e; if (a != b && !u2.Contains(Way2(b, a))) { link(next2, a, b); link(next2, b, a); } }
            }

            // polygons of the makers: two triangles that follow each other are one with four corners
            var poly = new List<int[]>(); for (int t = 0; t < T; t++) { if (t + 1 < T) { var a = tri[t]; var b = tri[t + 1]; int hit = 0; for (int k = 0; k < 3 && hit == 0; k++) for (int j = 0; j < 3; j++) if (a[k] == b[(j + 1) % 3] && a[(k + 1) % 3] == b[j]) { poly.Add(new[] { a[k], b[(j + 2) % 3], a[(k + 1) % 3], a[(k + 2) % 3] }); hit = 1; break; } if (hit == 1) { t++; continue; } } poly.Add(tri[t]); }
            var at = new Dictionary<long, KeyValuePair<int, int>>(); for (int i = 0; i < poly.Count; i++) for (int k = 0; k < poly[i].Length; k++) at[Way2(poly[i][k], poly[i][(k + 1) % poly[i].Length])] = new KeyValuePair<int, int>(i, k);
            List<List<int>> groups = null; double mid = Middle(P, good, b0[0], big); int[] twin = null; bool uv = raw.UvAt >= 0; var uvGood = Enumerable.Range(0, N).Select(i => uv && good[i] && from[i] >= 0).ToArray(); var weld = Enumerable.Range(0, N).ToArray(); 
            int twinAt = -1; bool rings = false; for (int turn = 0; turn < 10; turn++)
            {
                int before = seam + half; foreach (var kv in next) if (good[kv.Key]) foreach (int z in kv.Value) if (z > kv.Key && good[z]) { int a = put(P[kv.Key]), b = put(P[z]); if (a != b) { link(next2, a, b); link(next2, b, a); } }
                // along the seam with the part beside it
                foreach (int u in next.Keys.Where(z => good[z] && next[z].Any(y => !good[y])).ToList()) foreach (int first in next[u].Where(z => !good[z]).ToList())
                    {
                        if (good[first]) continue; int A = find(P[u]); if (A < 0 || !next2.ContainsKey(A)) continue; var chain = new List<int> { first }; int was = u, now = first; int last = -1; bool toMiddle = false; while (chain.Count < 300)
                        {
                            if (!double.IsNaN(mid) && chain.Count > 1 && Math.Abs(P[u].X - mid) > tol && next[now].Any(z => z != was && good[z] && Math.Abs(P[z].X - mid) < tol) && next[now].Any(z => z != was && good[z] && (find(P[z]) < 0 || !next2.ContainsKey(find(P[z])) || next2[find(P[z])].All(q => Math.Abs(P2[q].X - mid) < tol)))) { toMiddle = true; break; }
                            var n1 = next[now].Where(z => z != was).ToList(); if (n1.Count != 1) { last = -2; break; } was = now; now = n1[0]; if (good[now]) { last = now; break; } if (chain.Contains(now)) { last = -2; break; } chain.Add(now);
                        }
                        if (last == -2 || last == -1 && !toMiddle || last == u && !rings) continue; int goal = last >= 0 ? find(P[last]) : -1; if (last >= 0 && goal < 0) continue; var back = next[u].Where(z => good[z]).Select(z => P[u] - P[z]).Where(z => z.Len > 1e-9).ToList();
                        int steps = chain.Count, budget = 40000; double bestLen = 1e9; List<int> bestWay = null; var path = new List<int>(); var on = new HashSet<int> { A }; Action<int, Knit.V3, double> go = null; go = (c, dir, len) =>
                        {
                            if (--budget < 0) return; if (path.Count == steps) { double l = len; if (toMiddle ? Math.Abs(P2[c].X - mid) > tol : !next2[c].Contains(goal)) return; if (!toMiddle) l += (P2[goal] - P2[c]).Len; if (l < bestLen) { bestLen = l; bestWay = path.ToList(); } return; }
                            var opts = next2[c].Where(z => !on.Contains(z) && z != goal && next2.ContainsKey(z)).Select(z => { var d = P2[z] - P2[c]; double q = d.Len < 1e-9 || dir.Len < 1e-9 ? 0 : (d.X * dir.X + d.Y * dir.Y + d.Z * dir.Z) / d.Len / dir.Len; return new KeyValuePair<int, double>(z, q); }).Where(z => z.Value > -0.9).OrderByDescending(z => z.Value).ToList();
                            foreach (var o in opts) { var d = P2[o.Key] - P2[c]; on.Add(o.Key); path.Add(o.Key); go(o.Key, d, len + d.Len * (1.3 - 0.3 * o.Value)); path.RemoveAt(path.Count - 1); on.Remove(o.Key); }
                        };
                        go(A, back.Count > 0 ? back[0] : new Knit.V3(0, 0, 0), 0); if (bestWay == null && rings && last >= 0 && goal != A)
                        {   // the edge beside it has other points: the lost ones are spread along the shortest way there
                            var far = new Dictionary<int, double> { { A, 0 } }; var prev = new Dictionary<int, int>(); var fixedOnes = new HashSet<int>(); while (true) { int c = -1; foreach (var kv in far) if (!fixedOnes.Contains(kv.Key) && (c < 0 || kv.Value < far[c])) c = kv.Key; if (c < 0 || c == goal || fixedOnes.Count > 300) break; fixedOnes.Add(c); foreach (int y in next2[c]) { double d = far[c] + (P2[y] - P2[c]).Len, o; if (next2.ContainsKey(y) && (!far.TryGetValue(y, out o) || d < o)) { far[y] = d; prev[y] = c; } } }
                            double whole; if (!far.TryGetValue(goal, out whole) || !prev.ContainsKey(goal) || whole > 1.5 * (P2[goal] - P2[A]).Len || whole < 1e-6) continue; var line = new List<int> { goal }; while (line[0] != A && line.Count < 400) line.Insert(0, prev[line[0]]); if (line.Count < 3) continue; for (int i = 0; i < steps; i++) { double want = whole * (i + 1) / (steps + 1); int q = 1; while (q < line.Count - 1 && far[line[q]] < want) q++; double l0 = far[line[q - 1]], l1 = far[line[q]], f0 = l1 - l0 < 1e-9 ? 0 : (want - l0) / (l1 - l0); P[chain[i]] = P2[line[q - 1]] + (P2[line[q]] - P2[line[q - 1]]).By(f0); good[chain[i]] = true; seam++; } if (Cover.Log != null) Cover.Log("weave " + Bare(m) + ": " + steps + " edge points between " + u + " and " + last + " spread along the edge beside it"); continue;
                        }
                        if (bestWay == null) continue; if (Cover.Log != null) Cover.Log("weave " + Bare(m) + ": " + steps + " edge points after " + u + " to " + (toMiddle ? "the middle" : last.ToString()) + " found on the edge beside it"); for (int i = 0; i < steps; i++) { P[chain[i]] = P2[bestWay[i]]; good[chain[i]] = true; seam++; }
                    } // the other half: polygon for polygon from those that lie on each other
                if (!double.IsNaN(mid) && (twin == null || seam + half != twinAt && (N < 5000 || rings)))
                {
                    var spot = new Dictionary<long, List<int>>(); double e = 0.003 * big; for (int i = 0; i < N; i++) if (good[i]) { long c = Cell(P[i], 2 * e); List<int> l; if (!spot.TryGetValue(c, out l)) spot[c] = l = new List<int>(2); l.Add(i); }
                    Func<int, List<int>> over = i => { var p = new Knit.V3(2 * mid - P[i].X, P[i].Y, P[i].Z); var r = new List<int>(); var done = new HashSet<long>(); for (int q = 0; q < 8; q++) { long c = Cell(new Knit.V3(p.X + ((q & 1) == 0 ? -e : e), p.Y + ((q & 2) == 0 ? -e : e), p.Z + ((q & 4) == 0 ? -e : e)), 2 * e); List<int> l; if (done.Add(c) && spot.TryGetValue(c, out l)) foreach (int j in l) if ((P[j] - p).Len < e) r.Add(j); } return r; };
                    twin = Enumerable.Repeat(-1, N).ToArray(); var queue = new Queue<int[]>(); var did = new HashSet<int>(); Func<int, int, int, int, bool> lay = (p1, k1, p2, k2) => { var a = poly[p1]; var b = poly[p2]; int n = a.Length; if (b.Length != n) return false; for (int k = 0; k < n; k++) { int x = a[(k1 + k) % n], y = b[((k2 - k) % n + n) % n]; if (twin[x] >= 0 ? twin[x] != y : false) return false; if (good[x] && good[y] && (new Knit.V3(2 * mid - P[x].X, P[x].Y, P[x].Z) - P[y]).Len > 4 * e) return false; } for (int k = 0; k < n; k++) twin[a[(k1 + k) % n]] = b[((k2 - k) % n + n) % n]; return true; };
                    for (int i = 0; i < poly.Count; i++) { var a = poly[i]; if (did.Contains(i) || !a.All(v => good[v])) continue; var o0 = over(a[0]); var o1 = over(a[1]); int f1 = -1, f2 = -1; foreach (int x in o0) foreach (int y in o1) { KeyValuePair<int, int> h; if (f1 < 0 && at.TryGetValue(Way2(y, x), out h) && poly[h.Key].Length == a.Length && poly[h.Key].All(v => good[v])) { bool ok = true; for (int k = 0; k < a.Length && ok; k++) { int z = poly[h.Key][((h.Value + 1 - k) % a.Length + a.Length) % a.Length]; ok = (new Knit.V3(2 * mid - P[a[k]].X, P[a[k]].Y, P[a[k]].Z) - P[z]).Len < e; } if (ok) { f1 = h.Key; f2 = h.Value + 1; } } } if (f1 < 0 || !lay(i, 0, f1, f2 % a.Length)) continue; did.Add(i); queue.Enqueue(new[] { i, 0, f1, f2 % a.Length });
                        while (queue.Count > 0) { var q = queue.Dequeue(); var a1 = poly[q[0]]; int n = a1.Length; for (int k = 0; k < n; k++) { int x = a1[k], y = a1[(k + 1) % n]; KeyValuePair<int, int> h1, h2; if (!at.TryGetValue(Way2(y, x), out h1) || did.Contains(h1.Key) || twin[x] < 0 || twin[y] < 0 || !at.TryGetValue(Way2(twin[x], twin[y]), out h2)) continue; int kk = (h2.Value + 1) % poly[h2.Key].Length; if (lay(h1.Key, h1.Value, h2.Key, kk)) { did.Add(h1.Key); queue.Enqueue(new[] { h1.Key, h1.Value, h2.Key, kk }); } } } }
 // halves that are apart: two points that lie on each other are a start when all the rest agrees
                    for (int i = 0; i < poly.Count; i++)
                    {
                        if (did.Contains(i)) continue; var a = poly[i]; int n0 = a.Length; for (int k0a = 0; k0a < n0 && !did.Contains(i); k0a++)
                        {
                            int x0 = a[k0a], y0 = a[(k0a + 1) % n0]; if (!good[x0] || !good[y0] || twin[x0] >= 0 && twin[y0] >= 0) continue; foreach (int x in over(x0)) foreach (int y in over(y0))
                                {
                                    KeyValuePair<int, int> h; if (did.Contains(i) || x == y || !at.TryGetValue(Way2(y, x), out h) || poly[h.Key].Length != n0 || h.Key == i) continue; var tw = new Dictionary<int, int>(); var seenP = new HashSet<int> { i }; var qu = new Queue<int[]>(); int agree = 0; bool clash = false;
                                    Func<int, int, int, int, bool> lay1 = (p1, k1, p2, k2) => { var a1 = poly[p1]; var b1 = poly[p2]; int n = a1.Length; if (b1.Length != n) return false; for (int k = 0; k < n; k++) { int u = a1[(k1 + k) % n], v = b1[((k2 - k) % n + n) % n], o; if (tw.TryGetValue(u, out o)) { if (o != v) { clash = true; return false; } continue; } if (good[u] && good[v]) { if ((new Knit.V3(2 * mid - P[u].X, P[u].Y, P[u].Z) - P[v]).Len > 2 * e) { clash = true; return false; } agree++; } tw[u] = v; } return true; };
                                    int kh = (h.Value + 1) % n0; if (!lay1(i, k0a, h.Key, kh)) continue; qu.Enqueue(new[] { i, k0a, h.Key, kh }); while (qu.Count > 0 && !clash) { var q = qu.Dequeue(); var a1 = poly[q[0]]; for (int k = 0; k < a1.Length && !clash; k++) { int u = a1[k], v = a1[(k + 1) % a1.Length]; KeyValuePair<int, int> h1, h2; if (!at.TryGetValue(Way2(v, u), out h1) || seenP.Contains(h1.Key) || !at.TryGetValue(Way2(tw[u], tw[v]), out h2)) continue; int kk = (h2.Value + 1) % poly[h2.Key].Length; if (lay1(h1.Key, h1.Value, h2.Key, kk)) { seenP.Add(h1.Key); qu.Enqueue(new[] { h1.Key, h1.Value, h2.Key, kk }); } } }
                                    if (clash || agree < 3 || tw.Count < 6) continue; foreach (var kv in tw) { if (twin[kv.Key] < 0) twin[kv.Key] = kv.Value; if (twin[kv.Value] < 0) twin[kv.Value] = kv.Key; } foreach (int p in seenP) did.Add(p); if (Cover.Log != null) Cover.Log("weave " + Bare(m) + ": two halves go together, " + tw.Count + " points, " + agree + " of them known on both sides");
                                }
                        }
                    }
 // halves that hang together in just the same way, whatever is known of their places: only one way of laying them on each other fits everywhere
                    if (turn == 0) { groups = new List<List<int>>(); var gone = new HashSet<int>(); for (int i = 0; i < poly.Count; i++) { if (!gone.Add(i)) continue; var g = new List<int> { i }; for (int c = 0; c < g.Count; c++) { var a = poly[g[c]]; for (int k = 0; k < a.Length; k++) { KeyValuePair<int, int> h; if (at.TryGetValue(Way2(a[(k + 1) % a.Length], a[k]), out h) && gone.Add(h.Key)) g.Add(h.Key); } } groups.Add(g); } }
                    foreach (var g in groups) if (g.Count >= 6 && g.Count < 1500 && g.All(p => poly[p].All(v => twin[v] < 0))) foreach (var g2 in groups)
                            {
                                if (g2 == g || g2.Count != g.Count || !g2.All(p => poly[p].All(v => twin[v] < 0)) || !g.All(p => poly[p].All(v => twin[v] < 0))) continue; Dictionary<int, int> only = null; int ways = 0, sureBoth = 0; int i = g[0], n0 = poly[i].Length; foreach (int hk in g2) for (int kh = 0; kh < poly[hk].Length && ways < 2; kh++)
                                    {
                                        if (poly[hk].Length != n0) continue; var tw = new Dictionary<int, int>(); var seenP = new HashSet<int> { i }; var qu = new Queue<int[]>(); int agree = 0; bool clash = false;
                                        Func<int, int, int, int, bool> lay1 = (p1, k1, p2, k2) => { var a1 = poly[p1]; var b1 = poly[p2]; int n = a1.Length; if (b1.Length != n) { clash = true; return false; } for (int k = 0; k < n; k++) { int u = a1[(k1 + k) % n], v = b1[((k2 - k) % n + n) % n], o; if (tw.TryGetValue(u, out o)) { if (o != v) { clash = true; return false; } continue; } if (good[u] && good[v]) { if ((new Knit.V3(2 * mid - P[u].X, P[u].Y, P[u].Z) - P[v]).Len > 4 * e) { clash = true; return false; } agree++; } tw[u] = v; } return true; };
                                        if (!lay1(i, 0, hk, kh)) continue; qu.Enqueue(new[] { i, 0, hk, kh }); while (qu.Count > 0 && !clash) { var q = qu.Dequeue(); var a1 = poly[q[0]]; for (int k = 0; k < a1.Length && !clash; k++) { int u = a1[k], v = a1[(k + 1) % a1.Length]; KeyValuePair<int, int> h1, h2; bool one = at.TryGetValue(Way2(v, u), out h1), two = at.TryGetValue(Way2(tw[u], tw[v]), out h2); if (one != two) { clash = true; break; } if (!one || seenP.Contains(h1.Key)) continue; int kk = (h2.Value + 1) % poly[h2.Key].Length; if (lay1(h1.Key, h1.Value, h2.Key, kk)) { seenP.Add(h1.Key); qu.Enqueue(new[] { h1.Key, h1.Value, h2.Key, kk }); } } }
                                        if (clash || seenP.Count != g.Count) continue; ways++; only = tw; sureBoth = agree;
                                    }
                                if (Cover.Log != null && ways > 0) Cover.Log("weave " + Bare(m) + ": two halves of " + g.Count + " fit in " + ways + " way, " + sureBoth + " points known on both"); if (ways != 1) continue; foreach (var kv in only) { twin[kv.Key] = kv.Value; twin[kv.Value] = kv.Key; }
                            }
                    twinAt = seam + half;
                }
                if (twin != null) for (int i = 0; i < N; i++) if (!good[i] && twin[i] >= 0 && good[twin[i]]) { P[i] = new Knit.V3(2 * mid - P[twin[i]].X, P[twin[i]].Y, P[twin[i]].Z); good[i] = true; half++; }
                // runs whose numbers were not sure: they go where their points already are known
                foreach (var l in loose.ToList())
                {
                    int n = l.From.Length, best = -1, most = 0, second = 0; for (int s = 0; s + n <= N; s++) { int hit = 0, miss = 0; for (int i = 0; i < n; i++) if (good[s + i]) { if ((P[s + i] - l.P[i]).Len < 0.002 * big) hit++; else miss++; } if (miss > 0.2 * hit) continue; if (hit > most) { second = most; most = hit; best = s; } else second = Math.Max(second, hit); } if (most < 3 || second >= most) continue;
                    if (Cover.Log != null) Cover.Log("weave " + Bare(m) + ": loose run of " + n + " goes to " + best + " by " + most + " known points"); loose.Remove(l); for (int i = 0; i < n; i++) { int v = best + i; P[v] = l.P[i]; D[v] = l.D[i]; U[v] = l.U[i]; W[v] = l.W[i]; from[v] = l.From[i]; good[v] = had[v] = true; uvGood[v] = uv && from[v] >= 0; } before = -1;
                }
                if (seam + half == before && turn > 0) { if (rings) break; rings = true; }
            }
 // points of an inner seam are there twice, both sides lost: they go together
            for (int i = 0; i < N; i++) if (!good[i]) weld[i] = i; var place = new Dictionary<long, List<int>>(); foreach (int i in next.Keys) if (good[i]) { long c = Cell(P[i], 1e-5); List<int> l; if (!place.TryGetValue(c, out l)) place[c] = l = new List<int>(2); l.Add(i); }
            foreach (var l in place.Values) for (int a = 0; a < l.Count; a++) for (int b = 0; b < l.Count; b++) if (a != b) foreach (int a1 in next[l[a]].Where(z => !good[z])) foreach (int b1 in next[l[b]].Where(z => !good[z] && z != a1))
                            {
                                int pa = l[a], pb = l[b], na = a1, nb = b1; var walk = new List<KeyValuePair<int, int>>(); bool closed = false; for (int step = 0; step < 200 && na != nb; step++) { if (good[na] || good[nb]) { closed = good[na] && good[nb] && (P[na] - P[nb]).Len < tol; break; } walk.Add(new KeyValuePair<int, int>(na, nb)); var n1 = next[na].Where(z => z != pa).ToList(); var n2 = next[nb].Where(z => z != pb).ToList(); if (n1.Count != 1 || n2.Count != 1) break; pa = na; pb = nb; na = n1[0]; nb = n2[0]; }
                                if (closed) foreach (var w in walk) { int x = w.Key, y = w.Value; while (weld[x] != x) x = weld[x]; while (weld[y] != y) y = weld[y]; if (x != y) weld[Math.Max(x, y)] = Math.Min(x, y); }
                            }
            Func<int, int> root = i => { while (weld[i] != i) i = weld[i]; return i; }; int soft = good.Count(z => !z); if (soft > 900 || smallOnes && complete && soft > 0) return;
            if (Environment.GetEnvironmentVariable("WEAVEMAP") != null && Cover.Log != null) { var left = new HashSet<int>(next.Keys); while (left.Count > 0) { int s0 = left.First(), c = s0; string line = ""; int n = 0; while (true) { left.Remove(c); n++; line += " " + c + (good[c] ? find(P[c]) >= 0 && next2.ContainsKey(find(P[c])) ? "K" : "k" : ""); var go = next[c].Where(z => left.Contains(z)).ToList(); if (go.Count == 0) break; c = go[0]; } Cover.Log("edge " + n + ":" + line); } foreach (int u in next.Keys.Where(z => good[z] && next[z].Any(y => !good[y]))) { int A = find(P[u]); string line = "from " + u + " at " + P[u].X.ToString("0.000") + " " + P[u].Y.ToString("0.000") + " " + P[u].Z.ToString("0.000") + ": "; if (A >= 0 && next2.ContainsKey(A)) { var dist = new Dictionary<int, int> { { A, 0 } }; var qq = new Queue<int>(); qq.Enqueue(A); while (qq.Count > 0) { int c = qq.Dequeue(); foreach (int y in next2[c]) if (!dist.ContainsKey(y)) { dist[y] = dist[c] + 1; qq.Enqueue(y); } } line += "loop there " + dist.Count + " branches " + string.Join(",", dist.Keys.Where(z => next2[z].Count != 2).Select(z => dist[z] + "/" + next2[z].Count).Take(12)) + "; to "; foreach (int w in next.Keys.Where(z => good[z] && z != u && next[z].Any(y => !good[y]))) { int B = find(P[w]); int d0; line += w + "=" + (B >= 0 && dist.TryGetValue(B, out d0) ? d0.ToString() : "-") + " "; } } Cover.Log(line); } }
            if (Environment.GetEnvironmentVariable("WEAVEMAP") != null && Cover.Log != null) foreach (int i in Enumerable.Range(0, N).Where(i => !had[i])) Cover.Log("pt " + i + " " + P[i].X.ToString("0.000") + " " + P[i].Y.ToString("0.000") + " " + P[i].Z.ToString("0.000") + " twin " + (twin == null ? -1 : twin[i]));
            // where nothing knows a point it lies smoothly between the others
            var ringed = new Dictionary<int, HashSet<int>>(); var same = new Dictionary<long, int>(); var node = new int[N]; for (int i = 0; i < N; i++) { if (!good[i]) { node[i] = root(i); continue; } long c = Cell(P[i], 1e-5); int f; if (!same.TryGetValue(c, out f)) same[c] = f = i; node[i] = f; }
            foreach (var p in poly) for (int k = 0; k < p.Length; k++) { int a = node[p[k]], b = node[p[(k + 1) % p.Length]]; if (a == b) continue; HashSet<int> l; if (!ringed.TryGetValue(a, out l)) ringed[a] = l = new HashSet<int>(); l.Add(b); if (!ringed.TryGetValue(b, out l)) ringed[b] = l = new HashSet<int>(); l.Add(a); }
            // pieces of which nothing at all is known stay out
            var dead = new HashSet<int>(); { var gone = new HashSet<int>(); foreach (int i0 in ringed.Keys) { if (!gone.Add(i0)) continue; var g = new List<int> { i0 }; for (int c = 0; c < g.Count; c++) foreach (int y in ringed[g[c]]) if (gone.Add(y)) g.Add(y); if (g.Count(z => good[z]) < 3) foreach (int z in g) if (!good[z]) dead.Add(z); } }
            for (int i = 0; i < N; i++) if (!good[i] && dead.Contains(node[i])) P[i] = P[Array.IndexOf(good, true)]; var kept = tri.Where(t => !t.Any(v => !good[v] && dead.Contains(node[v]))).ToArray(); int put1 = kept.Length; if (Cover.Log != null && put1 < T) Cover.Log("weave " + Bare(m) + ": nothing known of " + (T - put1) + " of " + T + " triangles, " + soft + " points open"); if (put1 < T && !(Bare(m).Contains("wiper") && put1 >= 0.8 * T && (m.Intact ? m.IndexCount / 3 : 0) < 0.8 * T)) return; foreach (int z in dead) ringed.Remove(z); foreach (var l in ringed.Values) l.ExceptWith(dead);
            if (soft > 0) { var S = Smooth(ringed, i => good[i], i => new[] { P[i].X, P[i].Y, P[i].Z }, 3, node.Where((z, i) => !good[i] && !dead.Contains(z)).Distinct().ToList()); if (S == null) return; Calm(ringed, good, P, S); for (int i = 0; i < N; i++) if (!good[i] && !dead.Contains(node[i])) { double[] v; if (!S.TryGetValue(node[i], out v)) return; P[i] = new Knit.V3(v[0], v[1], v[2]); } }
            if (Environment.GetEnvironmentVariable("WEAVEODD") != null && Cover.Log != null) for (int i = 0; i < N; i++) if (!had[i] && ringed.ContainsKey(node[i])) { var rg = ringed[node[i]].ToList(); double near = rg.Min(z => (P[z] - P[i]).Len), wide = 0; foreach (int a in rg) foreach (int c in rg) wide = Math.Max(wide, (P[a] - P[c]).Len); if (near > 0.15 && near > 1.2 * wide || near > 0.6) Cover.Log("weave odd " + Bare(m) + " point " + i + " at " + P[i].X.ToString("0.00") + " " + P[i].Y.ToString("0.00") + " " + P[i].Z.ToString("0.00") + " near " + near.ToString("0.00") + " wide " + wide.ToString("0.00") + " " + (!good[i] ? "smooth" : twin != null && twin[i] >= 0 ? "half" : "seam")); }
            double worst = kept.Where(t => !t.All(v => had[v])).Select(t => Math.Max((P[t[0]] - P[t[1]]).Len, Math.Max((P[t[1]] - P[t[2]]).Len, (P[t[2]] - P[t[0]]).Len))).DefaultIfEmpty(0).Max(); if (Cover.Log != null) Cover.Log("weave " + Bare(m) + ": " + lost + " of " + N + " points lost, " + sure + " of " + T + " triangles certain; " + seam + " points from the seam, " + half + " from the other half (middle " + mid.ToString("0.000") + "), " + soft + " between; longest edge " + worst.ToString("0.000") + " usual " + reach.ToString("0.000") + ", now " + (m.Intact ? m.IndexCount / 3 : 0));
            if (worst > 2.5 * reach && worst > 0.25 * big || T - sure < 0.06 * T && worst > 1.25 * longest[longest.Length - 1]) return; if (soft > 0.66 * N && soft - Enumerable.Range(0, N).Count(i => !good[i] && dead.Contains(node[i])) > 0.66 * N) return;
 // directions from the surface
            var sum = new Knit.V3[N]; foreach (var t in tri) { var f = Turn(P[t[1]] - P[t[0]], P[t[2]] - P[t[0]]); foreach (int v in t) sum[v] = sum[v] + f; } double way = 0; foreach (var t in tri) if (t.All(v => had[v])) { var f = Turn(P[t[1]] - P[t[0]], P[t[2]] - P[t[0]]); foreach (int v in t) way += Math.Sign(f.X * D[v].X + f.Y * D[v].Y + f.Z * D[v].Z); }
            var atPlace = new Dictionary<int, List<int>>(); for (int i = 0; i < N; i++) { List<int> l; if (!atPlace.TryGetValue(node[i], out l)) atPlace[node[i]] = l = new List<int>(2); l.Add(i); } var dirs = (Knit.V3[])D.Clone(); for (int i = 0; i < N && raw.NormalAt >= 0; i++) { if (had[i]) continue; if (twin != null && twin[i] >= 0 && had[twin[i]]) { var d = D[twin[i]]; dirs[i] = new Knit.V3(-d.X, d.Y, d.Z); continue; } var a = sum[i]; if (a.Len < 1e-14) { dirs[i] = new Knit.V3(0, 1, 0); continue; } var r = a; foreach (int j in atPlace[node[i]]) if (j != i && sum[j].Len > 1e-14 && (sum[j].X * a.X + sum[j].Y * a.Y + sum[j].Z * a.Z) / sum[j].Len / a.Len > 0.5) r = r + sum[j]; dirs[i] = r.By((way < 0 ? -1 : 1) / r.Len); }
            // places on the picture: like on the other half when that is a plain rule, else smoothly between
            var u1 = new double[N][]; for (int i = 0; i < N; i++) u1[i] = uvGood[i] ? new[] { U[i], W[i] } : null; if (uv)
            {
                if (twin != null) { var pairs = Enumerable.Range(0, N).Where(i => uvGood[i] && twin[i] >= 0 && uvGood[twin[i]] && twin[i] != i).ToList(); foreach (int flip in new[] { -1, 1 }) { if (pairs.Count < 6) break; var off = pairs.Select(i => U[i] - flip * U[twin[i]]).OrderBy(z => z).ToArray(); var ofw = pairs.Select(i => W[i] - W[twin[i]]).OrderBy(z => z).ToArray(); double c = off[off.Length / 2], cw = ofw[ofw.Length / 2]; if (pairs.Count(i => Math.Abs(U[i] - flip * U[twin[i]] - c) < 0.01 && Math.Abs(W[i] - W[twin[i]] - cw) < 0.01) < 0.85 * pairs.Count) continue; for (int i = 0; i < N; i++) if (u1[i] == null && twin[i] >= 0 && uvGood[twin[i]]) u1[i] = new[] { flip * U[twin[i]] + c, W[twin[i]] + cw }; break; } }
                var ring = new Dictionary<int, HashSet<int>>(); foreach (var p in poly) for (int k = 0; k < p.Length; k++) { int a = p[k], b = p[(k + 1) % p.Length]; HashSet<int> l; if (!ring.TryGetValue(a, out l)) ring[a] = l = new HashSet<int>(); l.Add(b); if (!ring.TryGetValue(b, out l)) ring[b] = l = new HashSet<int>(); l.Add(a); }
                var open = Enumerable.Range(0, N).Where(i => u1[i] == null && ring.ContainsKey(i)).ToList(); if (open.Count > 0) { var S = Smooth(ring, i => u1[i] != null, i => u1[i], 2, open); if (S != null) foreach (var kv in S) u1[kv.Key] = kv.Value; }
            }
            var keep = Enumerable.Range(0, N).Where(i => had[i] && from[i] >= 0).ToList(); if (keep.Count == 0) return; int st = raw.Stride; byte* V = self.VertexData(raw); long vb = (long)N * st; var buf = new NativeBuffer(vb + 12L * T); { uint* w0 = (uint*)(buf.Ptr + vb); for (int i = 0; i < 3 * put1; i++) w0[i] = (uint)kept[i / 3][i % 3]; }
            for (int i = 0; i < N; i++) { if (had[i] && from[i] >= 0) { NativeBuffer.Copy(V + (long)from[i] * st, buf.Ptr + (long)i * st, st); continue; } int like = keep[0]; double top = 1e9; foreach (int q in keep) { double z = (P[q] - P[i]).Len; if (z < top) { top = z; like = q; } } byte* to = buf.Ptr + (long)i * st; NativeBuffer.Copy(V + (long)from[like] * st, to, st); float* f = (float*)(to + raw.PosAt); f[0] = (float)P[i].X; f[1] = (float)P[i].Y; f[2] = (float)P[i].Z; if (raw.NormalAt >= 0) { f = (float*)(to + raw.NormalAt); f[0] = (float)dirs[i].X; f[1] = (float)dirs[i].Y; f[2] = (float)dirs[i].Z; } if (uv && u1[i] != null) { if (raw.UvHalf) { ushort* h = (ushort*)(to + raw.UvAt); h[0] = ToHalf((float)u1[i][0]); h[1] = ToHalf((float)(1 - u1[i][1])); } else { f = (float*)(to + raw.UvAt); f[0] = (float)u1[i][0]; f[1] = (float)(1 - u1[i][1]); } } }
            if (m.Own != null) m.Own.Dispose(); m.Own = buf; m.Stride = st; m.PosAt = raw.PosAt; m.NormalAt = raw.NormalAt; m.UvAt = raw.UvAt; m.UvHalf = raw.UvHalf; m.VertexCount = N; m.IndexCount = 3 * put1; m.LostSet = null; m.Shaky = null; m.Rebuilt = null; m.Harm = null; m.Intact = true; m.Problem = null; m.Guessed = 0; m.Stored = T; m.LostTriangles = T - put1; m.Whole = m.Exact = true; extra.Remove(m); copied.Add(m);
            m.Note = lost + " points lost, all triangles kept: " + seam + " points from the part beside it, " + half + " from the other half, " + soft + " set smoothly between the others";
        }

        /// <summary>A point beside a gap can be half overwritten: it is there, but far away from everything it hangs together with.</summary>
        static void Doubtful(int[][] tri, Knit.V3[] P, bool[] good, float[] ball, string name)
        {
            if (ball == null) return; int N = P.Length; var near = new bool[N]; for (int i = 0; i < N; i++) if (good[i]) for (int d = -3; d <= 3; d++) if (i + d >= 0 && i + d < N && !good[i + d]) near[i] = true; var spot = new Dictionary<long, int>(); var id = new int[N]; for (int i = 0; i < N; i++) { id[i] = i; if (!good[i]) continue; long c = Cell(P[i], 1e-4); int f; if (spot.TryGetValue(c, out f)) id[i] = f; else spot[c] = i; }
            var need = new HashSet<int>(); for (int i = 0; i < N; i++) if (near[i]) need.Add(id[i]); var full = new Dictionary<int, HashSet<int>>(); foreach (var t in tri) foreach (int v in t) if (need.Contains(id[v])) { HashSet<int> l; if (!full.TryGetValue(id[v], out l)) full[id[v]] = l = new HashSet<int>(); foreach (int w in t) if (id[w] != id[v] && good[w]) l.Add(id[w]); }
            var ring = new Dictionary<int, HashSet<int>>(); for (int i = 0; i < N; i++) if (near[i] && full.ContainsKey(id[i])) ring[i] = full[id[i]];
            foreach (var kv in ring) { if (kv.Value.Count < 2) continue; var r = kv.Value.ToList(); double least = r.Min(z => (P[z] - P[kv.Key]).Len), wide = 0; foreach (int a in r) foreach (int b in r) wide = Math.Max(wide, (P[a] - P[b]).Len); if (least < 0.12 * ball[3] || least < 1.2 * wide) continue; good[kv.Key] = false; if (Cover.Log != null) Cover.Log("weave " + name + ": point " + kv.Key + " beside a gap is " + least.ToString("0.00") + " away from its neighbours, not trusted"); }
        }

        /// <summary>One coordinate of a few points overwritten with one and the same far value: each hangs together only with points that lie close to each other, and is right in the two other directions. The wrong coordinate is taken from those neighbours.</summary>
        void Astray(Mesh m)
        {
            byte* V = VertexData(m); uint* I = IndexData(m); if (V == null || I == null) return; int T = m.IndexCount / 3; Func<uint, int, float> at = (v, k) => ((float*)(V + (long)v * m.Stride + m.PosAt))[k];
            bool pit = Path.ToLowerInvariant().Contains("cockpit"); float least = pit ? 0.12f : 0.25f; var far = new HashSet<uint>(); for (int t = 0; t < T; t++) for (int k = 0; k < 3; k++) { uint p = I[3 * t + k], a = I[3 * t + (k + 1) % 3], b = I[3 * t + (k + 2) % 3]; double la = Gap(at(p, 0) - at(a, 0), at(p, 1) - at(a, 1), at(p, 2) - at(a, 2)), lb = Gap(at(p, 0) - at(b, 0), at(p, 1) - at(b, 1), at(p, 2) - at(b, 2)), w = Gap(at(a, 0) - at(b, 0), at(a, 1) - at(b, 1), at(a, 2) - at(b, 2)); if (Math.Min(la, lb) > least && w < 0.15 * Math.Min(la, lb)) far.Add(p); }
            if (far.Count < 2) return; // points at the same place count as one: the end of a plain long tube has its neighbours beside it, a stray point has none
            Func<uint, long> cell = v => Cell(new Knit.V3(at(v, 0), at(v, 1), at(v, 2)), 1e-4); var sides = new Dictionary<long, HashSet<uint>>(); var times = new Dictionary<long, int>(); foreach (uint p in far) { sides[cell(p)] = new HashSet<uint>(); times[cell(p)] = 0; }
            for (int i = 0; i < 3 * T; i++) { long c = cell(I[i]); HashSet<uint> l; if (!sides.TryGetValue(c, out l)) continue; times[c]++; int t = i / 3; for (int k = 0; k < 3; k++) if (cell(I[3 * t + k]) != c) l.Add(I[3 * t + k]); } if (!pit) far.RemoveWhere(p => times[cell(p)] < 3); if (far.Count < 2) return; var ring = far.ToDictionary(z => z, z => sides[cell(z)]);
            var found = new List<Tuple<uint, int, float>>(); foreach (uint p in far)
            {
                var r = ring[p]; int wrong = -1; bool ok = r.Count > 1; for (int k = 0; k < 3 && ok; k++) { float lo = r.Min(z => at(z, k)), hi = r.Max(z => at(z, k)), v = at(p, k); if (hi - lo > 0.04) ok = false; else if (v < lo - least || v > hi + least) { if (wrong >= 0) ok = false; wrong = k; } else if (v < lo - 0.004f || v > hi + 0.004f) ok = false; }
                if (ok && wrong >= 0 && (pit || wrong != 1)) found.Add(Tuple.Create(p, wrong, at(p, wrong)));
            }
            int n = 0; var fix = new List<Tuple<uint, int, float>>(); foreach (var f in found) { int k = f.Item2, u = (k + 1) % 3, w = (k + 2) % 3; if ((times[cell(f.Item1)] < 3 ? 2 : 1) <= found.Count(z => z.Item2 == k && Math.Abs(z.Item3 - f.Item3) < 0.002 && Gap(at(z.Item1, u) - at(f.Item1, u), at(z.Item1, w) - at(f.Item1, w), 0) > (pit ? 0.015 : 0.05))) fix.Add(Tuple.Create(f.Item1, k, ring[f.Item1].Average(q => at(q, k)))); }
            foreach (var f in fix) { ((float*)(V + (long)f.Item1 * m.Stride + m.PosAt))[f.Item2] = f.Item3; n++; }
            if (n > 0) { m.Note += ", " + n + " points with one wrong coordinate put back"; if (Cover.Log != null) Cover.Log("tips " + Bare(m) + ": " + n + " points with one wrong coordinate put back"); }
        }

        /// <summary>Lone needles that stick out of a part: a few thin triangles to one point far away. The makers left some in; nothing is lost without them.</summary>
        /// <summary>A wiper is thin and long: a point far from all its neighbours, which lie close together, was taken over wrong. It goes between them.</summary>
        void Bent(Mesh m)
        {
            byte* V = VertexData(m); uint* I = IndexData(m); if (V == null || I == null || m.Own == null || m.Sphere == null) return; int N = m.VertexCount, T = m.IndexCount / 3; var P = new Knit.V3[N]; for (int i = 0; i < N; i++) { float* f = (float*)(V + (long)i * m.Stride + m.PosAt); P[i] = new Knit.V3(f[0], f[1], f[2]); }
            // a long thin triangle that hangs on nothing with either of its long sides
            {
                var side = new Dictionary<string, int>(); Func<int, int, string> way = (a, b) => { long x = Cell(P[a], 1e-4), y = Cell(P[b], 1e-4); return x < y ? x + " " + y : y + " " + x; }; for (int t = 0; t < T; t++) for (int k = 0; k < 3; k++) { string e = way((int)I[3 * t + k], (int)I[3 * t + (k + 1) % 3]); int c; side.TryGetValue(e, out c); side[e] = c + 1; }
                int o = 0, gone = 0; for (int t = 0; t < T; t++) { int far = 0, free = 0; for (int k = 0; k < 3; k++) { int a = (int)I[3 * t + k], b = (int)I[3 * t + (k + 1) % 3]; if ((P[a] - P[b]).Len < 0.5 * m.Sphere[3]) continue; far++; if (side[way(a, b)] == 1) free++; } if (far == 2 && free == 2) { gone++; continue; } if (o != 3 * t) { I[o] = I[3 * t]; I[o + 1] = I[3 * t + 1]; I[o + 2] = I[3 * t + 2]; } o += 3; }
                if (gone > 0 && gone < 6) { m.IndexCount = o; T = o / 3; if (Cover.Log != null) Cover.Log("bent " + Bare(m) + ": " + gone + " long loose triangles out"); }
            }
            var moved = new HashSet<int>(); /* once more, finer: its neighbours may have been wrong then */ for (int round = 0; round < 6; round++)
            {
                var ring = new Dictionary<long, HashSet<int>>(); var id = new long[N]; for (int i = 0; i < N; i++) id[i] = Cell(P[i], 1e-4); for (int t = 0; t < T; t++) for (int k = 0; k < 3; k++) { int v = (int)I[3 * t + k]; HashSet<int> l; if (!ring.TryGetValue(id[v], out l)) ring[id[v]] = l = new HashSet<int>(); for (int j = 1; j < 3; j++) { int w = (int)I[3 * t + (k + j) % 3]; if (id[w] != id[v]) l.Add(w); } }
                var move = new Dictionary<long, Knit.V3>(); for (int i = 0; i < N; i++) { HashSet<int> r; if (move.ContainsKey(id[i]) || !ring.TryGetValue(id[i], out r) || r.Count < 2) continue; double least = r.Min(z => (P[z] - P[i]).Len), wide = 0; foreach (int a in r) foreach (int b in r) wide = Math.Max(wide, (P[a] - P[b]).Len); if (least < (moved.Contains(i) ? 0.03 : 0.12) * m.Sphere[3] || least < 1.2 * wide) continue; var c = new Knit.V3(0, 0, 0); foreach (int a in r) c = c + P[a]; move[id[i]] = c.By(1.0 / r.Count); if (Cover.Log != null) Cover.Log("bent " + Bare(m) + " " + i + ": " + least.ToString("0.000") + " away, neighbours " + wide.ToString("0.000") + " apart, " + r.Count + " of them"); }
                if (move.Count == 0) break; for (int i = 0; i < N; i++) { Knit.V3 c; if (!move.TryGetValue(id[i], out c)) continue; moved.Add(i); P[i] = c; float* f = (float*)(V + (long)i * m.Stride + m.PosAt); f[0] = (float)c.X; f[1] = (float)c.Y; f[2] = (float)c.Z; }
            }
        }

        /// <summary>The wall of a wiper arm is gone between two ends that are both there: the open edge is one loop, a short row of points at each end and two long edges between. The wall is laid between these points.</summary>
        void Wall(Mesh m)
        {
            byte* V = VertexData(m); if (V == null || m.NormalAt < 0 || m.Sphere == null) return; var s = Certain(this, m); s.T = AllOf(this, m); int N = s.P.Length; var id = new int[N]; { var seen = new Dictionary<string, int>(); for (int i = 0; i < N; i++) { string k = Math.Round(s.P[i].X * 5000) + " " + Math.Round(s.P[i].Y * 5000) + " " + Math.Round(s.P[i].Z * 5000); int g; if (!seen.TryGetValue(k, out g)) seen[k] = g = i; id[i] = g; } }
            var count = new Dictionary<long, int>(); foreach (var t in s.T) for (int k = 0; k < 3; k++) { int a = id[t[k]], b = id[t[(k + 1) % 3]]; if (a == b) continue; long e = Way2(Math.Min(a, b), Math.Max(a, b)); int c; count.TryGetValue(e, out c); count[e] = c + 1; }
            // the free edges, in the direction the new wall runs: against the triangle that is there
            var next = new Dictionary<int, List<int>>(); foreach (var t in s.T) for (int k = 0; k < 3; k++) { int a = t[k], b = t[(k + 1) % 3]; if (id[a] == id[b] || count[Way2(Math.Min(id[a], id[b]), Math.Max(id[a], id[b]))] != 1) continue; List<int> l; if (!next.TryGetValue(id[b], out l)) next[id[b]] = l = new List<int>(); l.Add(id[a]); }
            var add = new List<int[]>(); var done = new HashSet<int>(); foreach (int start in next.Keys.ToList())
            {
                if (done.Contains(start)) continue; var loop = new List<int>(); int at = start; bool whole = false; while (loop.Count < 60) { loop.Add(at); done.Add(at); List<int> l; if (!next.TryGetValue(at, out l) || l.Count != 1) break; at = l[0]; if (at == start) { whole = true; break; } if (done.Contains(at)) break; } int n = loop.Count; if (!whole || n < 6) continue;
                // rows of points between long edges: the two ends; single points between them lie on the long sides
                var far = Enumerable.Range(0, n).Where(i => (s.P[loop[i]] - s.P[loop[(i + 1) % n]]).Len > 0.045).ToList(); if (far.Count < 2 || far.Count > 8) continue; var rows = new List<List<int>>(); foreach (int f in far) { var r = new List<int>(); for (int i = (f + 1) % n; ; i = (i + 1) % n) { r.Add(loop[i]); if (far.Contains(i)) break; } rows.Add(r); }
                var ends = Enumerable.Range(0, rows.Count).Where(i => rows[i].Count >= 3).ToList(); if (ends.Count != 2 || rows.Any(r => r.Count == 2)) continue; var A = new List<int>(rows[ends[0]]); var B = new List<int>(rows[ends[1]]); var after = rows.Skip(ends[0] + 1).Take(ends[1] - ends[0] - 1).SelectMany(r => r).ToList(); var before = rows.Skip(ends[1] + 1).Concat(rows.Take(ends[0])).SelectMany(r => r).ToList();
                Func<List<int>, double> size = z => z.Max(p => z.Max(q => (s.P[p] - s.P[q]).Len)); double len = Math.Min((s.P[A[A.Count - 1]] - s.P[B[0]]).Len, (s.P[B[B.Count - 1]] - s.P[A[0]]).Len); if (size(A) > 0.06 || size(B) > 0.06 || len < 2 * Math.Max(size(A), size(B))) continue; B.Reverse(); int x = 0, y = 0; double la = 0, lb = 0, ta = 0, tb = 0; for (int i = 1; i < A.Count; i++) ta += (s.P[A[i]] - s.P[A[i - 1]]).Len; for (int i = 1; i < B.Count; i++) tb += (s.P[B[i]] - s.P[B[i - 1]]).Len;
                for (int i = 0; i < before.Count; i++) add.Add(new[] { before[i], i + 1 < before.Count ? before[i + 1] : A[0], B[0] });
                while (x < A.Count - 1 || y < B.Count - 1) { double ga = x < A.Count - 1 ? (la + (s.P[A[x + 1]] - s.P[A[x]]).Len) / ta : 9, gb = y < B.Count - 1 ? (lb + (s.P[B[y + 1]] - s.P[B[y]]).Len) / tb : 9; if (ga <= gb) { add.Add(new[] { A[x], A[x + 1], B[y] }); la = ga * ta; x++; } else { add.Add(new[] { A[x], B[y + 1], B[y] }); lb = gb * tb; y++; } }
                { int v = A[A.Count - 1], end = B[B.Count - 1]; foreach (int q in after) { add.Add(new[] { v, q, end }); v = q; } }
                if (Cover.Log != null) Cover.Log("wall " + Bare(m) + ": " + A.Count + " and " + B.Count + " points, " + len.ToString("0.000") + " long");
            }
            if (add.Count == 0) return; var points = new List<Cover.Fresh>(); var made = new List<int[]>(); foreach (var t in add) { Knit.V3 e1 = s.P[t[1]] - s.P[t[0]], e2 = s.P[t[2]] - s.P[t[0]], d = new Knit.V3(e1.Y * e2.Z - e1.Z * e2.Y, e1.Z * e2.X - e1.X * e2.Z, e1.X * e2.Y - e1.Y * e2.X); if (d.Len < 1e-12) continue; d = d.By(1 / d.Len); var q = new int[3]; for (int k = 0; k < 3; k++) { int v = t[k]; q[k] = N + points.Count; points.Add(new Cover.Fresh { P = s.P[v], D = d, U = s.U[v], W = s.W[v], Like = v }); } made.Add(q); }
            s.T = s.T.Concat(made).ToList(); Put(m, V, m.Stride, N, s, points); m.Note += ", wall of the arm laid between its two ends (" + made.Count + " triangles)";
        }

        /// <summary>A short ring of a wiper arm is gone: two open ends of the same size face each other. They are joined.</summary>
        void Sleeve(Mesh m)
        {
            byte* V = VertexData(m); if (V == null || m.NormalAt < 0 || m.Sphere == null) return; var s = Certain(this, m); s.T = AllOf(this, m); int N = s.P.Length; var id = new int[N]; { var seen = new Dictionary<string, int>(); for (int i = 0; i < N; i++) { string k = Math.Round(s.P[i].X * 5000) + " " + Math.Round(s.P[i].Y * 5000) + " " + Math.Round(s.P[i].Z * 5000); int g; if (!seen.TryGetValue(k, out g)) seen[k] = g = i; id[i] = g; } }
            var count = new Dictionary<long, int>(); foreach (var t in s.T) for (int k = 0; k < 3; k++) { int a = id[t[k]], b = id[t[(k + 1) % 3]]; if (a == b) continue; long e = Way2(Math.Min(a, b), Math.Max(a, b)); int c; count.TryGetValue(e, out c); count[e] = c + 1; }
            var up = new Dictionary<int, int>(); Func<int, int> root = null; root = i => { int j; if (!up.TryGetValue(i, out j)) { up[i] = i; return i; } while (up[j] != j) j = up[j]; return j; }; var like = new Dictionary<int, int>(); foreach (var t in s.T) for (int k = 0; k < 3; k++) { int a = t[k], b = t[(k + 1) % 3]; if (id[a] == id[b] || count[Way2(Math.Min(id[a], id[b]), Math.Max(id[a], id[b]))] != 1) continue; up[root(id[a])] = root(id[b]); like[id[a]] = a; like[id[b]] = b; }
            int lack = m.Stored - m.IndexCount / 3; if (lack < 4) return;      // whole already: its open ends are meant to be so
            var rims = up.Keys.ToList().GroupBy(root).Select(g => g.ToList()).Where(g => g.Count >= 4 && g.Count <= 40).ToList(); Func<List<int>, Knit.V3> mid = g => { var c = new Knit.V3(0, 0, 0); foreach (int i in g) c = c + s.P[i]; return c.By(1.0 / g.Count); }; Func<List<int>, double> size = g => g.Max(p => g.Max(q => (s.P[p] - s.P[q]).Len));
            if (Cover.Log != null && rims.Count > 0) Cover.Log("sleeve " + Bare(m) + ": rims " + string.Join(" ; ", rims.Select(g => { var c = mid(g); return g.Count + " points " + size(g).ToString("0.000") + " wide at " + c.X.ToString("0.000") + " " + c.Y.ToString("0.000") + " " + c.Z.ToString("0.000"); })));
            var add = new List<int[]>(); var used = new HashSet<int>(); for (int g = 0; g < rims.Count; g++) for (int h = g + 1; h < rims.Count; h++)
                {
                    if (used.Contains(g) || used.Contains(h)) continue; Knit.V3 a = mid(rims[g]), b = mid(rims[h]), u = b - a; double far = u.Len, wa = size(rims[g]), wb = size(rims[h]); if (far < 0.0005 || far > 0.8 * Math.Min(wa, wb) || wa > 1.6 * wb || wb > 1.6 * wa || wa > 0.08) continue; u = u.By(1 / far);
                    var x = s.P[rims[g].OrderByDescending(i => (s.P[i] - a).Len).First()] - a; x = x + u.By(-(x.X * u.X + x.Y * u.Y + x.Z * u.Z)); if (x.Len < 1e-6) continue; x = x.By(1 / x.Len); var y = new Knit.V3(u.Y * x.Z - u.Z * x.Y, u.Z * x.X - u.X * x.Z, u.X * x.Y - u.Y * x.X); Func<int, Knit.V3, double> turn = (i, c) => { var q = s.P[i] - c; return Math.Atan2(q.X * y.X + q.Y * y.Y + q.Z * y.Z, q.X * x.X + q.Y * x.Y + q.Z * x.Z); };
                    var A = rims[g].OrderBy(i => turn(i, a)).ToList(); var B = rims[h].OrderBy(i => turn(i, b)).ToList(); Func<List<int>, Knit.V3, bool> round = (l, c) => Enumerable.Range(0, l.Count).All(i => { double z = turn(l[(i + 1) % l.Count], c) - turn(l[i], c); if (z < 0) z += 2 * Math.PI; return z < 2.9; }); if (!round(A, a) || !round(B, b)) continue;
                    // each end must stand flat across the arm
                    Func<List<int>, Knit.V3, double, bool> flat = (l, c, w) => l.All(i => { var q = s.P[i] - c; return Math.Abs(q.X * u.X + q.Y * u.Y + q.Z * u.Z) < 0.35 * w; }); if (!flat(A, a, wa) || !flat(B, b, wb)) continue; if (add.Count + A.Count + B.Count > lack) continue;
                    int p = 0, r = 0; while (p < A.Count || r < B.Count) { double ga = p < A.Count ? (p + 1 < A.Count ? turn(A[p + 1], a) : turn(A[0], a) + 2 * Math.PI) : 99, gb = r < B.Count ? (r + 1 < B.Count ? turn(B[r + 1], b) : turn(B[0], b) + 2 * Math.PI) : 99; if (ga <= gb) { add.Add(new[] { A[p % A.Count], A[(p + 1) % A.Count], B[r % B.Count] }); p++; } else { add.Add(new[] { A[p % A.Count], B[(r + 1) % B.Count], B[r % B.Count] }); r++; } }
                    used.Add(g); used.Add(h); if (Cover.Log != null) Cover.Log("sleeve " + Bare(m) + ": " + A.Count + " and " + B.Count + " points joined over " + far.ToString("0.000"));
                }
            if (add.Count == 0) return; var points = new List<Cover.Fresh>(); var made = new List<int[]>(); foreach (var t in add) { Knit.V3 e1 = s.P[t[1]] - s.P[t[0]], e2 = s.P[t[2]] - s.P[t[0]], d = new Knit.V3(e1.Y * e2.Z - e1.Z * e2.Y, e1.Z * e2.X - e1.X * e2.Z, e1.X * e2.Y - e1.Y * e2.X); if (d.Len < 1e-12) continue; d = d.By(1 / d.Len); var q = new int[3]; for (int k = 0; k < 3; k++) { int v = like[t[k]]; q[k] = N + points.Count; points.Add(new Cover.Fresh { P = s.P[v], D = d, U = s.U[v], W = s.W[v], Like = v }); } made.Add(q); }
            s.T = s.T.Concat(made).ToList(); Put(m, V, m.Stride, N, s, points); m.Note += ", a ring of the arm closed (" + made.Count + " triangles)";
        }

        /// <summary>A loose piece of one to four triangles that sticks out of a damaged part and touches nothing was joined wrong.</summary>
        void Floating()
        {
            foreach (var m in Meshes.Where(z => z != null && z.Intact && !z.Helper && z.Gaps > 0 && z.PosAt >= 0 && z.BoneAt < 0).Distinct().ToList())
            {
                string n = Bare(m); if (n.Contains("backfire") || n.Contains("emissive") || n.Contains("light") || n.Contains("flame") || n.Contains("decal") || n.Contains("glow") || n.Contains("shadow")) continue;
                byte* V = VertexData(m); uint* I = IndexData(m); if (V == null || I == null) continue; int N = m.VertexCount, T = m.IndexCount / 3; if (T < 100) continue;
                var p = new Knit.V3[N]; var id = new int[N]; var seen = new Dictionary<string, int>(); for (int i = 0; i < N; i++) { float* f = (float*)(V + (long)i * m.Stride + m.PosAt); p[i] = new Knit.V3(f[0], f[1], f[2]); string k = Math.Round(f[0] * 2000) + " " + Math.Round(f[1] * 2000) + " " + Math.Round(f[2] * 2000); int g; if (!seen.TryGetValue(k, out g)) seen[k] = g = i; id[i] = g; }
                var up = new int[N]; for (int i = 0; i < N; i++) up[i] = i; Func<int, int> root = null; root = i => { while (up[i] != i) i = up[i] = up[up[i]]; return i; };
                for (int t = 0; t < T; t++) { int g = root(id[I[3 * t]]); up[root(id[I[3 * t + 1]])] = g; up[root(id[I[3 * t + 2]])] = root(g); }
                var piece = Enumerable.Range(0, T).GroupBy(t => root(id[I[3 * t]])).Select(g => g.ToList()).ToList(); if (piece.Count < 2) continue;
                Func<uint, int, double> c3 = (v, c) => c == 0 ? p[v].X : c == 1 ? p[v].Y : p[v].Z; var lo = new double[] { 1e9, 1e9, 1e9 }; var hi = new double[] { -1e9, -1e9, -1e9 };
                foreach (var l in piece) if (l.Count > 4) foreach (int t in l) for (int k = 0; k < 3; k++) for (int c = 0; c < 3; c++) { double v = c3(I[3 * t + k], c); lo[c] = Math.Min(lo[c], v); hi[c] = Math.Max(hi[c], v); }
                if (lo[0] > hi[0]) continue; var drop = new HashSet<int>();
                foreach (var l in piece)
                {
                    if (l.Count > 4) continue; double len = 0, outby = 0, gap = 1e9;
                    foreach (int t in l) for (int k = 0; k < 3; k++) { uint a = I[3 * t + k]; len = Math.Max(len, (p[a] - p[I[3 * t + (k + 1) % 3]]).Len); for (int c = 0; c < 3; c++) outby = Math.Max(outby, Math.Max(lo[c] - c3(a, c), c3(a, c) - hi[c])); }
                    if (len < 0.25 || outby < 0.08) continue; var mine = new HashSet<int>(l);
                    foreach (int t in l) for (int k = 0; k < 3; k++) { var a = p[I[3 * t + k]]; for (int u = 0; u < T && gap > 0.06; u++) if (!mine.Contains(u)) for (int j = 0; j < 3; j++) gap = Math.Min(gap, (a - p[I[3 * u + j]]).Len); }
                    if (gap > 0.06) drop.UnionWith(l);
                }
                if (drop.Count == 0 || drop.Count * 20 > T) continue;
                int o = 0; for (int t = 0; t < T; t++) { if (drop.Contains(t)) continue; if (o != 3 * t) { I[o] = I[3 * t]; I[o + 1] = I[3 * t + 1]; I[o + 2] = I[3 * t + 2]; } o += 3; }
                m.IndexCount = o; m.Note += ", " + drop.Count + " loose floating triangles left out"; if (Cover.Log != null) Cover.Log("floating " + n + ": " + drop.Count);
            }
        }

        void Tips()
        {
            foreach (var m in Meshes.Where(z => z != null && z.Intact && z.PosAt >= 0 && z.Gaps > 0 && z.VertexCount < 6000 && Bare(z).Contains("wiper")).Distinct().ToList()) { Bent(m); Wall(m); Sleeve(m); }
            foreach (var m in Meshes.Where(z => z != null && !z.Helper && z.Intact && z.Gaps > 0 && z.Own != null && z.PosAt >= 0 && z.BoneAt < 0 && z.Sphere != null && z.Sphere[3] > 0.3f).Distinct().ToList()) Astray(m);
            if (Path.ToLowerInvariant().Contains("cockpit")) foreach (var m in Meshes.Where(z => z != null && !z.Helper && z.Intact && z.Whole && copied.Contains(z) && z.Gaps > 0 && z.PosAt >= 0 && z.BoneAt < 0 && z.Sphere != null && z.Sphere[3] > 0.3f).Distinct().ToList())
            {
                byte* V = VertexData(m); uint* I = IndexData(m); if (V == null || I == null) continue; int T = m.IndexCount / 3; Func<uint, Knit.V3> at = v => { float* f = (float*)(V + (long)v * m.Stride + m.PosAt); return new Knit.V3(f[0], f[1], f[2]); };
                var few = new Dictionary<long, List<int>>(); for (int t = 0; t < T; t++) for (int k = 0; k < 3; k++) { var p = at(I[3 * t + k]); var a = at(I[3 * t + (k + 1) % 3]); var b = at(I[3 * t + (k + 2) % 3]); double la = (a - p).Len, lb = (b - p).Len, w = (a - b).Len; if (Math.Min(la, lb) < 0.25 || w > 0.12 * Math.Min(la, lb)) continue; long c = Cell(p, 1e-4); List<int> l; if (!few.TryGetValue(c, out l)) few[c] = l = new List<int>(); l.Add(t); }
                if (few.Count == 0) continue; var all = new Dictionary<long, int>(); for (int i = 0; i < 3 * T; i++) { long c = Cell(at(I[i]), 1e-4); if (few.ContainsKey(c)) { int n; all.TryGetValue(c, out n); all[c] = n + 1; } } var drop = new HashSet<int>(); foreach (var kv in few) if (all[kv.Key] == kv.Value.Count && kv.Value.Count <= 3) foreach (int t in kv.Value) drop.Add(t); if (drop.Count == 0 || drop.Count > 40) continue;
                var lo = new Knit.V3(9e9, 9e9, 9e9); var hi = new Knit.V3(-9e9, -9e9, -9e9); for (int t = 0; t < T; t++) if (!drop.Contains(t)) for (int k = 0; k < 3; k++) { var p = at(I[3 * t + k]); lo = new Knit.V3(Math.Min(lo.X, p.X), Math.Min(lo.Y, p.Y), Math.Min(lo.Z, p.Z)); hi = new Knit.V3(Math.Max(hi.X, p.X), Math.Max(hi.Y, p.Y), Math.Max(hi.Z, p.Z)); }
                drop.RemoveWhere(t => { for (int k = 0; k < 3; k++) { var p = at(I[3 * t + k]); if (p.X < lo.X - 0.1 || p.Y < lo.Y - 0.1 || p.Z < lo.Z - 0.1 || p.X > hi.X + 0.1 || p.Y > hi.Y + 0.1 || p.Z > hi.Z + 0.1) return false; } return true; }); if (drop.Count == 0) continue;
                int o = 0; for (int t = 0; t < T; t++) { if (drop.Contains(t)) continue; if (o != 3 * t) { I[o] = I[3 * t]; I[o + 1] = I[3 * t + 1]; I[o + 2] = I[3 * t + 2]; } o += 3; } m.IndexCount = o; m.Note += ", " + drop.Count + " lone needles left out"; if (Cover.Log != null) Cover.Log("tips " + Bare(m) + ": " + drop.Count + " needles left out");
            }
        }

        /// <summary>The smooth surface can swing far out when the known points around it lie badly. A patch that leaves the room its rim takes up is laid flat between the rim instead.</summary>
        static void Calm(Dictionary<int, HashSet<int>> ringed, bool[] good, Knit.V3[] P, Dictionary<int, double[]> S)
        {
            var did = new HashSet<int>(); foreach (int s in S.Keys.ToList())
            {
                if (!did.Add(s)) continue; var patch = new List<int> { s }; var rim = new HashSet<int>(); for (int c = 0; c < patch.Count; c++) foreach (int y in ringed[patch[c]]) { if (good[y]) rim.Add(y); else if (S.ContainsKey(y) && did.Add(y)) patch.Add(y); } if (rim.Count == 0) continue;
                double x0 = rim.Min(z => P[z].X), x1 = rim.Max(z => P[z].X), y0 = rim.Min(z => P[z].Y), y1 = rim.Max(z => P[z].Y), z0 = rim.Min(z => P[z].Z), z1 = rim.Max(z => P[z].Z), room = 0.2 * Gap(x1 - x0, y1 - y0, z1 - z0) + 0.002; if (patch.All(q => S[q][0] > x0 - room && S[q][0] < x1 + room && S[q][1] > y0 - room && S[q][1] < y1 + room && S[q][2] > z0 - room && S[q][2] < z1 + room)) continue;
                double mx = rim.Average(z => P[z].X), my = rim.Average(z => P[z].Y), mz = rim.Average(z => P[z].Z); foreach (int q in patch) S[q] = new[] { mx, my, mz }; for (int turn = 0; turn < 400; turn++) { double most = 0; foreach (int q in patch) { double a = 0, b = 0, d = 0; int n = 0; foreach (int y in ringed[q]) { double[] v; if (good[y]) { a += P[y].X; b += P[y].Y; d += P[y].Z; } else if (S.TryGetValue(y, out v)) { a += v[0]; b += v[1]; d += v[2]; } else continue; n++; } if (n == 0) continue; var o = S[q]; most = Math.Max(most, Gap(a / n - o[0], b / n - o[1], d / n - o[2])); S[q] = new[] { a / n, b / n, d / n }; } if (most < 1e-5) break; }
            }
        }

        sealed class LooseRun { public Knit.V3[] P, D; public double[] U, W; public int[] From; }

        /// <summary>Behind a gap the points can carry wrong numbers. With the right ones every triangle faces the way its points say; with wrong ones hardly any does.</summary>
        static List<LooseRun> Align(int[][] tri, ref Knit.V3[] P, ref Knit.V3[] D, ref double[] U, ref double[] W, ref bool[] good, ref int[] from, string what, bool dirs)
        {
            int N = P.Length; var loose = new List<LooseRun>(); var P0 = P; var D0 = D; var moves = new List<int[]>(); double usual = 0; int free = 0; var runs = new List<int[]>(); for (int i = 0; i < N; i++) { if (!good[i]) continue; int j = i; while (j + 1 < N && good[j + 1]) j++; runs.Add(new[] { i, j }); i = j; }
            var by = new List<int>[N]; for (int t = 0; t < tri.Length; t++) { int low = tri[t].Min(); (by[low] ?? (by[low] = new List<int>())).Add(t); }
            Func<int, int, int, double[]> test = (a, b, s) => { int n = 0, up = 0, down = 0; double len = 0; for (int v = a + s; v <= b + s; v++) { if (v < 0 || v >= N || by[v] == null) continue; foreach (int t in by[v]) { var q = tri[t]; if (q[0] > b + s || q[1] > b + s || q[2] > b + s) continue; var A = P0[q[0] - s]; var B = P0[q[1] - s]; var C = P0[q[2] - s]; var f = Turn(B - A, C - A); double l = f.Len; n++; len += (B - A).Len + (C - A).Len; if (l < 1e-14) continue; if (!dirs) { up++; continue; } double c = 0; foreach (int w in q) { var d = D0[w - s]; c += (f.X * d.X + f.Y * d.Y + f.Z * d.Z) / l / 3; } if (c > 0.4) up++; else if (c < -0.4) down++; } } return new[] { n, up, down, n == 0 ? 0 : len / n }; };
            Func<double[], bool> sound = r => (dirs || usual == 0 || r[3] < 2 * usual) && r[0] >= 1 && Math.Max(r[1], r[2]) >= 0.85 * r[0] && Math.Min(r[1], r[2]) <= 0.04 * r[0]; int side = 0; foreach (var r in runs) { var z = test(r[0], r[1], 0); if (z[0] >= 6 && sound(z)) { usual = Math.Max(usual, z[3]); side += z[1] > z[2] ? 1 : -1; } }
            for (int k = 0; k < runs.Count; k++)
            {
                var r = runs[k]; int best = 0; bool ok = false; var stay = test(r[0], r[1], 0); if (k == 0 && r[0] < 3 || stay[0] >= 2 && sound(stay)) ok = true; else if (stay[0] < 2 && r[1] - r[0] < 6) { ok = true; }
                else { double top = 0, next = 0; for (int s = free - r[0]; r[1] + s < N; s++) { var z = test(r[0], r[1], s); if (z[0] < 6 || !sound(z) || side != 0 && (z[1] > z[2]) != (side > 0) || usual > 0 && z[3] > 3 * usual) continue; double score = z[0] / (0.2 * usual + z[3]); if (score > top) { next = top; top = score; best = s; } else next = Math.Max(next, score); } ok = top > 0 && next < 0.75 * top; }
                if (ok) { if (r[0] + best < free) ok = false; else { moves.Add(new[] { r[0], r[1], best }); free = r[1] + best + 1; if (best != 0 && Cover.Log != null) Cover.Log("weave " + what + ": points " + r[0] + "-" + r[1] + " are really " + (r[0] + best) + " on"); } }
                if (!ok) { int n = r[1] - r[0] + 1; if (Cover.Log != null) Cover.Log("weave " + what + ": numbers of " + r[0] + "-" + r[1] + " not sure"); var l = new LooseRun { P = new Knit.V3[n], D = new Knit.V3[n], U = new double[n], W = new double[n], From = new int[n] }; for (int i = 0; i < n; i++) { l.P[i] = P[r[0] + i]; l.D[i] = D[r[0] + i]; l.U[i] = U[r[0] + i]; l.W[i] = W[r[0] + i]; l.From[i] = from[r[0] + i]; } loose.Add(l); }
            }
            var p = new Knit.V3[N]; var d1 = new Knit.V3[N]; var u1 = new double[N]; var w1 = new double[N]; var g = new bool[N]; var o = Enumerable.Repeat(-1, N).ToArray(); foreach (var m in moves) for (int i = m[0]; i <= m[1]; i++) { int v = i + m[2]; p[v] = P[i]; d1[v] = D[i]; u1[v] = U[i]; w1[v] = W[i]; g[v] = true; o[v] = from[i]; } P = p; D = d1; U = u1; W = w1; good = g; from = o; return loose;
        }

        /// <summary>A part whose list of triangles is wiped out while its points are there: the points stand in the order in which the triangles
        /// use them, three new ones for a triangle, or one more for the second half of a square. One half of it is left; the other is its mirror image.</summary>
        void Unlisted()
        {
            Archive self = null; foreach (var m in Meshes.Where(z => z != null && !z.Helper && !(z.Whole && copied.Contains(z)) && (z.Gaps > 0 || !z.Intact) && z.PosAt >= 0 && z.NormalAt >= 0 && z.BoneAt < 0 && z.Sphere != null && z.VertexCount < 3000 && z.VertexCount > 60).Distinct().ToList())
            {
                if (self == null && (self = PlainSelf()) == null) return; var raw = self.Meshes[Meshes.IndexOf(m)]; if (raw == null || Bare(raw) != Bare(m) || self.VertexData(raw) == null || raw.PosAt < 0 || raw.NormalAt < 0) continue; uint* ix = self.IndexData(raw); int n = raw.IndexCount, zero = 0; if (ix == null) continue; for (int i = 0; i < n; i++) if (ix[i] == 0) zero++; if (zero < 0.6 * n) continue; var o = Plain(self, raw); var good = Sane(raw, o); int N = raw.VertexCount; var tris = new List<int[]>();
                bool turned = false; double best = -1;
                // each piece has its own three or four points: a, b, c and then c, b, d. The best way to cut every unbroken run into such pieces
                foreach (bool back in new[] { false, true })
                {
                    Func<int, int, int, double> face = (a, b, c) => { var f = Turn(o.P[b] - o.P[a], o.P[c] - o.P[a]); if (f.Len < 1e-9) return -1; double z = 1; foreach (int v in new[] { a, b, c }) z = Math.Min(z, (back ? -1 : 1) * (f.X * o.D[v].X + f.Y * o.D[v].Y + f.Z * o.D[v].Z) / f.Len); return z; };
                    var worth = new double[N + 1]; var cut = new int[N + 1]; for (int i = N - 1; i >= 0; i--)
                    {
                        worth[i] = worth[i + 1] - (good[i] ? 0.8 : 0); cut[i] = 1; if (i + 2 >= N || !good[i] || !good[i + 1] || !good[i + 2]) continue; double q = face(i, i + 1, i + 2); if (q < 0.3) continue; if (q + worth[i + 3] > worth[i]) { worth[i] = q + worth[i + 3]; cut[i] = 3; }
                        if (i + 3 >= N || !good[i + 3]) continue; double r = face(i + 2, i + 1, i + 3); var e = o.P[i + 3] - o.P[i]; if (r > 0.3 && e.Len > 1e-5 && q + r + worth[i + 4] > worth[i]) { worth[i] = q + r + worth[i + 4]; cut[i] = 4; }
                    }
                    if (worth[0] <= best) continue; best = worth[0]; turned = back; tris.Clear(); for (int i = 0; i < N; i += cut[i]) { if (cut[i] == 1) continue; tris.Add(new[] { i, i + 1, i + 2 }); if (cut[i] == 4) tris.Add(new[] { i + 2, i + 1, i + 3 }); }
                }
                if (turned) foreach (var z in tris) { int k = z[1]; z[1] = z[2]; z[2] = k; }
if (Cover.Log != null) Cover.Log("no list " + Bare(m) + ": " + good.Count(z => z) + " points, " + tris.Count + " triangles read from their order of " + n / 3); if (tris.Count < 0.25 * n / 3) continue; var used = tris.SelectMany(z => z).Distinct().ToList(); double lo = used.Min(v => o.P[v].X), hi = used.Max(v => o.P[v].X); int atLo = used.Count(v => o.P[v].X < lo + 0.001), atHi = used.Count(v => o.P[v].X > hi - 0.001); if (Math.Max(atLo, atHi) < 4) continue; double mid = atLo >= atHi ? lo : hi; // several points in one plane at the end: that is the cut in the middle
                int st = raw.Stride, T = 2 * tris.Count; long vb = 2L * N * st; var buf = new NativeBuffer(vb + 12L * T); byte* V = self.VertexData(raw); NativeBuffer.Copy(V, buf.Ptr, (long)N * st); NativeBuffer.Copy(V, buf.Ptr + (long)N * st, (long)N * st); for (int i = 0; i < N; i++) { float* f = (float*)(buf.Ptr + (long)(N + i) * st + raw.PosAt); f[0] = (float)(2 * mid - f[0]); f = (float*)(buf.Ptr + (long)(N + i) * st + raw.NormalAt); f[0] = -f[0]; }
                uint* w = (uint*)(buf.Ptr + vb); foreach (var t in tris) { foreach (int v in t) *w++ = (uint)v; *w++ = (uint)(N + t[0]); *w++ = (uint)(N + t[2]); *w++ = (uint)(N + t[1]); } if (m.Own != null) m.Own.Dispose(); m.Own = buf; m.Stride = st; m.PosAt = raw.PosAt; m.NormalAt = raw.NormalAt; m.UvAt = raw.UvAt; m.UvHalf = raw.UvHalf; m.VertexCount = 2 * N; m.IndexCount = 3 * T; m.LostSet = null; m.Shaky = null; m.Rebuilt = null; m.Harm = null; m.Intact = true; m.Problem = null; m.Stored = n / 3; m.Guessed = 0; m.LostTriangles = Math.Max(0, n / 3 - T); m.Gaps = Math.Max(1, m.Gaps); extra.Remove(m); copied.Add(m); m.Whole = m.Exact = true; m.Note = "its list of triangles is wiped out in the game file; read from the order of the points, the other half is its mirror image";
            }
        }
        /// <summary>The display of the AMG C 1995 is a flat plate. Its size and the plane it lies in are known, and a few points tell how the picture lies on it.</summary>
        void Plate()
        {
            if (!System.IO.Path.GetFullPath(Path).EndsWith("\\mercedes_amgcdtm1995\\cockpit_template.kluns.public", StringComparison.OrdinalIgnoreCase)) return; var m = Meshes.FirstOrDefault(z => z != null && Bare(z) == "motecshape" && z.Stored + z.IndexCount > 0 && z.VertexCount == 157 && z.Sphere != null); var self = m == null ? null : PlainSelf(); if (self == null) return; var raw = self.Meshes[Meshes.IndexOf(m)]; if (raw == null || raw.PosAt < 0 || raw.NormalAt < 0 || raw.UvAt < 0) return; var o = Plain(self, raw); var good = Sane(raw, o); var l = Enumerable.Range(0, raw.VertexCount).Where(i => good[i]).ToList(); if (l.Count < 8) return;
            // the screen: every point left of its rim (the two others belong to another small piece of which nothing else is left)
            var rim = l.Where(i => o.P[i].X < m.Sphere[0] + 0.08).GroupBy(i => Math.Round(o.P[i].X, 3) + " " + Math.Round(o.P[i].Y, 3)).Select(g => g.First()).ToList(); if (rim.Count < 8) return; double cx = rim.Average(i => o.P[i].X), cy = rim.Average(i => o.P[i].Y); var way = rim.OrderBy(i => Math.Atan2((o.P[i].Y - cy) * 4, o.P[i].X - cx)).ToList();
            var tri = new List<int[]>(); for (int i = 1; i + 1 < way.Count; i++) { var t = new[] { way[0], way[i], way[i + 1] }; var u = Turn(o.P[t[1]] - o.P[t[0]], o.P[t[2]] - o.P[t[0]]); if (u.Len < 1e-9) continue; var d = o.D[t[0]]; tri.Add(u.X * d.X + u.Y * d.Y + u.Z * d.Z >= 0 ? t : new[] { t[0], t[2], t[1] }); }
            int st = raw.Stride, N = raw.VertexCount; long vb = (long)N * st; var buf = new NativeBuffer(vb + 12L * tri.Count); byte* V = self.VertexData(raw); NativeBuffer.Copy(V, buf.Ptr, vb); for (int i = 0; i < N; i++) if (!way.Contains(i)) NativeBuffer.Copy(V + (long)way[0] * st, buf.Ptr + (long)i * st, st); uint* w = (uint*)(buf.Ptr + vb); foreach (var t in tri) foreach (int v in t) *w++ = (uint)v;
            if (m.Own != null) m.Own.Dispose(); m.Own = buf; m.Stride = st; m.PosAt = raw.PosAt; m.NormalAt = raw.NormalAt; m.UvAt = raw.UvAt; m.UvHalf = raw.UvHalf; m.VertexCount = N; m.IndexCount = 3 * tri.Count; m.LostSet = null; m.Shaky = null; m.Rebuilt = null; m.Harm = null; m.Intact = true; m.Problem = null; m.Stored = 97; m.Guessed = 0; m.LostTriangles = 97 - tri.Count; m.Gaps = Math.Max(1, m.Gaps); extra.Remove(m); copied.Add(m); m.Whole = m.Exact = true; m.Note = "most of it is lost in the game file; only the screen itself is made, from the points left of its rim";
            if (Cover.Log != null) Cover.Log("plate: " + tri.Count + " triangles from " + way.Count + " points");
        }

        static Knit.V3 Turn(Knit.V3 a, Knit.V3 b) { return new Knit.V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X); }

        /// <summary>The plane between the left and the right half, when most points have a partner there.</summary>
        static double Middle(Knit.V3[] P, bool[] good, double near, double big)
        {
            var l = Enumerable.Range(0, P.Length).Where(i => good[i]).ToList(); if (l.Count > 1500) l = l.Where((z, i) => i % (l.Count / 1500 + 1) == 0).ToList(); var votes = new Dictionary<int, int>(); double e = 0.0015 * big; foreach (int i in l) foreach (int j in l) if (j > i && Math.Abs(P[i].Y - P[j].Y) < e && Math.Abs(P[i].Z - P[j].Z) < e && Math.Abs(P[i].X - P[j].X) > 0.05 * big) { int k = (int)Math.Round((P[i].X + P[j].X) / 2 / e); for (int d = -1; d <= 1; d++) { int c; votes.TryGetValue(k + d, out c); votes[k + d] = c + 1; } }
            if (votes.Count == 0) return double.NaN; var best = votes.OrderByDescending(z => z.Value).First(); if (best.Value < 8 || Math.Abs(best.Key * e - near) > 0.15 * big && best.Value < 0.2 * l.Count) return double.NaN; var mids = new List<double>(); foreach (int i in l) foreach (int j in l) if (j > i && Math.Abs(P[i].Y - P[j].Y) < e && Math.Abs(P[i].Z - P[j].Z) < e && Math.Abs(P[i].X - P[j].X) > 0.05 * big && Math.Abs((P[i].X + P[j].X) / 2 - best.Key * e) < 1.5 * e) mids.Add((P[i].X + P[j].X) / 2); mids.Sort(); return mids[mids.Count / 2];
        }

        /// <summary>Values for the open points so that each bends as little as possible against the points around it.</summary>
        static Dictionary<int, double[]> Smooth(Dictionary<int, HashSet<int>> ring, Func<int, bool> fixedAt, Func<int, double[]> value, int dim, List<int> open)
        {
            int n = open.Count; if (n == 0) return new Dictionary<int, double[]>(); if (n > 900) return null; var nr = new Dictionary<int, int>(); foreach (int i in open) nr[i] = nr.Count; var A = new double[n, n]; var B = new double[n, dim]; var rows = new HashSet<int>(open); foreach (int i in open) { HashSet<int> r0; if (!ring.TryGetValue(i, out r0)) return null; foreach (int j in r0) rows.Add(j); }
            foreach (int i in rows)
            {   // the point against the middle of its neighbours
                var r = ring[i]; double w = 1.0 / r.Count; var idx = new List<int>(); var val = new List<double>(); var rhs = new double[dim]; Action<int, double> add = (j, c) => { int q; if (nr.TryGetValue(j, out q)) { idx.Add(q); val.Add(c); } else { var v = value(j); for (int d = 0; d < dim; d++) rhs[d] -= c * v[d]; } }; add(i, 1); foreach (int j in r) add(j, -w); for (int a = 0; a < idx.Count; a++) { for (int d = 0; d < dim; d++) B[idx[a], d] += val[a] * rhs[d]; for (int b = 0; b < idx.Count; b++) A[idx[a], idx[b]] += val[a] * val[b]; }
                // a little plain pull so that loose ends stay in place
                if (nr.ContainsKey(i)) foreach (int j in r) { int p = nr[i], q; double c = 0.02; A[p, p] += c; if (nr.TryGetValue(j, out q)) A[p, q] -= c; else { var v = value(j); for (int d = 0; d < dim; d++) B[p, d] += c * v[d]; } if (!nr.ContainsKey(j)) continue; }
            }
            for (int i = 0; i < n; i++) { int p = i; for (int r = i + 1; r < n; r++) if (Math.Abs(A[r, i]) > Math.Abs(A[p, i])) p = r; if (Math.Abs(A[p, i]) < 1e-12) return null; if (p != i) { for (int c = i; c < n; c++) { double t = A[i, c]; A[i, c] = A[p, c]; A[p, c] = t; } for (int d = 0; d < dim; d++) { double t = B[i, d]; B[i, d] = B[p, d]; B[p, d] = t; } } for (int r = i + 1; r < n; r++) { double f = A[r, i] / A[i, i]; if (f == 0) continue; for (int c = i; c < n; c++) A[r, c] -= f * A[i, c]; for (int d = 0; d < dim; d++) B[r, d] -= f * B[i, d]; } }
            var x = new double[n][]; for (int i = n - 1; i >= 0; i--) { x[i] = new double[dim]; for (int d = 0; d < dim; d++) { double s = B[i, d]; for (int c = i + 1; c < n; c++) s -= A[i, c] * x[c][d]; x[i][d] = s / A[i, i]; } } var res = new Dictionary<int, double[]>(); foreach (int i in open) { if (x[nr[i]].Any(z => double.IsNaN(z) || double.IsInfinity(z))) return null; res[i] = x[nr[i]]; } return res;
        }
    }
}