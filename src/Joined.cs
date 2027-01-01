// Joined: two damaged copies of one part have lost different pieces. Their points can be numbered in another order, so they are laid
// on each other by place, and the triangles of both are taken together. A whole copy may also be bent at its joints (the arm of a wiper
// against its blade); then every loose piece of it is laid on by itself.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        /// <summary>file | part (| whole copy elsewhere | part there)... The other file of the car is always tried first.</summary>
        static readonly string[] joins =
        {
            @"honda\honda_cfantasy\cockpit|seatshape1|peugeot\peugeot_308tcr\cockpit|seat_no_bakeshape",
            @"honda\honda_civictcr\cockpit|seatshape1|peugeot\peugeot_308tcr\cockpit|seat_no_bakeshape",
            @"peugeot\peugeot_308tcr\cockpit|seat_no_bakeshape|honda\honda_cfantasy\cockpit|seatshape1|honda\honda_civictcr\cockpit|seatshape1",
            @"seat\seat_leontcr\car|wiperlshape|seat\seat_leontcr2019\cockpit|wiperlshadowshape|hyundai\hyundai_i30wtcr2020\cockpit|wiperlshadowshape",
            @"seat\seat_leontcr2019\car|wiperlshape|seat\seat_leontcr\cockpit|wiperlshadowshape|hyundai\hyundai_i30wtcr2020\cockpit|wiperlshadowshape",
            @"seat\seat_leontcr\cockpit|wiperlshadowshape|hyundai\hyundai_i30wtcr2020\cockpit|wiperlshadowshape",
            @"seat\seat_leontcr2019\cockpit|wiperlshadowshape|hyundai\hyundai_i30wtcr2020\cockpit|wiperlshadowshape",
        };

        static bool ByPlace(Mesh m, string here) { string b = Bare(m); return b.Contains("wiper") || joins.Any(c => c.StartsWith(here + "|" + b + "|", StringComparison.OrdinalIgnoreCase)); }

        // parts with the same number of points and triangles somewhere else, found by a search over all cars: file | part | file | part ...
        static Dictionary<string, List<string>> joinList; static readonly object joinLock = new object();
        static List<string> JoinLines(string here)
        {
            lock (joinLock) if (joinList == null)
                {
                    var d = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase); Action<string> add = line => { int k = line.IndexOf('|'); if (k < 0) return; string f = line.Substring(0, k); List<string> l; if (!d.TryGetValue(f, out l)) d[f] = l = new List<string>(); l.Add(line); }; foreach (string c in copies) add(c);
                    using (var z = typeof(Archive).Assembly.GetManifestResourceStream("joins.txt")) if (z != null) using (var r = new StreamReader(z)) { string line; while ((line = r.ReadLine()) != null) add(line.Trim()); } joinList = d;
                }
            List<string> own; return joinList.TryGetValue(here, out own) ? own : new List<string>();
        }

        sealed class Laid { public Cover.Sheet S; public bool[] Good; public Knit.V3[] At, Dir; public int From; }

        void Joins()
        {
            if (NoDonors || Environment.GetEnvironmentVariable("NOJOINS") != null) return; string full = System.IO.Path.GetFullPath(Path); int cut = full.ToLowerInvariant().LastIndexOf("\\car_models\\", StringComparison.Ordinal); if (cut < 0) return; string root = full.Substring(0, cut + 12), here = full.Substring(cut + 12); const string end = "_template.kluns.public"; if (!here.EndsWith(end, StringComparison.OrdinalIgnoreCase)) return; here = here.Substring(0, here.Length - end.Length);
            string other = here.EndsWith("\\car", StringComparison.OrdinalIgnoreCase) ? here.Substring(0, here.Length - 3) + "cockpit" : here.EndsWith("\\cockpit", StringComparison.OrdinalIgnoreCase) ? here.Substring(0, here.Length - 7) + "car" : null; if (other == null) return;
            var lines = JoinLines(here); var todo = Meshes.Where(z => z != null && !z.Helper && z.PosAt >= 0 && z.BoneAt < 0 && z.Gaps > 0 && (ByPlace(z, here) || lines.Any(c => c.Split('|')[1] == Bare(z)) && !(z.Whole && z.Exact && z.IndexCount / 3 >= z.Stored))).Distinct().ToList(); if (todo.Count == 0) return; var open = new Dictionary<string, Archive>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var m in todo)
                {
                    try
                    {
                        var self = PlainSelf(); if (self == null) return; var raw = self.Meshes[Meshes.IndexOf(m)]; if (raw == null || Bare(raw) != Bare(m) || raw.PosAt < 0 || raw.Gaps == 0 || self.VertexData(raw) == null) continue; var from = new List<KeyValuePair<Archive, Mesh>>();
                        if (!Bare(m).Contains("wiper")) { foreach (string line in lines) { var q = line.Split('|'); if (q[1] != Bare(m)) continue; for (int d = 2; d + 1 < q.Length; d += 2) { var y = Sister(q[d], root, end, here, open); var o = y == null ? null : y.Meshes.FirstOrDefault(z => z != null && z != raw && Bare(z) == q[d + 1] && z.Intact && z.PosAt >= 0 && z.VertexCount == raw.VertexCount && z.IndexCount == raw.IndexCount); if (o != null) from.Add(new KeyValuePair<Archive, Mesh>(y, o)); } } }
                        else foreach (string file in new[] { other, here }) { var y = Sister(file, root, end, here, open); if (y == null) continue; foreach (var o in y.Meshes.Where(z => z != null && z != raw && z.Intact && z.PosAt >= 0 && Bare(z).Contains("wiper") && Math.Abs(z.IndexCount - raw.IndexCount) <= 6 && Math.Abs(z.VertexCount - raw.VertexCount) <= 12).Distinct()) from.Add(new KeyValuePair<Archive, Mesh>(y, o)); }
                        foreach (string line in joins) { var q = line.Split('|'); if (!q[0].Equals(here, StringComparison.OrdinalIgnoreCase) || q[1] != Bare(m)) continue; for (int d = 2; d + 1 < q.Length; d += 2) { var y = Sister(q[d], root, end, here, open); var o = y == null ? null : y.Meshes.FirstOrDefault(z => z != null && Bare(z) == q[d + 1] && z.Intact && (z.Gaps == 0 || !Bare(m).Contains("wiper") || z.VertexCount == raw.VertexCount && z.IndexCount == raw.IndexCount)); if (o != null) from.Add(new KeyValuePair<Archive, Mesh>(y, o)); } }
                        if (from.Count > 0) Join(m, self, raw, from);
                    }
                    catch (InvalidOperationException) { } catch (IndexOutOfRangeException) { } catch (ArgumentException) { }
                }
            }
            finally { foreach (var x in open.Values) if (x != null) x.Dispose(); }
        }

        /// <summary>A splinter in a window: a needle that hangs on nothing with two of its edges, and nothing like it is on the other side of the car.</summary>
        static void Splinters(Cover.Sheet s, double big, double mid, string name)
        {
            Func<Knit.V3, string> key = p => Math.Round(p.X * 5000) + " " + Math.Round(p.Y * 5000) + " " + Math.Round(p.Z * 5000); Func<Knit.V3, Knit.V3, string> way = (p, q) => { string a = key(p), b = key(q); return string.CompareOrdinal(a, b) < 0 ? a + "|" + b : b + "|" + a; };
            var use = new Dictionary<string, int>(); foreach (var t in s.T) for (int k = 0; k < 3; k++) { string e = way(s.P[t[k]], s.P[t[(k + 1) % 3]]); int c; use.TryGetValue(e, out c); use[e] = c + 1; }
            var gone = new HashSet<int>(); for (int i = 0; i < s.T.Count; i++)
            {
                var t = s.T[i]; double top = 0, low = 1e9; int free = 0; for (int k = 0; k < 3; k++) { double l = (s.P[t[k]] - s.P[t[(k + 1) % 3]]).Len; top = Math.Max(top, l); low = Math.Min(low, l); if (use[way(s.P[t[k]], s.P[t[(k + 1) % 3]])] == 1) free++; } if (free < 2 || top < 0.05 * big || low > 0.25 * top) continue;
                bool twin = s.T.Any(u => u != t && t.All(v => u.Any(w => Math.Abs(s.P[w].X + s.P[v].X - 2 * mid) < 0.012 && Math.Abs(s.P[w].Y - s.P[v].Y) < 0.012 && Math.Abs(s.P[w].Z - s.P[v].Z) < 0.012))); if (!twin) gone.Add(i);
            }
            if (gone.Count == 0 || gone.Count > 6) return; if (Cover.Log != null) Cover.Log("nearly whole " + name + ": " + gone.Count + " splinters out"); s.T = s.T.Where((t, i) => !gone.Contains(i)).ToList();
        }

        /// <summary>A part that lost only a few points: all its other triangles are right, also those that face against their directions. When the repair took more away than was lost, they come back.</summary>
        void Nearly()
        {
            if (Environment.GetEnvironmentVariable("NOJOINS") != null) return; Archive self = null; foreach (var m in Meshes.Where(z => z != null && z.Intact && !z.Helper && z.PosAt >= 0 && z.BoneAt < 0 && z.Gaps > 0 && !z.Whole && !copied.Contains(z) && z.Stored > 20 && z.Stored < 40000 && z.Stored - z.IndexCount / 3 > 3 + 0.006 * z.Stored).Distinct().ToList())
            {
                try
                {
                    if (self == null && (self = PlainSelf()) == null) return; var raw = self.Meshes[Meshes.IndexOf(m)]; if (raw == null || !raw.Intact || Bare(raw) != Bare(m) || raw.PosAt < 0 || raw.LostSet == null || raw.LostSet.Length > 0.012 * raw.VertexCount + 6 || raw.Harm != null && raw.Harm.Ranges.Count > 0) continue; int T = raw.IndexCount / 3; var mine = Certain(self, raw); if (mine.T.Count < 0.97 * T || mine.T.Count <= m.IndexCount / 3 + 2) continue;
                    var good = Sane(raw, mine); double big = raw.Sphere == null ? 1 : 2 * raw.Sphere[3]; if (T <= 6000 && Renumber(mine, good, self.IndexData(raw), T, null, big, Bare(m)) != null) continue; if (Cover.Log != null) Cover.Log("nearly whole " + Bare(m) + ": " + mine.T.Count + " of " + T + " are certain, the repair left " + m.IndexCount / 3); if (Bare(m).Contains("glass") && raw.Sphere != null) Splinters(mine, big, raw.Sphere[0], Bare(m));
                    int st = raw.Stride, N = raw.VertexCount; long vb = (long)N * st; var buf = new NativeBuffer(vb + 12L * mine.T.Count); NativeBuffer.Copy(self.VertexData(raw), buf.Ptr, vb); uint* w = (uint*)(buf.Ptr + vb); foreach (var t in mine.T) foreach (int v in t) *w++ = (uint)v; if (m.Own != null) m.Own.Dispose(); m.Own = buf; m.Stride = st; m.PosAt = raw.PosAt; m.NormalAt = raw.NormalAt; m.UvAt = raw.UvAt; m.UvHalf = raw.UvHalf; m.VertexCount = N; m.IndexCount = 3 * mine.T.Count; m.LostSet = Enumerable.Range(0, N).Where(i => !good[i]).ToArray(); m.Shaky = null; m.Rebuilt = null; m.Harm = null; m.Guessed = 0; m.LostTriangles = T - mine.T.Count; copied.Add(m); complete.Add(m); m.Note = "a few points lost; all other triangles kept as they are stored";
                }
                catch (InvalidOperationException) { } catch (IndexOutOfRangeException) { }
            }
        }

        /// <summary>Behind a gap the points of the copy can be read some bytes off, and with wrong numbers. The points that are left here are the
        /// ruler: each run of the copy is tried at every byte, and where its places come again here in the same order, its numbers are known.
        /// Then it gives the points that are lost here. Returns the lost points that were found.</summary>
        [ThreadStatic] static Dictionary<int, Knit.V3> oddOnes;
        /// <summary>Two places for one point: the one that lies closer to the points it hangs together with. Points read from the copy that lie far from all of these are lost again.</summary>
        static void Odd(Cover.Sheet mine, bool[] good, HashSet<int> given, uint* ix, int T, double big, string name)
        {
            var odd = oddOnes; oddOnes = null; if (given.Count == 0 && odd == null) return; int N = good.Length; var ring = new Dictionary<int, HashSet<int>>(); foreach (int v in given) ring[v] = new HashSet<int>(); if (odd != null) foreach (int v in odd.Keys) ring[v] = new HashSet<int>();
            for (int t = 0; t < T; t++) for (int k = 0; k < 3; k++) { HashSet<int> l; uint v = ix[3 * t + k]; if (v < N && ring.TryGetValue((int)v, out l)) for (int j = 1; j < 3; j++) { uint w = ix[3 * t + (k + j) % 3]; if (w < N && w != v) l.Add((int)w); } }
            int moved = 0, back = 0; if (odd != null) foreach (var kv in odd) { if (kv.Key >= N || !good[kv.Key] || given.Contains(kv.Key)) continue; var r = ring[kv.Key].Where(z => good[z] && !odd.ContainsKey(z)).ToList(); if (r.Count < 2) continue; if (r.Average(z => (mine.P[z] - kv.Value).Len) < 0.8 * r.Average(z => (mine.P[z] - mine.P[kv.Key]).Len)) { mine.P[kv.Key] = kv.Value; mine.D[kv.Key] = new Knit.V3(0, 0, 0); given.Add(kv.Key); moved++; } }
            foreach (int v in given.ToList()) { var r = ring[v].Where(z => good[z]).ToList(); if (r.Count < 3) continue; /* two: the end of a long narrow face */ double least = 1e9, wide = 0; foreach (int a in r) { double z = (mine.P[a] - mine.P[v]).Len; if (z > 1e-5) least = Math.Min(least, z); foreach (int c in r) wide = Math.Max(wide, (mine.P[a] - mine.P[c]).Len); } if (least > 1e8 || least < 0.06 * big || least < 1.2 * wide) continue; if (Cover.Log != null) Cover.Log("odd back " + name + " " + v + ": " + least.ToString("0.000") + " away from " + r.Count + ", they are " + wide.ToString("0.000") + " apart, part " + big.ToString("0.00")); good[v] = false; given.Remove(v); back++; }
            if (Cover.Log != null && moved + back > 0) Cover.Log("odd " + name + ": " + moved + " points put where the copy has them, " + back + " not taken");
        }

        static HashSet<int> Ruler(Cover.Sheet mine, bool[] good, Archive y, Mesh o, double[] A, double big, out int agree)
        {
            agree = 0;
            var found = new HashSet<int>(); int N = good.Length, st = o.Stride; byte* V = y.VertexData(o); if (V == null || o.VertexCount < 8) return found; var lost = new HashSet<int>(o.LostSet ?? new int[0]); var spots = new Dictionary<long, List<int>>(); Func<double, double, double, long> key = (X, Y, Z) => (long)Math.Round(X * 20000) * 73856093L ^ (long)Math.Round(Y * 20000) * 19349663L ^ (long)Math.Round(Z * 20000) * 83492791L;
            double slip = A == null ? 0.0003 : 0.0012 * big; if (A != null) { double g = 2 * slip; key = (X, Y, Z) => (long)Math.Floor(X / g) * 73856093L ^ (long)Math.Floor(Y / g) * 19349663L ^ (long)Math.Floor(Z / g) * 83492791L; }
            for (int i = 0; i < N; i++) if (good[i]) { long k = key(mine.P[i].X, mine.P[i].Y, mine.P[i].Z); List<int> l; if (!spots.TryGetValue(k, out l)) spots[k] = l = new List<int>(2); l.Add(i); }
            for (int s = 0; s < o.VertexCount;)
            {
                if (lost.Contains(s)) { s++; continue; } int e = s; while (e + 1 < o.VertexCount && !lost.Contains(e + 1)) e++; byte* b = V + (long)s * st; long len = (long)(e - s + 1) * st; int from = s; s = e + 1; if (e - from < 4) continue;
                int bestVotes = 0, bestShift = 0, bestAt = 0; Func<int, int, int[]> check = (at, shift) => { int c = 0, h = 0; for (int j = 0; at + (long)j * st + 12 <= len; j++) { int v = shift + j; if (v < 0 || v >= N) { c++; continue; } if (!good[v]) continue; c++; float* p = (float*)(b + at + (long)j * st); if (Off(p, A, mine.P[v]) < slip) h++; } return new[] { h, c }; };
                for (int d = 0; d < st; d++)
                {
                    var votes = new Dictionary<int, int>(); int last = -1; for (int j = 0; d + (long)j * st + 12 <= len; j++) { float* p = (float*)(b + d + (long)j * st); if (!(Math.Abs(p[0]) < 50 && Math.Abs(p[1]) < 50 && Math.Abs(p[2]) < 50) || Math.Abs(p[0]) + Math.Abs(p[1]) + Math.Abs(p[2]) < 1e-5) continue; List<int> l; if (A == null) { if (!spots.TryGetValue(key(p[0], p[1], p[2]), out l) || l.Count > 40) continue; foreach (int a in l) { int z; votes.TryGetValue(a - j, out z); votes[a - j] = z + 1; } } else { var c = Moved(A, new Knit.V3(p[0], p[1], p[2])); var seen = new HashSet<long>(); for (int q = 0; q < 8; q++) { long k = key(c.X + ((q & 1) == 0 ? -slip : slip), c.Y + ((q & 2) == 0 ? -slip : slip), c.Z + ((q & 4) == 0 ? -slip : slip)); if (!seen.Add(k) || !spots.TryGetValue(k, out l) || l.Count > 60) continue; foreach (int a in l) if (Off(p, A, mine.P[a]) < slip) { int z; votes.TryGetValue(a - j, out z); votes[a - j] = z + 1; } } } }
                    foreach (var kv in votes) if (kv.Value > bestVotes && kv.Value > 4) { var h = check(d, kv.Key); if (h[0] < 0.9 * h[1] || h[0] <= bestVotes) continue; bestVotes = h[0]; bestShift = kv.Key; bestAt = d; }
                }
                if (bestVotes < 5) continue; int can = 0, hit = 0; var there = new HashSet<long>(); for (int j = 0; bestAt + (long)j * st + 12 <= len; j++) { int v = bestShift + j; if (v < 0 || v >= N || !good[v]) continue; can++; float* p = (float*)(b + bestAt + (long)j * st); if (Off(p, A, mine.P[v]) < slip) { hit++; there.Add((long)Math.Round(p[0] * 5000) * 73856093L ^ (long)Math.Round(p[1] * 5000) * 19349663L ^ (long)Math.Round(p[2] * 5000) * 83492791L); } }
                if (Cover.Log != null) Cover.Log("  ruler: points " + from + "-" + e + " are " + (bestShift + (bestAt > o.PosAt ? 1 : 0)) + " on, byte " + bestAt + ", " + hit + " of " + can + " agree"); if (hit < 5 || there.Count < 4 || hit < 0.9 * can) continue; agree += hit;
                int norm = o.NormalAt >= 0 ? o.NormalAt - o.PosAt : 0; int count = (int)((len - bestAt - 12) / st) + 1; var side = new int[count]; for (int j = 0; j < count; j++) { int v = bestShift + j; if (v >= 0 && v < N && good[v]) side[j] = Off((float*)(b + bestAt + (long)j * st), A, mine.P[v]) < slip ? 1 : 2; }
                // the copy is undamaged: what disagrees here was read wrong in this part
                if (o.Gaps == 0) for (int j = 0; j < count; j++) if (side[j] == 2) { side[j] = 0; good[bestShift + j] = false; }
                // a hair beside each other is the same place
                for (int j = 0; j < count; j++) if (side[j] == 2 && Off((float*)(b + bestAt + (long)j * st), A, mine.P[bestShift + j]) < 0.01 * big) side[j] = 3;
                // one or two that disagree between others that agree: which of the two places is right is seen later by the shape
                { var known = Enumerable.Range(0, count).Where(j => side[j] != 0).ToList(); for (int q = 0; q < known.Count; q++) { if (side[known[q]] != 2) continue; int z = q; while (z + 1 < known.Count && side[known[z + 1]] == 2) z++; int left = 0, right = 0; while (q - left - 1 >= 0 && side[known[q - left - 1]] != 2 && left < 12) left++; while (z + right + 1 < known.Count && side[known[z + right + 1]] != 2 && right < 12) right++; if (z - q < 2 && left + right > 0 || z - q < 10 && left == 12 && right == 12) for (int k = q; k <= z; k++) { int j = known[k]; float* p = (float*)(b + bestAt + (long)j * st); if (!(Math.Abs(p[0]) < 50 && Math.Abs(p[1]) < 50 && Math.Abs(p[2]) < 50)) continue; side[j] = 3; var at = new Knit.V3(p[0], p[1], p[2]); if (oddOnes == null) oddOnes = new Dictionary<int, Knit.V3>(); oddOnes[bestShift + j] = A == null ? at : Moved(A, at); } q = z; } }
                // a point counts only between known points that agree: the first known one on each side
                var fine = new bool[count]; for (int j = 0, was = 0; j < count; j++) { if (side[j] != 0 && side[j] != 3) was = side[j]; fine[j] = was != 2; } for (int j = count - 1, was = 0; j >= 0; j--) { if (side[j] != 0 && side[j] != 3) was = side[j]; if (was == 2) fine[j] = false; }
                if (Cover.Log != null && side.Any(z => z == 2)) Cover.Log("  ruler: disagree at " + string.Join(" ", Enumerable.Range(0, count).Where(j => side[j] == 2).Take(60).Select(j => j + bestShift)) + ", not taken " + Enumerable.Range(0, count).Count(j => !fine[j] && side[j] == 0));
                for (int j = 0; bestAt + (long)j * st + 12 <= len; j++)
                {
                    int v = bestShift + j; if (v < 0 || v >= N || good[v] || found.Contains(v) || !fine[j]) continue; float* p = (float*)(b + bestAt + (long)j * st); if (!(Math.Abs(p[0]) < 50 && Math.Abs(p[1]) < 50 && Math.Abs(p[2]) < 50)) continue; mine.P[v] = new Knit.V3(p[0], p[1], p[2]); if (A != null) mine.P[v] = Moved(A, mine.P[v]); mine.D[v] = new Knit.V3(0, 0, 0); long at = bestAt + (long)j * st + norm; if (norm != 0 && at >= 0 && at + 12 <= len) { float* q = (float*)(b + at); if (Math.Abs(Gap(q[0], q[1], q[2]) - 1) < 0.02) { mine.D[v] = new Knit.V3(q[0], q[1], q[2]); if (A != null) mine.D[v] = Turned(A, mine.D[v]); } } found.Add(v);
                }
            }
            return found;
        }

        /// <summary>The numbers of the points behind a gap can be wrong when the length of the gap was not certain. With the right numbers the
        /// triangles share their edges (and are the same as those of the other copy); every run of points gets the numbers that do this best.
        /// Returns for each number the point that was stored for it, or null when nothing changes.</summary>
        static int[] Renumber(Cover.Sheet s, bool[] good, uint* ix, int T, HashSet<string> like, double big, string what)
        {
            int N = good.Length, lost = good.Count(z => !z); if (T > 6000 || lost == 0) return null; double e = 0.0008 * big; var id = new int[N]; var ids = new Dictionary<string, int>(); for (int i = 0; i < N; i++) { if (!good[i]) { id[i] = -1; continue; } string k = Spot(s.P[i], e); int q; if (!ids.TryGetValue(k, out q)) ids[k] = q = ids.Count; id[i] = q; } var names = ids.OrderBy(k => k.Value).Select(k => k.Key).ToArray();
            var runs = new List<int[]>(); for (int i = 0; i < N;) { if (!good[i]) { i++; continue; } int j = i; while (j + 1 < N && good[j + 1]) j++; runs.Add(new[] { i, j }); i = j + 1; } if (runs.Count > 40) return null; var map = Enumerable.Range(0, N).Select(i => good[i] ? i : -1).ToArray(); bool any = false; var fresh = new int[N]; for (int i = 0; i < N; i++) fresh[i] = -1; int free = 0;
            for (int r = 0; r < runs.Count; r++)
            {
                int a = runs[r][0], b = runs[r][1], len = b - a + 1, rest = 0; for (int k = r + 1; k < runs.Count; k++) rest += runs[k][1] - runs[k][0] + 1; int from = free, to = N - rest - len; int best = 0; double top = -1, stay = -1; if (to - from > 1600) { from = Math.Max(from, a - 800); to = Math.Min(to, a + 800); } if (len < 9) { from = to = Math.Max(from, Math.Min(to, a)); }
                for (int at = from; at <= to; at++)
                {
                    var ed = new Dictionary<long, int>(); int tr = 0, same = 0; for (int t = 0; t < T; t++) { int u = (int)ix[3 * t], v = (int)ix[3 * t + 1], w = (int)ix[3 * t + 2]; if (u < at || v < at || w < at || u >= at + len || v >= at + len || w >= at + len) continue; u = id[u - at + a]; v = id[v - at + a]; w = id[w - at + a]; if (u == v || v == w || u == w) continue; tr++; if (like != null && like.Contains(Three(names[u], names[v], names[w]))) same++; for (int k = 0; k < 3; k++) { int p = k == 0 ? u : k == 1 ? v : w, q = k == 0 ? v : k == 1 ? w : u; long z = (long)Math.Min(p, q) << 32 | (uint)Math.Max(p, q); int c; ed.TryGetValue(z, out c); ed[z] = c + 1; } }
                    if (tr < 3) { if (at == a) stay = 0; continue; } int shared = 0; foreach (int c in ed.Values) if (c == 2) shared++; double score = shared * (0.3 + shared / (double)ed.Count) + 4 * same; if (at == a) stay = score; if (score > top + 1e-9 || Math.Abs(score - top) < 1e-9 && Math.Abs(at - a) < Math.Abs(best - a)) { top = score; best = at; }
                }
                if (top < 0 || top < 1.15 * stay + 2 && stay >= 0) best = Math.Max(from, Math.Min(to, a)); if (best != a) { any = true; if (Cover.Log != null) Cover.Log("  numbers of " + what + ": points " + a + "-" + b + " are " + best + " on (" + stay.ToString("0") + " to " + top.ToString("0") + ")"); } for (int i = 0; i < len; i++) fresh[best + i] = a + i; free = best + len;
            }
            return any ? fresh : null;
        }
        static string Spot(Knit.V3 p, double e) { return Math.Round(p.X / e) + " " + Math.Round(p.Y / e) + " " + Math.Round(p.Z / e); }
        static string Three(string a, string b, string c) { string t; if (string.CompareOrdinal(a, b) > 0) { t = a; a = b; b = t; } if (string.CompareOrdinal(b, c) > 0) { t = b; b = c; c = t; } if (string.CompareOrdinal(a, b) > 0) { t = a; a = b; b = t; } return a + "|" + b + "|" + c; }
        /// <summary>The same sheet with the points under their right numbers, and all triangles that have their three points.</summary>
        static Cover.Sheet Sorted(Cover.Sheet s, int[] map, uint* ix, int T, List<int[]> ranges, out bool[] good)
        {
            int N = map.Length; var g = new bool[N]; var r = new Cover.Sheet { P = new Knit.V3[N], D = new Knit.V3[N], U = new double[N], W = new double[N], HasUv = s.HasUv }; for (int i = 0; i < N; i++) if (map[i] >= 0) { r.P[i] = s.P[map[i]]; r.D[i] = s.D[map[i]]; r.U[i] = s.U[map[i]]; r.W[i] = s.W[map[i]]; g[i] = true; } for (int t = 0; t < T; t++) { if (ranges != null && ranges.Any(q => 3 * t + 2 >= q[0] && 3 * t < q[1])) continue; int a = (int)ix[3 * t], b = (int)ix[3 * t + 1], c = (int)ix[3 * t + 2]; if (a < N && b < N && c < N && a != b && b != c && a != c && g[a] && g[b] && g[c]) r.T.Add(new[] { a, b, c }); } good = g; return r;
        }

        /// <summary>How the copy lies when its first or its last points are taken by their numbers: in front of the first gap and behind the last one they are always right.</summary>
        static List<double[]> Ends(Cover.Sheet mine, bool[] good, Archive y, Mesh o, double big)
        {
            var r = new List<double[]>(); var his = Plain(y, o); var hg = Sane(o, his); int N = Math.Min(good.Length, hg.Length); bool dirs = o.NormalAt >= 0; Func<IEnumerable<int>, List<int>> run = q => { var l = new List<int>(); foreach (int i in q) { if (!good[i] || !hg[i]) { if (l.Count >= 12) break; l.Clear(); continue; } l.Add(i); if (l.Count >= 1500) break; } return l; };
            foreach (var l in new[] { run(Enumerable.Range(0, N)), run(Enumerable.Range(0, N).Reverse()), Enumerable.Range(0, N).Where(i => good[i] && hg[i]).ToList() }) { if (l.Count < 12) continue; var A = Affine(his, mine.P, mine.D, l, dirs ? 0.15 * big : 0); if (A == null) continue; double det = A[0] * (A[5] * A[10] - A[6] * A[9]) - A[1] * (A[4] * A[10] - A[6] * A[8]) + A[2] * (A[4] * A[9] - A[5] * A[8]); int ok = l.Count(i => (Moved(A, his.P[i]) - mine.P[i]).Len < 0.001 * big); if (Math.Abs(det) < 1e-5 || Math.Abs(det) > 1e4 || ok < 0.8 * l.Count) continue; r.Add(A); } return r;
        }

        /// <summary>The triangles of the copy cannot be used, but its points show where the part has points at all: what the repair put elsewhere goes.</summary>
        readonly List<Action> clouds = new List<Action>();
        void Cloud(Mesh m, List<Laid> src, double big)
        {
            if (src.Count < 2 || !m.Intact || m.Own == null) return; int own = src[0].Good.Count(z => z), copy = src.Skip(1).Sum(l => l.Good.Count(z => z)); if (own < 0.85 * src[0].Good.Length || copy < 0.8 * src[1].Good.Length) return; double cell = 0.01 * big; var grid = new Dictionary<long, List<Knit.V3>>(); Func<double, double, double, long> key = (x, y, z) => (long)Math.Floor(x / cell) * 73856093L ^ (long)Math.Floor(y / cell) * 19349663L ^ (long)Math.Floor(z / cell) * 83492791L;
            var sure = src[0].At.Where((q, i) => src[0].Good[i]).ToArray(); foreach (var l in src) for (int i = 0; i < l.At.Length; i++) if (l.Good[i]) { var p = l.At[i]; if (l != src[0] && !sure.Any(q => (q - p).Len < 0.035 * big)) continue; List<Knit.V3> g; long k = key(p.X, p.Y, p.Z); if (!grid.TryGetValue(k, out g)) grid[k] = g = new List<Knit.V3>(2); g.Add(p); }
            byte* V = VertexData(m); uint* I = IndexData(m); if (V == null || I == null) return; var ok = new Dictionary<uint, bool>(); Func<uint, bool> real = v => { bool r; if (ok.TryGetValue(v, out r)) return r; float* f = (float*)(V + (long)v * m.Stride + m.PosAt); var p = new Knit.V3(f[0], f[1], f[2]); for (int x = -1; x <= 1 && !r; x++) for (int y = -1; y <= 1 && !r; y++) for (int z = -1; z <= 1 && !r; z++) { List<Knit.V3> g; if (grid.TryGetValue(key(p.X + x * cell, p.Y + y * cell, p.Z + z * cell), out g)) r = g.Any(q => (q - p).Len < 0.006 * big); } ok[v] = r; return r; };
            int T = m.IndexCount / 3, o = 0; for (int t = 0; t < T; t++) { if (!real(I[3 * t]) || !real(I[3 * t + 1]) || !real(I[3 * t + 2])) continue; if (o != 3 * t) { I[o] = I[3 * t]; I[o + 1] = I[3 * t + 1]; I[o + 2] = I[3 * t + 2]; } o += 3; } int gone = T - o / 3; if (gone == 0) return; m.IndexCount = o; m.Note += ", " + gone + " triangles where neither copy has points taken out"; if (Cover.Log != null) Cover.Log("cloud " + Bare(m) + ": " + gone + " of " + T + " out");
        }

        /// <summary>Two copies whose points are numbered differently still list their triangles in the same order. Corner k of triangle t is then the same
        /// point in both, so a point lost here is read from the copy. Each loose piece may lie in another pose. Returns -1 when the orders do not agree.</summary>
        static int ByOrder(Cover.Sheet mine, bool[] good, HashSet<int> given, Archive self, Mesh raw, Archive y, Mesh o, double big, string what)
        {
            int T = raw.IndexCount / 3, N = good.Length; uint* a = self.IndexData(raw), b = y.IndexData(o); if (a == null || b == null || y.VertexData(o) == null || o.PosAt < 0) return -1; var his = Plain(y, o); var hg = Sane(o, his); int M = hg.Length, ruler = 0;
            Func<Mesh, int, bool> hurt = (z, t) => z.Harm != null && z.Harm.Ranges.Any(r => 3 * t + 2 >= r[0] && 3 * t < r[1]); var up = Enumerable.Range(0, N).ToArray(); Func<int, int> root = i => { while (up[i] != i) { up[i] = up[up[i]]; i = up[i]; } return i; };
            // where the points of the copy must lie, by the triangles of this part: with these the ruler finds the numbers behind every gap of the copy
            {
                var want = new Cover.Sheet { P = new Knit.V3[M], D = new Knit.V3[M] }; var wg = new bool[M]; for (int t = 0; t < T; t++) if (!hurt(raw, t) && !hurt(o, t)) for (int k = 0; k < 3; k++) { int i = (int)a[3 * t + k], j = (int)b[3 * t + k]; if (i < N && j < M && good[i]) { want.P[j] = mine.P[i]; want.D[j] = mine.D[i]; wg[j] = true; } }
                int best = 0; HashSet<int> got = null; Knit.V3[] P1 = null, D1 = null; var ways = Ends(want, wg, y, o, big); { int h, f; var laid = new List<Laid> { new Laid { S = mine, Good = good, At = mine.P, Dir = mine.D, From = -1 } }; var B = BestOf(Tries(laid, his, hg, big), laid, his, hg, null, big, out h, out f); if (B != null && h > 0.5 * hg.Count(z => z)) ways.Add(B); if (B != null && h > 0.8 * hg.Count(z => z) && Math.Abs(M - N) <= 12) { int ag; var keepP = (Knit.V3[])mine.P.Clone(); var keepD = (Knit.V3[])mine.D.Clone(); var g = Ruler(mine, good, y, o, B, big, out ag); if (Cover.Log != null) Cover.Log("order " + what + " and " + Bare(o) + ": points alone " + ag + " agree, " + g.Count + " read"); if (ag > 0.3 * good.Count(z => z)) { foreach (int v in g) { good[v] = true; given.Add(v); ruler++; } if (good.All(z => z)) return ruler; } else { mine.P = keepP; mine.D = keepD; } } if (Cover.Log != null) Cover.Log("order " + what + " and " + Bare(o) + ": by shape " + h + " of " + f + ", " + ways.Count + " ways"); }
                foreach (var A in ways) { var trial = new Cover.Sheet { P = (Knit.V3[])want.P.Clone(), D = (Knit.V3[])want.D.Clone() }; int ag; var g = Ruler(trial, wg, y, o, A, big, out ag); if (ag > best) { best = ag; got = g; P1 = trial.P; D1 = trial.D; } }
                if (got != null && best > 0.3 * wg.Count(z => z)) for (int t = 0; t < T; t++) if (!hurt(raw, t) && !hurt(o, t)) for (int k = 0; k < 3; k++) { int i = (int)a[3 * t + k], j = (int)b[3 * t + k]; if (i >= N || j >= M || good[i] || !got.Contains(j)) continue; mine.P[i] = P1[j]; mine.D[i] = D1[j]; given.Add(i); good[i] = true; ruler++; }
                if (Cover.Log != null) Cover.Log("order " + what + " and " + Bare(o) + ": " + best + " of " + wg.Count(z => z) + " agree with the ruler, " + ruler + " points read"); if (good.All(z => z)) return ruler;
            }
            var to = new Dictionary<int, int>(); int clash = 0, all = 0; for (int t = 0; t < T; t++) { if (hurt(raw, t) || hurt(o, t)) continue; int u = (int)a[3 * t], v = (int)a[3 * t + 1], w = (int)a[3 * t + 2]; if (u >= N || v >= N || w >= N) continue; up[root(u)] = root(v); up[root(u)] = root(w); for (int k = 0; k < 3; k++) { int i = (int)a[3 * t + k], j = (int)b[3 * t + k], was; if (j >= M || !hg[j]) continue; all++; if (to.TryGetValue(i, out was)) { if (was != j && (his.P[was] - his.P[j]).Len > 0.0005 * big) clash++; } else to[i] = j; } }
            if (Cover.Log != null) Cover.Log("order " + what + " and " + Bare(o) + ": " + to.Count + " points, " + clash + " of " + all + " corners disagree"); if (to.Count < 12 || clash > 0.05 * all) return ruler > 0 ? ruler : -1; var spot = new Dictionary<string, int>(); for (int i = 0; i < N; i++) if (good[i]) { string k = Spot(mine.P[i], 0.0002 * big); int f; if (spot.TryGetValue(k, out f)) up[root(i)] = root(f); else spot[k] = i; }
            var pairs = to.Where(z => good[z.Key]).Select(z => new[] { z.Key, z.Value }).ToList(); Func<List<int[]>, double[]> fit = p => { if (p.Count < 8) return null; var use = p; double[] A = null; for (int turn = 0; turn < 6; turn++) { A = AffineOf(his, mine, use, 0.1 * big); if (A == null) return null; var off = p.Select(q => (Moved(A, his.P[q[1]]) - mine.P[q[0]]).Len).ToArray(); var sorted = off.OrderBy(q => q).ToArray(); double lim = Math.Max(0.002 * big, 3 * sorted[sorted.Length / 2]); var next = p.Where((q, i) => off[i] < lim).ToList(); if (next.Count < 8) return null; if (next.Count == use.Count && lim <= 0.0021 * big) break; use = next; } return p.Count(q => (Moved(A, his.P[q[1]]) - mine.P[q[0]]).Len < 0.002 * big) >= 0.93 * p.Count ? A : null; };
            var whole = fit(pairs); var put = new Dictionary<int, double[]>(); if (whole == null) foreach (var g in pairs.GroupBy(q => root(q[0]))) put[g.Key] = fit(g.ToList()); if (whole == null && put.Values.All(z => z == null)) { if (Cover.Log != null) Cover.Log("order " + what + " and " + Bare(o) + ": " + pairs.Count + " pairs do not fit"); return ruler > 0 ? ruler : -1; }
            // a piece with another bend than in the copy, of which most points are known: a lost point that stands on a known one in the copy does so here too, the others go along with their neighbours
            var bent = new Dictionary<int, double[]>(); if (o.Gaps == 0 && what.Contains("wiper")) foreach (var g in to.GroupBy(q => root(q.Key)).Where(q => !put.ContainsKey(q.Key) && whole == null || put.ContainsKey(q.Key) && put[q.Key] == null).ToList())
            {
                var know = g.Where(q => good[q.Key]).ToList(); var open = g.Where(q => !good[q.Key]).ToList(); if (open.Count == 0 || know.Count < 20 || know.Count < g.Count() / 2) continue; var A = AffineOf(his, mine, know.Select(q => new[] { q.Key, q.Value }).ToList(), 0.1 * big); if (A == null) continue; int on = 0; bent[g.Key] = A;
                foreach (var q in open) { var p = his.P[q.Value]; var by = know.OrderBy(k => (his.P[k.Value] - p).Len).Take(4).ToList(); if ((his.P[by[0].Value] - p).Len < 0.0003 * big) { mine.P[q.Key] = mine.P[by[0].Key]; on++; } else { double sum = 0; var d = new Knit.V3(0, 0, 0); foreach (var k in by) { double w = 1 / Math.Pow((his.P[k.Value] - p).Len, 2); sum += w; d = d + (mine.P[k.Key] - Moved(A, his.P[k.Value])).By(w); } mine.P[q.Key] = Moved(A, p) + d.By(1 / sum); } mine.D[q.Key] = new Knit.V3(0, 0, 0); given.Add(q.Key); ruler++; }
                foreach (var q in open) good[q.Key] = true; if (Cover.Log != null) Cover.Log("order " + what + " and " + Bare(o) + ": bent piece, " + know.Count + " known, " + on + " stand on known ones, " + (open.Count - on) + " go along");
            }
            int n = 0; foreach (var z in to) { if (good[z.Key]) continue; double[] A = whole; if (A == null && !put.TryGetValue(root(z.Key), out A) || A == null) continue; mine.P[z.Key] = Moved(A, his.P[z.Value]); mine.D[z.Key] = o.NormalAt >= 0 && Math.Abs(his.D[z.Value].Len - 1) < 0.05 ? Turned(A, his.D[z.Value]) : new Knit.V3(0, 0, 0); given.Add(z.Key); n++; }
            // the last few, that hang on no known piece: they go along with the known point beside them
            { var rest = to.Where(q => !good[q.Key] && !given.Contains(q.Key)).ToList(); if (o.Gaps == 0 && what.Contains("wiper") && rest.Count > 0 && rest.Count <= 0.05 * N) { var know = to.Where(q => good[q.Key] || given.Contains(q.Key)).ToList(); foreach (var q in rest) { var p = his.P[q.Value]; var k = know.OrderBy(z => (his.P[z.Value] - p).Len).First(); var step = p - his.P[k.Value]; if (step.Len > 0.03 * big) continue; double[] A = whole; if (A == null && !bent.TryGetValue(root(k.Key), out A) && !put.TryGetValue(root(k.Key), out A) || A == null) continue; mine.P[q.Key] = mine.P[k.Key] + new Knit.V3(A[0] * step.X + A[1] * step.Y + A[2] * step.Z, A[4] * step.X + A[5] * step.Y + A[6] * step.Z, A[8] * step.X + A[9] * step.Y + A[10] * step.Z); mine.D[q.Key] = new Knit.V3(0, 0, 0); given.Add(q.Key); n++; if (Cover.Log != null) Cover.Log("order " + what + ": point " + q.Key + " goes along with " + k.Key + ", " + step.Len.ToString("0.0000") + " beside it"); } } }
            n += ruler; foreach (int v in given) good[v] = true;
            // directions that a copy does not store: as in this one
            if (o.Gaps == 0 && o.NormalAt >= 0 && what.Contains("wiper")) foreach (var z in to) { if (!given.Contains(z.Key) || mine.D[z.Key].Len > 0.5 || Math.Abs(his.D[z.Value].Len - 1) > 0.05) continue; double[] A = whole; if (A == null && !bent.TryGetValue(root(z.Key), out A) && !put.TryGetValue(root(z.Key), out A) || A == null) continue; mine.D[z.Key] = Turned(A, his.D[z.Value]); }
            if (Cover.Log != null) Cover.Log("order " + what + " and " + Bare(o) + ": " + pairs.Count + " pairs fit" + (whole == null ? " piece by piece" : "") + ", " + n + " points read, still lost " + good.Count(q => !q)); return n == 0 && good.Any(q => !q) ? -1 : n;
        }

        static double Off(float* p, double[] A, Knit.V3 q) { double x = p[0], y = p[1], z = p[2]; if (A != null) { double X = A[0] * x + A[1] * y + A[2] * z + A[3], Y = A[4] * x + A[5] * y + A[6] * z + A[7], Z = A[8] * x + A[9] * y + A[10] * z + A[11]; x = X; y = Y; z = Z; } double r = Math.Abs(x - q.X) + Math.Abs(y - q.Y) + Math.Abs(z - q.Z); return double.IsNaN(r) ? 1e9 : r; }

        static bool[] Sane(Mesh s, Cover.Sheet o) { var g = new bool[o.P.Length]; var bad = new HashSet<int>(s.LostSet ?? new int[0]); for (int i = 0; i < g.Length; i++) g[i] = !bad.Contains(i) && o.P[i].Len < 50 && o.P[i].Len > 1e-6; Outside(s, o, g); return g; }

        /// <summary>The file stores a ball around every part. Beside a gap a point can be half overwritten: it is outside this ball.</summary>
        static void Outside(Mesh s, Cover.Sheet o, bool[] g)
        {
            var b = s.Sphere; if (b == null || !(b[3] > 1e-4f && b[3] < 100) || s.Gaps == 0) return; var c = new Knit.V3(b[0], b[1], b[2]); double r = 1.03 * b[3] + 1e-4; var far = Enumerable.Range(0, g.Length).Where(i => g[i] && (o.P[i] - c).Len > r).ToList(); if (far.Count == 0 || far.Count > 0.02 * g.Length + 3) return; foreach (int i in far) g[i] = false; if (Cover.Log != null) Cover.Log("not trusted, outside its ball: " + far.Count + " points of " + Bare(s));
        }

        /// <summary>A damaged part whose partner on the other side of the car is whole and lies exactly mirrored: the partner gives all triangles.</summary>
        void Others()
        {
            if (NoDonors || Environment.GetEnvironmentVariable("NOOTHERS") != null) return; Archive self = null; foreach (var m in Meshes.Where(z => z != null && !z.Helper && z.PosAt >= 0 && z.BoneAt < 0 && z.Gaps > 0 && !(z.Whole && copied.Contains(z))).Distinct().ToList())
            {
                try
                {
                    if (self == null && (self = PlainSelf()) == null) return; var raw = self.Meshes[Meshes.IndexOf(m)]; if (raw == null || Bare(raw) != Bare(m) || raw.PosAt < 0 || raw.Gaps == 0 || raw.Sphere == null || raw.LostSet == null || self.VertexData(raw) == null) continue; var b = raw.Sphere; double tol = 0.01 * b[3];
                    foreach (var o in self.Meshes) if (o != null && o != raw && o.Intact && o.Gaps == 0 && o.PosAt >= 0 && o.BoneAt < 0 && o.Sphere != null && o.IndexCount == raw.IndexCount && Partner(Bare(raw), Bare(o)) && Math.Abs(o.Sphere[0] + b[0]) < tol && Math.Abs(o.Sphere[1] - b[1]) < tol && Math.Abs(o.Sphere[2] - b[2]) < tol && Math.Abs(o.Sphere[3] - b[3]) < tol) { Join(m, self, raw, new List<KeyValuePair<Archive, Mesh>> { new KeyValuePair<Archive, Mesh>(self, o) }, true); break; }
                }
                catch (InvalidOperationException) { } catch (IndexOutOfRangeException) { } catch (ArgumentException) { }
            }
        }

        /// <summary>The blade of a wiper is lost, the clip that holds it is there: the blade with its clip from the other wiper of the car, laid on that clip.</summary>
        double[] bladeAt; Mesh bladeOf; Cover.Sheet bladeSheet;
        void Blade()
        {
            foreach (var m in Meshes.Where(z => z != null && !z.Helper && z.Intact && z.PosAt >= 0 && Bare(z).Contains("wiper") && z.LostTriangles > 0.12 * z.Stored).Distinct().ToList())
            {
                var o = Meshes.FirstOrDefault(z => z != null && z != m && z.Intact && z.Sphere != null && Partner(Bare(m), Bare(z)) && z.LostTriangles < 0.03 * z.Stored); if (o == null || m.Sphere == null) continue; double big = 2 * m.Sphere[3];
                var mine = Certain(this, m); var good = Sane(m, mine); var his = Plain(this, o); his.T = AllOf(this, o); var hg = Enumerable.Repeat(true, his.P.Length).ToArray(); var src = new List<Laid> { new Laid { S = mine, Good = good, At = mine.P, Dir = mine.D, From = -1 } }; var piece = Pieces(his, big); var tries = Tries(src, his, hg, big); int most = 0, bestPiece = -1; double[] bestAt = null;
                for (int g = 0; g <= piece.Max(); g++) { int gg = g, h, f; var B = BestOf(tries.Where(t => t.Value >= 0 && piece[t.Value] == gg).ToList(), src, his, hg, i => piece[i] == gg, big, out h, out f); var pts = Enumerable.Range(0, piece.Length).Where(i => piece[i] == gg).Select(i => his.P[i]).ToList(); if (Cover.Log != null) Cover.Log("blade " + Bare(m) + " from " + Bare(o) + ": piece " + g + " of " + pts.Count + " points, x " + pts.Min(p => p.X).ToString("0.00") + " to " + pts.Max(p => p.X).ToString("0.00") + ", " + h + " lie on it" + (B == null ? "" : ", at " + string.Join(" ", B.Select(z => z.ToString("0.000"))))); if (B != null && h > most && h >= 40 && h >= 0.25 * pts.Count && pts.Any(p => pts.Any(q => (p - q).Len > 0.35 * big))) { most = h; bestPiece = g; bestAt = B; } }
                if (bestAt == null) continue; Archive self = PlainSelf(); if (self == null) return; var raw = self.Meshes[Meshes.IndexOf(m)]; if (raw == null || Bare(raw) != Bare(m) || raw.LostSet == null || self.VertexData(raw) == null) continue; bladeAt = bestAt; bladeOf = o; his.T = his.T.Where(t => t.All(v => piece[v] == bestPiece)).ToList(); bladeSheet = his; try { Join(m, self, raw, new List<KeyValuePair<Archive, Mesh>>()); } finally { bladeAt = null; bladeOf = null; bladeSheet = null; }
            }
        }

        /// <summary>The ball that the file gives for a part: kept when the finished part fills it, so that its other detail levels are still found by it.</summary>
        static float[] Ball(float[] b, Knit.V3[] P)
        {
            if (b == null || !(b[3] > 1e-3f)) return null; double most = 0; foreach (var p in P) most = Math.Max(most, Gap(p.X - b[0], p.Y - b[1], p.Z - b[2])); return most > 1.03 * b[3] || most < 0.8 * b[3] ? null : (float[])b.Clone();
        }

        /// <summary>The list of triangles can be shifted against the points: every point is right and yet the triangles run across the part. Then they are much longer than those that the part has by now.</summary>
        bool Longer(Mesh m, Knit.V3[] P, List<int[]> tri)
        {
            byte* V = VertexData(m); uint* I = IndexData(m); if (!m.Intact || V == null || I == null || m.PosAt < 0 || m.IndexCount < 90 || tri.Count < 30) return false; Func<uint, Knit.V3> at = v => { float* f = (float*)(V + (long)v * m.Stride + m.PosAt); return new Knit.V3(f[0], f[1], f[2]); };
            double was = 0, now = 0; for (int i = 0; i + 2 < m.IndexCount; i += 3) { var a = at(I[i]); var b = at(I[i + 1]); var c = at(I[i + 2]); was += (a - b).Len + (b - c).Len + (c - a).Len; } was /= m.IndexCount / 3; int had = m.IndexCount / 3; var len = tri.Select(t => (P[t[0]] - P[t[1]]).Len + (P[t[1]] - P[t[2]]).Len + (P[t[2]] - P[t[0]]).Len).OrderBy(z => z).ToList(); int n = Math.Min(len.Count, had); now = len.Take(n).Sum() / n;   // those that were missing until now may be long ones
            if (Cover.Log != null) Cover.Log("join " + Bare(m) + ": edges " + (now / was).ToString("0.00") + " times as long as before"); return now > (had >= 0.99 * tri.Count ? 1.05 : 1.4) * was;
        }

        /// <summary>When more was cut out of the copy than its gaps show, all its points stand under wrong numbers, by the same step. The distances between neighbours tell the step.</summary>
        static int ShiftOf(Cover.Sheet mine, bool[] good, Cover.Sheet his, bool[] hg, double big)
        {
            int N = good.Length, best = 0; double top = 0, tol = 0.0004 * big; if (N > 6000) return 0; const int far = 5; var a = new double[N]; var b = new double[N]; for (int i = 0; i < N; i++) { a[i] = i + far < N && good[i] && good[i + far] ? (mine.P[i] - mine.P[i + far]).Len : -1; b[i] = i + far < N && hg[i] && hg[i + far] ? (his.P[i] - his.P[i + far]).Len : -1; }
            for (int d = -N + 20; d <= N - 20; d++)
            {
                int n = 0, same = 0; double way = 0; for (int i = Math.Max(0, d); i < Math.Min(N, N + d); i++) { if (a[i] < 0 || b[i - d] < 0) continue; n++; if (Math.Abs(a[i] - b[i - d]) > tol) continue; same++; way += Math.Min(a[i], 0.05 * big); }
                if (n < 20 || same < 0.9 * n || way < 0.2 * big) continue; if (d == 0) return 0; if (same > top) { top = same; best = d; }
            }
            return best;
        }

        /// <summary>The one move (no stretching) that puts the points of the copy on the points with the same numbers here.</summary>
        static double[] OneMove(Cover.Sheet mine, Cover.Sheet his, List<int> both, double big, out int same)
        {
            same = 0; double[] best = null; var rnd = new Random(7); double tol = 0.0006 * big; for (int go = 0; go < 300; go++)
            {
                int i = both[rnd.Next(both.Count)], j = both[rnd.Next(both.Count)], k = both[rnd.Next(both.Count)]; var u = mine.P[j] - mine.P[i]; var v = mine.P[k] - mine.P[i]; if (u.Len < 0.03 * big || v.Len < 0.01 * big || Math.Abs((his.P[j] - his.P[i]).Len - u.Len) > tol || Math.Abs((his.P[k] - his.P[i]).Len - v.Len) > tol) continue; var B = Axes(u, v); var H = Axes(his.P[j] - his.P[i], his.P[k] - his.P[i]); if (B == null || H == null) continue;
                var A = new double[12]; for (int y = 0; y < 3; y++) for (int x = 0; x < 3; x++) for (int n = 0; n < 3; n++) A[4 * y + x] += B[3 * n + y] * H[3 * n + x]; var c = Moved(A, his.P[i]); A[3] = mine.P[i].X - c.X; A[7] = mine.P[i].Y - c.Y; A[11] = mine.P[i].Z - c.Z; int hit = both.Count(q => (Moved(A, his.P[q]) - mine.P[q]).Len < tol); if (hit > same) { same = hit; best = A; }
            }
            return best;
        }

        void Join(Mesh m, Archive self, Mesh raw, List<KeyValuePair<Archive, Mesh>> from, bool mirror = false)
        {
            int T = raw.IndexCount / 3; var mine = Certain(self, raw); var good = Sane(raw, mine); Doubtful(mine.T.ToArray(), mine.P, good, raw.Sphere, Bare(m)); if (good.Count(z => z) < 12) return; var given = new HashSet<int>(); double big0 = raw.Sphere == null ? 1 : 2 * raw.Sphere[3]; var ruled = new HashSet<Mesh>(); var names = new List<string>(); int[] map = null; int sure = mine.T.Count;
            // first by the ruler: exact points with their own numbers
            foreach (var kv in from) { if (mirror || kv.Value.IndexCount != raw.IndexCount || kv.Value.VertexCount != raw.VertexCount) continue; int agree; var got = Ruler(mine, good, kv.Key, kv.Value, null, big0, out agree); if (agree <= 0.3 * good.Length) foreach (var A0 in Ends(mine, good, kv.Key, kv.Value, big0)) { int ag; var g2 = Ruler(mine, good, kv.Key, kv.Value, A0, big0, out ag); if (ag > agree) { agree = ag; got = g2; if (ag > 0.3 * good.Length) break; } foreach (int v in g2) if (!good[v]) mine.P[v] = new Knit.V3(0, 0, 0); } if (agree <= 0.3 * good.Length) { foreach (int v in got) { mine.P[v] = new Knit.V3(0, 0, 0); } continue; } if (agree > 0.3 * good.Length) ruled.Add(kv.Value); if (got.Count == 0) continue; { var g = new bool[good.Length]; foreach (int v in got) g[v] = true; Outside(raw, mine, g); got.RemoveWhere(v => !g[v]); } foreach (int v in got) good[v] = true; given.UnionWith(got); names.Add(Bare(kv.Value).Replace("shape", "")); }
            // a copy at the same place whose numbers are shifted behind its gaps: with the right numbers it gives its points, when all that both have agree
            if (!mirror) foreach (var kv in from)
            {
                var o = kv.Value; if (ruled.Contains(o) || o.Gaps == 0 || o.IndexCount != raw.IndexCount || o.VertexCount != raw.VertexCount || raw.Sphere == null || o.Sphere == null || !Enumerable.Range(0, 4).All(k => Math.Abs(raw.Sphere[k] - o.Sphere[k]) < 0.0005 * big0) || good.All(z => z)) continue; var his = Certain(kv.Key, o); var hg = Sane(o, his); var fresh = Renumber(his, hg, kv.Key.IndexData(o), T, null, big0, "the copy at the same place"); if (fresh == null) continue; his = Sorted(his, fresh, kv.Key.IndexData(o), T, o.Harm == null ? null : o.Harm.Ranges, out hg);
                var both = Enumerable.Range(0, good.Length).Where(i => good[i] && hg[i]).ToList(); int same = both.Count(i => (mine.P[i] - his.P[i]).Len < 0.0005 * big0); if (Cover.Log != null) Cover.Log("same place " + Bare(m) + " and " + Bare(o) + ": " + same + " of " + both.Count + " agree, " + hg.Count(z => z) + " there"); if (same < 5 || same < both.Count) continue;
                for (int i = 0; i < good.Length; i++) if (!good[i] && hg[i]) { mine.P[i] = his.P[i]; mine.D[i] = Math.Abs(his.D[i].Len - 1) < 0.05 ? his.D[i] : new Knit.V3(0, 0, 0); good[i] = true; given.Add(i); } ruled.Add(o); names.Add(Bare(o).Replace("shape", ""));
            }
            // the same part with other axes: points with the same number in both must all lie on each other after one move
            if (!mirror) foreach (var kv in from)
            {
                var o = kv.Value; if (ruled.Contains(o) || o.IndexCount != raw.IndexCount || o.VertexCount != raw.VertexCount || good.All(z => z)) continue; var his = Certain(kv.Key, o); var hg = Sane(o, his); int by = o.Gaps == 0 ? 0 : ShiftOf(mine, good, his, hg, big0); if (Cover.Log != null && by != 0) Cover.Log("same numbers " + Bare(m) + " and " + Bare(o) + ": the numbers there are shifted by " + by);
                if (by != 0) { int n = good.Length; var P2 = new Knit.V3[n]; var D2 = new Knit.V3[n]; var g2 = new bool[n]; for (int i = 0; i < n; i++) { int j = i - by; if (j < 0 || j >= n) continue; P2[i] = his.P[j]; D2[i] = his.D[j]; g2[i] = hg[j]; } his = new Cover.Sheet { P = P2, D = D2 }; hg = g2; }
                var both = Enumerable.Range(0, good.Length).Where(i => good[i] && hg[i] && !given.Contains(i)).ToList(); if (both.Count < 20) continue;
                int same; var A = OneMove(mine, his, both, big0, out same); if (Cover.Log != null) Cover.Log("same numbers " + Bare(m) + " and " + Bare(o) + ": " + same + " of " + both.Count + " agree, " + hg.Count(z => z) + " there"); if (A == null || same < 20 || same < 0.5 * both.Count) continue;
                if (same < both.Count)
                {   // run by run: one in which a shared point lies elsewhere has shifted numbers and is left out, also one that shares nothing
                    double near0 = 0.0006 * big0; int kept = 0; for (int i = 0; i < hg.Length; i++) { if (!hg[i]) continue; int e = i; while (e + 1 < hg.Length && hg[e + 1]) e++; int on = 0, off = 0; for (int j = i; j <= e; j++) if (good[j] && !given.Contains(j)) { if ((Moved(A, his.P[j]) - mine.P[j]).Len < near0) on++; else off++; } if (on < 4 || off > 0.03 * on) for (int j = i; j <= e; j++) hg[j] = false; else kept += e - i + 1; i = e; } if (Cover.Log != null) Cover.Log("same numbers " + Bare(m) + ": " + kept + " points in runs that agree"); if (kept == 0) continue;
                }
                for (int i = 0; i < good.Length; i++) if (!good[i] && hg[i]) { mine.P[i] = Moved(A, his.P[i]); mine.D[i] = Math.Abs(his.D[i].Len - 1) < 0.05 ? Turned(A, his.D[i]) : new Knit.V3(0, 0, 0); good[i] = true; given.Add(i); } ruled.Add(o); names.Add(Bare(o).Replace("shape", ""));
            }
            Odd(mine, good, given, self.IndexData(raw), T, big0, Bare(m));
            // then by the order of the triangles: corner for corner the same point, also when the points are numbered in another way
            if (!mirror) foreach (var kv in from) { if (ruled.Contains(kv.Value) || kv.Value.IndexCount != raw.IndexCount || kv.Value.VertexCount == raw.VertexCount) continue; int open = good.Count(z => !z), n = ByOrder(mine, good, given, self, raw, kv.Key, kv.Value, big0, Bare(m)); if (n < 0) continue; if (good.Count(z => !z) < 0.6 * open || kv.Value.Gaps == 0) ruled.Add(kv.Value); if (n > 0) names.Add(Bare(kv.Value).Replace("shape", "")); if (good.All(z => z)) break; }
            Action settle = () =>
            {
                uint* ix = self.IndexData(raw), other = null; var ranges = raw.Harm == null ? null : raw.Harm.Ranges; { var clean = from.Where(z => ruled.Contains(z.Value) && z.Value.Gaps == 0 && z.Value.IndexCount == raw.IndexCount && z.Value.VertexCount == raw.VertexCount).ToList(); if (clean.Count > 0) { ix = clean[0].Key.IndexData(clean[0].Value); ranges = null; } } if (ranges != null && ranges.Count > 0) { var o = from.Where(z => z.Value.IndexCount == raw.IndexCount && z.Value.VertexCount == raw.VertexCount && (z.Value.Harm == null || z.Value.Harm.Ranges.Count == 0)).ToList(); if (o.Count > 0) other = o[0].Key.IndexData(o[0].Value); }
                var l = new List<int[]>(); for (int t = 0; t < T; t++) { uint* w1 = ix; if (ranges != null && ranges.Any(r => 3 * t + 2 >= r[0] && 3 * t < r[1])) { if (other == null) continue; w1 = other; } int a = (int)w1[3 * t], b = (int)w1[3 * t + 1], c = (int)w1[3 * t + 2]; if (a < 0 || b < 0 || c < 0 || a >= good.Length || b >= good.Length || c >= good.Length || a == b || b == c || a == c || !good[a] || !good[b] || !good[c]) continue; l.Add(new[] { a, b, c }); } mine.T = l;
                // directions the copy does not store come from the faces
                bool turn = Bare(m).Contains("wiper"); /* the copy in the cockpit file can store them the other way round */ var sum = new Dictionary<int, Knit.V3>(); foreach (var t in l) { if (!t.Any(v => given.Contains(v) && (turn || mine.D[v].Len < 0.5))) continue; var f = Face(new[] { mine.P[t[0]], mine.P[t[1]], mine.P[t[2]] }); for (int k = 0; k < 3; k++) { int v = t[k]; if (given.Contains(v) && (turn || mine.D[v].Len < 0.5)) { Knit.V3 z, e1 = mine.P[t[(k + 1) % 3]] - mine.P[v], e2 = mine.P[t[(k + 2) % 3]] - mine.P[v]; double el = e1.Len * e2.Len; double wide = el < 1e-14 ? 0 : Math.Acos(Math.Max(-1, Math.Min(1, (e1.X * e2.X + e1.Y * e2.Y + e1.Z * e2.Z) / el))); sum.TryGetValue(v, out z); sum[v] = z + f.By(wide); } } } foreach (var kv in sum) if (mine.D[kv.Key].Len < 0.5 || mine.D[kv.Key].X * kv.Value.X + mine.D[kv.Key].Y * kv.Value.Y + mine.D[kv.Key].Z * kv.Value.Z < 0.2 * kv.Value.Len) mine.D[kv.Key] = kv.Value.Len > 1e-9 ? kv.Value.By(1 / kv.Value.Len) : new Knit.V3(0, 1, 0); foreach (int v in given) if (mine.D[v].Len < 0.5) mine.D[v] = new Knit.V3(0, 1, 0);
                if (Cover.Log != null) Cover.Log("join " + Bare(m) + ": " + given.Count + " points by the ruler, " + l.Count + " of " + T + " triangles, still lost " + good.Count(z => !z));
            }; if (given.Count > 0) settle(); uint[] fullList = null; if (raw.Harm != null && raw.Harm.Ranges.Count > 0) { var o = from.Where(z => z.Value.IndexCount == raw.IndexCount && z.Value.VertexCount == raw.VertexCount && (z.Value.Harm == null || z.Value.Harm.Ranges.Count == 0)).ToList(); if (o.Count > 0) { fullList = new uint[3 * T]; uint* w0 = self.IndexData(raw), w2 = o[0].Key.IndexData(o[0].Value); for (int i = 0; i < 3 * T; i++) { int t = i / 3; fullList[i] = raw.Harm.Ranges.Any(r => 3 * t + 2 >= r[0] && 3 * t < r[1]) ? w2[i] : w0[i]; } } } ruledPoints[m] = new Known { Ix = fullList, P = (Knit.V3[])mine.P.Clone(), D = (Knit.V3[])mine.D.Clone(), Good = (bool[])good.Clone(), Given = new HashSet<int>(given) };
            bool byPlace = !mirror && (from.Any(z => z.Value.VertexCount != raw.VertexCount) || Bare(m).Contains("wiper")); if (!mirror && !byPlace && given.Count == 0 && bladeAt == null) return; var src = new List<Laid> { new Laid { S = mine, Good = good, At = mine.P, Dir = mine.D, From = -1 } }; double big = raw.Sphere != null && raw.Sphere[3] > 1e-3f && raw.Sphere[3] < 50 ? 2 * raw.Sphere[3] : 0; if (big == 0) { Knit.V3 a = mine.P[Array.IndexOf(good, true)]; for (int i = 0; i < good.Length; i++) if (good[i]) big = Math.Max(big, (mine.P[i] - a).Len); }
            int now = 0; if (bladeAt != null) { src.Add(Lay(bladeSheet, Enumerable.Repeat(true, bladeSheet.P.Length).ToArray(), bladeAt, 0)); names.Add("the blade of " + Bare(bladeOf).Replace("shape", ""));
                // small rests of the old blade that hang in the air beside the new one
                var bit = Pieces(mine, big); var air = new HashSet<int>(); var ptsOf = mine.T.SelectMany(t => t).Distinct().GroupBy(v => bit[v]).ToDictionary(g => g.Key, g => g.Select(v => mine.P[v]).ToList()); foreach (int g in ptsOf.Keys) if (mine.T.Count(t => bit[t[0]] == g) <= 30) air.Add(g); Func<List<Knit.V3>, IEnumerable<Knit.V3>, double, bool> meets = (x, y, d) => y.Any(q => x.Any(p => (p - q).Len < d)); foreach (int g in air.ToList()) if (meets(ptsOf[g], src[1].At, 0.01 * big)) air.Remove(g); for (bool more = true; more;) { more = false; foreach (int g in air.ToList()) if (ptsOf.Keys.Any(z => !air.Contains(z) && meets(ptsOf[g], ptsOf[z], 0.02 * big))) { air.Remove(g); more = true; } } // the end cap of the old blade stands further out: the new blade is drawn out to it
                foreach (var kv in ptsOf) { var c = kv.Value; Func<List<Knit.V3>, Knit.V3> mean = z => { var q = new Knit.V3(0, 0, 0); foreach (var p in z) q = q + p; return q.By(1.0 / z.Count); }; var at = src[1].At; var used = bladeSheet.T.SelectMany(z => z).Distinct().ToList(); if (c.Max(p => (p - c[0]).Len) > 0.05 * big || c.Min(p => used.Min(i => (p - at[i]).Len)) < 0.02 * big) continue; var end = mean(c); var from0 = mean(used.Select(i => at[i]).ToList()); var u = end - from0; double far = u.Len; u = u.By(1 / far); Func<Knit.V3, double> on = p => { var q = p - from0; return q.X * u.X + q.Y * u.Y + q.Z * u.Z; }; double s1 = used.Max(i => on(at[i])), s0 = 0.12 * big; if (far < 0.25 * big || s1 < 0.2 * big || s1 > far + 0.02 * big || far > 1.8 * s1) continue; var cap = used.Where(i => on(at[i]) > s1 - 0.03 * big).ToList(); var move = end - mean(cap.Select(i => at[i]).ToList()); foreach (int i in used) { double z = (on(at[i]) - s0) / (s1 - 0.03 * big - s0); if (z > 0) at[i] = at[i] + move.By(Math.Min(1, z)); } mine.T = mine.T.Where(z => bit[z[0]] != kv.Key).ToList(); air.Remove(kv.Key); if (Cover.Log != null) Cover.Log("blade drawn out by " + move.Len.ToString("0.000")); }
                if (Cover.Log != null) Cover.Log("blade: " + air.Count + " loose rests left out"); mine.T = mine.T.Where(t => !air.Contains(bit[t[0]])).ToList(); }
            if (mirror)
            {
                var o = from[0].Value; var his = Plain(self, o); his.T = AllOf(self, o); for (int i = 0; i < his.P.Length; i++) { his.P[i] = new Knit.V3(-his.P[i].X, his.P[i].Y, his.P[i].Z); his.D[i] = new Knit.V3(-his.D[i].X, his.D[i].Y, his.D[i].Z); } his.T = his.T.Select(t => new[] { t[0], t[2], t[1] }).ToList(); var hg = Enumerable.Repeat(true, his.P.Length).ToArray();
                var same = new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 }; var pts = Enumerable.Range(0, good.Length).Where(i => good[i]).Select(i => mine.P[i]).ToList(); int hit = Meet(same, pts, his, Enumerable.Range(0, his.P.Length).ToList(), 0.004 * big, null); if (Cover.Log != null) Cover.Log("join " + Bare(m) + ": " + hit + " of " + pts.Count + " points on the mirrored " + Bare(o)); if (hit < 0.97 * pts.Count) return;
                src = new List<Laid> { Lay(his, hg, same, 0) }; names.Add(Bare(o).Replace("shape", "") + ", which is whole on the other side");
            }
            for (int d = 0; d < from.Count && byPlace; d++)
            {
                var y = from[d].Key; var o = from[d].Value; if (ruled.Contains(o) && o.Gaps > 0) continue; bool whole = o.Gaps == 0; var his = whole ? Plain(y, o) : Certain(y, o); if (whole) his.T = AllOf(y, o); var hg = Sane(o, his); if (!whole) { var fresh = Renumber(his, hg, y.IndexData(o), o.IndexCount / 3, null, o.Sphere != null ? 2 * o.Sphere[3] : big, "the copy"); if (fresh != null) his = Sorted(his, fresh, y.IndexData(o), o.IndexCount / 3, o.Harm == null ? null : o.Harm.Ranges, out hg); } if (his.T.Count < 8) continue; now = Union(src, big).Count; if (now >= T) break;
                double[] A = null; int hit, of; bool sameBall = raw.Sphere != null && o.Sphere != null && Enumerable.Range(0, 4).All(k => Math.Abs(raw.Sphere[k] - o.Sphere[k]) < 0.0005 * big);
                var tries = Tries(src, his, hg, big); if (sameBall) tries.Insert(0, new KeyValuePair<double[], int>(new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 }, -1));
                double left = hg.Count(z => z) / (double)hg.Length; A = BestOf(tries, src, his, hg, null, big, out hit, out of); if (Cover.Log != null) Cover.Log("join " + Bare(m) + " with " + Bare(o) + ": " + tries.Count + " tries, " + hit + " of " + of + " points, whole there " + whole + ", same ball " + sameBall);
                if (A != null && hit >= 12 && hit >= 0.72 * left * of || sameBall && hit < 12) { if (A == null || hit < 12) A = tries[0].Key; if (!whole && map == null && o.IndexCount == raw.IndexCount && o.VertexCount == raw.VertexCount && A != null && hit >= 12) { int agree; var got = Ruler(mine, good, y, o, A, big, out agree); if (agree > 0.3 * good.Length) { foreach (int v in got) good[v] = true; given.UnionWith(got); if (got.Count > 0) { settle(); names.Add(Bare(o).Replace("shape", "")); } continue; } } var laidOn = Lay(his, hg, A, d); if (!whole && map == null && given.Count == 0) { double e = 0.0008 * big; var close = new Dictionary<int, string>(); var known = new HashSet<string>(); var near = new Dictionary<string, Knit.V3>(); foreach (var t in his.T) known.Add(Three(Like(laidOn.At[t[0]], mine, good, big), Like(laidOn.At[t[1]], mine, good, big), Like(laidOn.At[t[2]], mine, good, big))); map = Renumber(mine, good, self.IndexData(raw), T, known, big, "this part"); if (map != null) { mine = Sorted(mine, map, self.IndexData(raw), T, raw.Harm == null ? null : raw.Harm.Ranges, out good); src[0] = new Laid { S = mine, Good = good, At = mine.P, Dir = mine.D, From = -1 }; } } src.Add(laidOn); names.Add(Bare(o).Replace("shape", "")); if (whole) { src.RemoveAll(z => z.From >= 0 && z.From != d); src = new List<Laid> { src[0], src[src.Count - 1] }; } continue; }
                if (!whole) continue;
                // piece by piece
                var piece = Pieces(his, big); int n = piece.Max() + 1; var put = new double[n][]; for (int g = 0; g < n; g++) { int gg = g; var own = tries.Where(t => t.Value >= 0 && piece[t.Value] == gg).ToList(); int h, f; var B = BestOf(own, src, his, hg, i => piece[i] == gg, big, out h, out f); int size = piece.Count(z => z == gg); if (Cover.Log != null) Cover.Log("  piece " + g + " of " + size + " points: " + own.Count + " tries, " + h + " lie on it"); if (B != null && h >= Math.Max(8, 0.2 * size)) put[g] = B; }
                if (put.All(z => z == null)) continue; for (int g = 0; g < n; g++) if (put[g] == null) { double near = 1e9; int like = -1; for (int i = 0; i < piece.Length; i++) if (piece[i] == g) for (int j = 0; j < piece.Length; j++) if (piece[j] >= 0 && piece[j] != g && put[piece[j]] != null && tries.Count > 0) { double z = (his.P[i] - his.P[j]).Len; if (z < near) { near = z; like = piece[j]; } } if (like >= 0) put[g] = (double[])put[like].Clone(); }
                var laid = new Laid { S = his, Good = hg, At = new Knit.V3[his.P.Length], Dir = new Knit.V3[his.P.Length], From = d }; for (int i = 0; i < his.P.Length; i++) { var B = piece[i] >= 0 ? put[piece[i]] : null; if (B == null) { laid.At[i] = his.P[i]; laid.Dir[i] = his.D[i]; continue; } laid.At[i] = Moved(B, his.P[i]); laid.Dir[i] = Turned(B, his.D[i]); }
                src = new List<Laid> { laid }; names.Clear(); names.Add(Bare(o).Replace("shape", "") + ", each piece laid on by itself"); now = T; break;
            }
            if (names.Count == 0) return; var all = Union(src, big); now = all.Count; bool done = now >= T - 1; int before = m.Intact ? m.IndexCount / 3 : 0; if (before > T + 2 && done && given.Count > 0 && Bare(m).Contains("wiper")) { if (Cover.Log != null) Cover.Log("join " + Bare(m) + ": the repair had put in " + before + ", more than the part has"); before = 0; } if (Cover.Log != null) Cover.Log("join " + Bare(m) + ": " + mine.T.Count + " own, " + now + " together of " + T + ", before " + before); if (!done && now < 0.85 * T || now < mine.T.Count) return; if (now < 0.97 * before && Bare(m).Contains("wiper")) return; if (now > T + 2 + 0.01 * T && before >= 0.9 * T && names.All(z => !z.Contains("piece laid"))) { if (Cover.Log != null) Cover.Log("join " + Bare(m) + ": more triangles than the part has, the copy does not fit"); { var had = src; clouds.Add(() => Cloud(m, had, big)); } return; } if (!done && !byPlace && T - now > 0.35 * (T - sure)) return;
            // write it with the points of this part where they are left
            var P = new List<Knit.V3>(); var D = new List<Knit.V3>(); var likes = new List<int>(); var own1 = new List<bool>(); var tri = new List<int[]>(); var number = new Dictionary<long, int>(); var keep = Enumerable.Range(0, good.Length).Where(i => good[i] && !given.Contains(i) && Math.Abs(mine.D[i].Len - 1) < 0.1).ToList(); if (keep.Count == 0) return;
            if (src.Count == 1 && src[0].From < 0) for (int i = 0; i < good.Length; i++) { number[(uint)i] = i; P.Add(mine.P[i]); D.Add(mine.D[i]); own1.Add(good[i] && !given.Contains(i)); if (own1[i]) { likes.Add(i); continue; } int like = keep[0]; if (good[i]) { double top = 1e9; foreach (int q in keep) { double z = (mine.P[q] - mine.P[i]).Len + 0.02 * big * (1 - (mine.D[q].X * mine.D[i].X + mine.D[q].Y * mine.D[i].Y + mine.D[q].Z * mine.D[i].Z)); if (z < top) { top = z; like = q; } } } else P[i] = mine.P[like]; likes.Add(like); }
            foreach (var t in all) { var r = new int[3]; for (int k = 0; k < 3; k++) { long id = (long)t[0] << 32 | (uint)t[k + 1]; int v; if (!number.TryGetValue(id, out v)) { var L = src[t[0]]; number[id] = v = P.Count; int i = t[k + 1]; bool me = L.From < 0 && !given.Contains(i); P.Add(L.At[i]); D.Add(L.Dir[i]); own1.Add(me); if (me) likes.Add(i); else { int like = keep[0]; double top = 1e9; foreach (int q in keep) { double z = (mine.P[q] - L.At[i]).Len + 0.02 * big * (1 - (mine.D[q].X * L.Dir[i].X + mine.D[q].Y * L.Dir[i].Y + mine.D[q].Z * L.Dir[i].Z)); if (z < top) { top = z; like = q; } } likes.Add(like); } } r[k] = v; } tri.Add(r); }
            // a point from the copy that stands on one of this part takes its exact place
            double tol = 0.0012 * big; for (int i = 0; i < P.Count; i++) if (!own1[i]) { double top = tol; int c = -1; foreach (int q in keep) { double z = (mine.P[q] - P[i]).Len; if (z < top) { top = z; c = q; } } if (c < 0) continue; P[i] = mine.P[c]; if (mine.D[likes[i]].X * D[i].X + mine.D[likes[i]].Y * D[i].Y + mine.D[likes[i]].Z * D[i].Z > 0.9 && (mine.P[likes[i]] - P[i]).Len < 1e-6) own1[i] = true; }
            var pa = P.ToArray(); if (before >= 0.95 * T && Longer(m, pa, tri) || before >= T && !Woven(m)) return; var da = D.ToArray(); var la = likes.ToArray(); double[] uv = raw.UvAt >= 0 ? Places(pa, da, la, own1.ToArray(), mine, keep, big) : null; int st = raw.Stride, N = pa.Length; byte* V = self.VertexData(raw); long vb = (long)N * st; var buf = new NativeBuffer(vb + 12L * tri.Count);
            for (int i = 0; i < N; i++)
            {
                byte* to = buf.Ptr + (long)i * st; NativeBuffer.Copy(V + (long)(map == null ? la[i] : map[la[i]]) * st, to, st); float* f = (float*)(to + raw.PosAt); f[0] = (float)pa[i].X; f[1] = (float)pa[i].Y; f[2] = (float)pa[i].Z; if (raw.NormalAt >= 0 && !own1[i]) { f = (float*)(to + raw.NormalAt); f[0] = (float)da[i].X; f[1] = (float)da[i].Y; f[2] = (float)da[i].Z; }
                if (uv != null && !own1[i]) { if (raw.UvHalf) { ushort* h = (ushort*)(to + raw.UvAt); h[0] = ToHalf((float)uv[2 * i]); h[1] = ToHalf((float)(1 - uv[2 * i + 1])); } else { f = (float*)(to + raw.UvAt); f[0] = (float)uv[2 * i]; f[1] = (float)(1 - uv[2 * i + 1]); } }
            }
            uint* w = (uint*)(buf.Ptr + vb); foreach (var t in tri) foreach (int v in t) *w++ = (uint)v; double x0 = pa.Min(p => p.X), x1 = pa.Max(p => p.X), y0 = pa.Min(p => p.Y), y1 = pa.Max(p => p.Y), z0 = pa.Min(p => p.Z), z1 = pa.Max(p => p.Z); if (m.Own != null) m.Own.Dispose(); m.Own = buf; m.Stride = st; m.PosAt = raw.PosAt; m.NormalAt = raw.NormalAt; m.UvAt = raw.UvAt; m.UvHalf = raw.UvHalf; m.VertexCount = N; m.IndexCount = 3 * tri.Count; m.LostSet = null; m.Shaky = null; m.Rebuilt = null; m.Harm = null; m.Intact = true; m.Problem = null; m.Guessed = 0; m.Stored = T; m.LostTriangles = Math.Max(0, T - now); m.Whole = m.Exact = done; m.Sphere = Ball(raw.Sphere, pa) ?? new[] { (float)(x0 + x1) / 2, (float)(y0 + y1) / 2, (float)(z0 + z1) / 2, (float)Gap(x1 - x0, y1 - y0, z1 - z0) / 2 }; extra.Remove(m); copied.Add(m);
            m.Note = (done ? "made whole" : "joined, " + now + " of " + T + " triangles,") + " from both copies of the part: " + string.Join(", ", names.Distinct());
        }

        static Knit.V3 Turned(double[] a, Knit.V3 n) { var e = new Knit.V3(a[0] * n.X + a[1] * n.Y + a[2] * n.Z, a[4] * n.X + a[5] * n.Y + a[6] * n.Z, a[8] * n.X + a[9] * n.Y + a[10] * n.Z); double l = e.Len; return l > 1e-12 ? e.By(1 / l) : n; }
        static Laid Lay(Cover.Sheet his, bool[] hg, double[] A, int from) { return new Laid { S = his, Good = hg, At = his.P.Select(p => Moved(A, p)).ToArray(), Dir = his.D.Select(n => Turned(A, n)).ToArray(), From = from }; }

        /// <summary>The triangles of all copies, each surface once. A square can be cut along the other diagonal in the copy: where the copy covers
        /// a place that is open here, its triangles go in, and those of this part that they cover go out.</summary>
        static List<int[]> Union(List<Laid> src, double big)
        {
            var r = new List<int[]>(); foreach (var t in src[0].S.T) r.Add(new[] { 0, t[0], t[1], t[2] }); if (src.Count == 1) return r; double tol = 0.0016 * big;
            Func<int[], Knit.V3[]> at = t => new[] { src[t[0]].At[t[1]], src[t[0]].At[t[2]], src[t[0]].At[t[3]] };
            for (int s = 1; s < src.Count; s++)
            {
                var L = src[s]; var add = L.S.T.Where(t => L.Good[t[0]] && L.Good[t[1]] && L.Good[t[2]]).Select(t => new[] { s, t[0], t[1], t[2] }).ToList(); var A = r.Select(at).ToArray(); var B = add.Select(at).ToArray(); var nA = A.Select(Face).ToArray(); var nB = B.Select(Face).ToArray();
                // which ones lie on each other
                double cell = 0.03 * big; var grid = new Dictionary<long, List<int>>(Mix.It); Func<long, long, long, long> key = (i, j, k) => i * 73856093L ^ j * 19349663L ^ k * 83492791L; Action<Knit.V3[], Action<long>> cells = (q, go) => { long x0 = (long)Math.Floor((Math.Min(q[0].X, Math.Min(q[1].X, q[2].X)) - tol) / cell), x1 = (long)Math.Floor((Math.Max(q[0].X, Math.Max(q[1].X, q[2].X)) + tol) / cell), y0 = (long)Math.Floor((Math.Min(q[0].Y, Math.Min(q[1].Y, q[2].Y)) - tol) / cell), y1 = (long)Math.Floor((Math.Max(q[0].Y, Math.Max(q[1].Y, q[2].Y)) + tol) / cell), z0 = (long)Math.Floor((Math.Min(q[0].Z, Math.Min(q[1].Z, q[2].Z)) - tol) / cell), z1 = (long)Math.Floor((Math.Max(q[0].Z, Math.Max(q[1].Z, q[2].Z)) + tol) / cell); for (long i = x0; i <= x1; i++) for (long j = y0; j <= y1; j++) for (long k = z0; k <= z1; k++) go(key(i, j, k)); };
                for (int i = 0; i < A.Length; i++) { int ii = i; cells(A[i], k => { List<int> l; if (!grid.TryGetValue(k, out l)) grid[k] = l = new List<int>(4); l.Add(ii); }); }
                var onA = new List<int>[B.Length]; var onB = new List<int>[A.Length]; for (int i = 0; i < A.Length; i++) onB[i] = new List<int>();
                for (int b = 0; b < B.Length; b++) { var l = onA[b] = new List<int>(); var seen = new HashSet<int>(); int bb = b; cells(B[b], k => { List<int> c; if (grid.TryGetValue(k, out c)) foreach (int i in c) if (seen.Add(i) && nB[bb].X * nA[i].X + nB[bb].Y * nA[i].Y + nB[bb].Z * nA[i].Z > 0.8 && (Inner.Any(w => In(Mid(B[bb], w), A[i], nA[i], tol)) || Inner.Any(w => In(Mid(A[i], w), B[bb], nB[bb], tol)))) { l.Add(i); onB[i].Add(bb); } }); }
                Func<int, bool> closed = b => Inner.All(w => { var p = Mid(B[b], w); return onA[b].Any(i => In(p, A[i], nA[i], tol)); }), covered = i => Inner.All(w => { var p = Mid(A[i], w); return onB[i].Any(b => In(p, B[b], nB[b], tol)); });
                var take = new bool[B.Length]; var drop = new bool[A.Length]; var todo = new Queue<int>(); for (int b = 0; b < B.Length; b++) if (!closed(b)) { take[b] = true; todo.Enqueue(b); }
                while (todo.Count > 0) { int b = todo.Dequeue(); foreach (int i in onA[b]) { if (drop[i]) continue; if (!covered(i)) continue; drop[i] = true; foreach (int c in onB[i]) if (!take[c]) { take[c] = true; todo.Enqueue(c); } } }
                // one that is still half covered by what stays would lie double there: it goes in only when most of it is open
                r = r.Where((t, i) => !drop[i]).Concat(add.Where((t, b) => take[b] && Inner.Count(w => { var p = Mid(B[b], w); return onA[b].Any(i => !drop[i] && In(p, A[i], nA[i], tol)); }) <= Inner.Length / 2)).ToList();
                if (Cover.Log != null) Cover.Log("  union: here " + A.Length + ", copy " + B.Length + ", taken " + take.Count(z => z) + ", exchanged " + drop.Count(z => z) + ", together " + r.Count);
            }
            return r;
        }
        static readonly double[][] Inner = { new[] { 0.34, 0.33, 0.33 }, new[] { 0.8, 0.1, 0.1 }, new[] { 0.1, 0.8, 0.1 }, new[] { 0.1, 0.1, 0.8 }, new[] { 0.46, 0.46, 0.08 }, new[] { 0.46, 0.08, 0.46 }, new[] { 0.08, 0.46, 0.46 } };
        static Knit.V3 Mid(Knit.V3[] t, double[] w) { return t[0].By(w[0]) + t[1].By(w[1]) + t[2].By(w[2]); }
        static Knit.V3 Face(Knit.V3[] t) { var u = t[1] - t[0]; var v = t[2] - t[0]; var n = new Knit.V3(u.Y * v.Z - u.Z * v.Y, u.Z * v.X - u.X * v.Z, u.X * v.Y - u.Y * v.X); double l = n.Len; return l > 1e-16 ? n.By(1 / l) : n; }
        static bool In(Knit.V3 p, Knit.V3[] t, Knit.V3 n, double tol) { return Cover.FarT(p, t[0], t[1], t[2]) < tol; }
        static string Like(Knit.V3 p, Cover.Sheet mine, bool[] good, double big) { double top = 0.0016 * big; int c = -1; for (int i = 0; i < good.Length; i++) if (good[i]) { double z = Math.Abs(mine.P[i].X - p.X) + Math.Abs(mine.P[i].Y - p.Y) + Math.Abs(mine.P[i].Z - p.Z); if (z < top) { top = z; c = i; } } return Spot(c < 0 ? p : mine.P[c], 0.0008 * big); }

        /// <summary>Loose pieces: points that hang together by triangles or stand at the same place.</summary>
        static int[] Pieces(Cover.Sheet s, double big)
        {
            int n = s.P.Length; var up = Enumerable.Range(0, n).ToArray(); Func<int, int> root = null; root = i => { while (up[i] != i) { up[i] = up[up[i]]; i = up[i]; } return i; }; var at = new Dictionary<string, int>(); double e = 0.0002 * big; for (int i = 0; i < n; i++) { string k = Math.Round(s.P[i].X / e) + " " + Math.Round(s.P[i].Y / e) + " " + Math.Round(s.P[i].Z / e); int o; if (at.TryGetValue(k, out o)) up[root(i)] = root(o); else at[k] = i; } var used = new bool[n]; foreach (var t in s.T) { up[root(t[0])] = root(t[1]); up[root(t[0])] = root(t[2]); used[t[0]] = used[t[1]] = used[t[2]] = true; }
            var nr = new Dictionary<int, int>(); var r = new int[n]; for (int i = 0; i < n; i++) { if (!used[i]) { r[i] = -1; continue; } int q = root(i), v; if (!nr.TryGetValue(q, out v)) nr[q] = v = nr.Count; r[i] = v; } return r;
        }

        /// <summary>Runs of points with the same distances between them, here and in the copy, say how the copy may lie.</summary>
        static List<KeyValuePair<double[], int>> Tries(List<Laid> src, Cover.Sheet his, bool[] hg, double big)
        {
            const int L = 8; int N = his.P.Length; var r = new List<KeyValuePair<double[], int>>(); double hb = 0; int f0 = Array.IndexOf(hg, true); if (f0 < 0) return r; for (int i = 0; i < N; i++) if (hg[i]) hb = Math.Max(hb, (his.P[i] - his.P[f0]).Len); if (hb < 1e-6) return r;
            var ok = new bool[N]; var d2 = new double[N, L]; for (int e = 0; e + L <= N; e++) { bool g = true; for (int k = 0; k < L; k++) g &= hg[e + k]; ok[e] = g; if (g) for (int k = 1; k < L; k++) d2[e, k] = (his.P[e + k] - his.P[e]).Len; }
            foreach (var s in src)
            {
                var runs = new List<int>(); for (int i = 0; i + L <= s.At.Length; i++) { bool g = true; double far = 0; for (int k = 0; k < L; k++) { g &= s.Good[i + k]; far = Math.Max(far, (s.At[i + k] - s.At[i]).Len); } if (g && far > 0.012 * big) runs.Add(i); } int step = Math.Max(1, runs.Count / 260);
                for (int q = 0; q < runs.Count; q += step)
                {
                    int i = runs[q]; var d1 = new double[L]; double sum = 0, far = 0; for (int k = 1; k < L; k++) { d1[k] = (s.At[i + k] - s.At[i]).Len; sum += d1[k]; far = Math.Max(far, d1[k]); }
                    int found = 0; for (int e = 0; e + L <= N && found < 6; e++)
                    {
                        if (!ok[e]) continue; double t = 0; for (int k = 1; k < L; k++) t += d2[e, k]; if (t < 1e-7) continue; double z = sum / t; if (z * hb < 0.4 * big || z * hb > 2.5 * big) continue; bool no = false; double slip = 0.012 * far + 0.0002 * big; for (int k = 1; k < L && !no; k++) no = Math.Abs(d1[k] - z * d2[e, k]) > slip; for (int k = 2; k < L && !no; k++) no = Math.Abs((s.At[i + k] - s.At[i + 1]).Len - z * (his.P[e + k] - his.P[e + 1]).Len) > slip; if (no) continue;
                        // the widest corner of the run gives the turn
                        int a = 1, b = -1; double top = 0; for (int k = 1; k < L; k++) if (d1[k] > d1[a]) a = k; for (int k = 1; k < L; k++) { if (k == a) continue; var u = s.At[i + a] - s.At[i]; var v = s.At[i + k] - s.At[i]; double area = new Knit.V3(u.Y * v.Z - u.Z * v.Y, u.Z * v.X - u.X * v.Z, u.X * v.Y - u.Y * v.X).Len; if (area > top) { top = area; b = k; } } if (b < 0 || top < 0.05 * d1[a] * d1[a]) continue;
                        var B = Axes(s.At[i + a] - s.At[i], s.At[i + b] - s.At[i]); var H = Axes(his.P[e + a] - his.P[e], his.P[e + b] - his.P[e]); if (B == null || H == null) continue; var A = new double[12]; for (int y = 0; y < 3; y++) for (int x = 0; x < 3; x++) for (int n = 0; n < 3; n++) A[4 * y + x] += z * B[3 * n + y] * H[3 * n + x]; var c = Moved(A, his.P[e]); A[3] = s.At[i].X - c.X; A[7] = s.At[i].Y - c.Y; A[11] = s.At[i].Z - c.Z; bool off = false; for (int k = 0; k < L; k++) off |= (Moved(A, his.P[e + k]) - s.At[i + k]).Len > 2 * slip + 0.0005 * big; if (off) continue; r.Add(new KeyValuePair<double[], int>(A, e)); found++;
                    }
                }
            }
            return r;
        }

        /// <summary>The try with the most good points of this part on points of the copy, then settled with all of them.</summary>
        static double[] BestOf(List<KeyValuePair<double[], int>> tries, List<Laid> src, Cover.Sheet his, bool[] hg, Func<int, bool> only, double big, out int most, out int of)
        {
            most = 0; var pts = new List<Knit.V3>(); var dir = new List<Knit.V3>(); foreach (var s in src) for (int i = 0; i < s.At.Length; i++) if (s.Good[i]) { pts.Add(s.At[i]); dir.Add(s.Dir[i]); } of = pts.Count; if (tries.Count == 0) return null; var there = Enumerable.Range(0, his.P.Length).Where(i => hg[i] && (only == null || only(i))).ToList(); if (there.Count == 0) return null; double[] best = null; int step = Math.Max(1, tries.Count / 90);
            for (int q = 0; q < tries.Count; q += step) { int h = Meet(tries[q].Key, pts, his, there, 0.004 * big, null); if (h > most) { most = h; best = tries[q].Key; } }
            for (int turn = 0; turn < 4 && best != null; turn++)
            {
                double tol = turn == 0 ? 0.006 * big : 0.002 * big; var pairs = new List<int[]>(); int was = Meet(best, pts, his, there, tol, pairs); if (pairs.Count < 14) break; var a = new Cover.Sheet { P = pts.ToArray(), D = dir.ToArray() }; var A = AffineOf(his, a, pairs, 0.1 * big); if (A == null) break; double sx = new Knit.V3(A[0], A[4], A[8]).Len, sy = new Knit.V3(A[1], A[5], A[9]).Len, sz = new Knit.V3(A[2], A[6], A[10]).Len, lo = Math.Min(sx, Math.Min(sy, sz)), hi = Math.Max(sx, Math.Max(sy, sz)); if (hi > 1.06 * lo) break; if (Meet(A, pts, his, there, tol, null) >= was) best = A; else break;
            }
            if (best != null) most = Meet(best, pts, his, there, 0.002 * big, null); return best;
        }
        static int Meet(double[] A, List<Knit.V3> pts, Cover.Sheet his, List<int> there, double tol, List<int[]> pairs)
        {
            double cell = 2 * tol; var grid = new Dictionary<long, List<int>>(Mix.It); Func<double, double, double, long> spot = (X, Y, Z) => (long)Math.Floor(X / cell) * 73856093L ^ (long)Math.Floor(Y / cell) * 19349663L ^ (long)Math.Floor(Z / cell) * 83492791L; var at = new Knit.V3[his.P.Length]; foreach (int i in there) { var p = at[i] = Moved(A, his.P[i]); long k = spot(p.X, p.Y, p.Z); List<int> l; if (!grid.TryGetValue(k, out l)) grid[k] = l = new List<int>(2); l.Add(i); }
            int hit = 0; for (int i = 0; i < pts.Count; i++) { var p = pts[i]; double top = tol; int c = -1; for (int q = 0; q < 8; q++) { List<int> l; if (grid.TryGetValue(spot(p.X + ((q & 1) == 0 ? -tol : tol), p.Y + ((q & 2) == 0 ? -tol : tol), p.Z + ((q & 4) == 0 ? -tol : tol)), out l)) foreach (int e in l) { double z = (at[e] - p).Len; if (z < top) { top = z; c = e; } } } if (c < 0) continue; hit++; if (pairs != null) pairs.Add(new[] { i, c }); } return hit;
        }
    }
}
