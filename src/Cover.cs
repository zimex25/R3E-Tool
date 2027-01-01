// Places where the points themselves are lost. The same surface often exists once more: on the other half of the part, on the part of
// the other side, in another detail level or in a sister car. It is laid over the damaged part, and what the damaged part does not have
// is taken from it: joined to the points that are still there, with new points in between.
using System;
using System.Collections.Generic;
using System.Linq;
using V3 = R3E.Knit.V3;

namespace R3E
{
    internal sealed unsafe class Cover
    {
        /// <summary>A surface with its points: place, direction, picture place.</summary>
        public sealed class Sheet { public V3[] P, D; public double[] U, W; public List<int[]> T = new List<int[]>(); public bool HasUv; }
        public sealed class Fresh { public int Like; public V3 P, D; public double U, W; }
        static double Dot(V3 a, V3 b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
        static V3 Cross(V3 a, V3 b) { return new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X); }
        static V3 Unit(V3 a) { double l = a.Len; return l < 1e-12 ? a : a.By(1 / l); }
        static long Cell(long a, long b, long c) { return a * 73856093L ^ b * 19349663L ^ c * 83492791L; }

        readonly Sheet m; readonly bool[] bad, hurt, used, rim; readonly double size; V3 low, high; readonly double side; public readonly List<Fresh> Points = new List<Fresh>(); public readonly List<int[]> Added = new List<int[]>(); public static Action<string> Log; public static double Near = 0.85, Least = 0.65; public double Agreed;
        public static Sheet Read(int n, Func<int, float[]> point, bool uv, uint* ix, int T)
        {
            var s = new Sheet { P = new V3[n], D = new V3[n], U = new double[n], W = new double[n], HasUv = uv }; for (int i = 0; i < n; i++) { var f = point(i); s.P[i] = new V3(f[0], f[1], f[2]); s.D[i] = new V3(f[3], f[4], f[5]); s.U[i] = f[6]; s.W[i] = f[7]; if (!(s.P[i].Len < 1000)) s.P[i] = new V3(0, 0, 0); if (!(s.D[i].Len < 2)) s.D[i] = new V3(0, 0, 0); }
            for (int t = 0; t < T; t++) { int a = (int)ix[3 * t], b = (int)ix[3 * t + 1], c = (int)ix[3 * t + 2]; if (a < n && b < n && c < n && a != b && b != c && a != c) s.T.Add(new[] { a, b, c }); } return s;
        }
        public static double Winding(Sheet s) { double z = 0; foreach (var t in s.T) { var f = Cross(s.P[t[1]] - s.P[t[0]], s.P[t[2]] - s.P[t[0]]); double l = f.Len; if (l > 1e-12) z += Math.Sign(Dot(f, s.D[t[0]] + s.D[t[1]] + s.D[t[2]])); } return z >= 0 ? 1 : -1; }

        public Cover(Sheet sheet, ICollection<int> broken)
        {
            m = sheet; int n = m.P.Length; bad = new bool[n]; hurt = new bool[n]; used = new bool[n]; rim = new bool[n]; foreach (int i in broken) if (i >= 0 && i < n) bad[i] = true; foreach (var t in m.T) used[t[0]] = used[t[1]] = used[t[2]] = true;
            for (int i = 0; i < n; i++) if (bad[i] || !used[i]) for (int j = Math.Max(0, i - 40); j <= Math.Min(n - 1, i + 40); j++) hurt[j] = true; low = new V3(1e9, 1e9, 1e9); high = new V3(-1e9, -1e9, -1e9);
            for (int i = 0; i < n; i++) if (used[i]) { var p = m.P[i]; low = new V3(Math.Min(low.X, p.X), Math.Min(low.Y, p.Y), Math.Min(low.Z, p.Z)); high = new V3(Math.Max(high.X, p.X), Math.Max(high.Y, p.Y), Math.Max(high.Z, p.Z)); } if (m.T.Count == 0) for (int i = 0; i < n; i++) if (!bad[i] && m.P[i].Len > 1e-6 && m.D[i].Len > 0.5) { var p = m.P[i]; low = new V3(Math.Min(low.X, p.X), Math.Min(low.Y, p.Y), Math.Min(low.Z, p.Z)); high = new V3(Math.Max(high.X, p.X), Math.Max(high.Y, p.Y), Math.Max(high.Z, p.Z)); } size = high.X < low.X ? 0 : (high - low).Len; side = Winding(m); if (size > 0) { grid = new Index(m, size); Edges(); }
        }

        // open edges: a place there is only filled when it begins at the damage
        void Edges() { var e = new Dictionary<string, int>(); Func<int, string> k = i => Math.Round(m.P[i].X * 5000) + "," + Math.Round(m.P[i].Y * 5000) + "," + Math.Round(m.P[i].Z * 5000); var key = new Dictionary<int, string>(); foreach (var t in m.T) foreach (int i in t) if (!key.ContainsKey(i)) key[i] = k(i); foreach (var t in m.T) for (int q = 0; q < 3; q++) { string a = key[t[q]], b = key[t[(q + 1) % 3]]; if (a == b) continue; bool up = string.CompareOrdinal(a, b) < 0; string z = up ? a + "|" + b : b + "|" + a; int c; e.TryGetValue(z, out c); e[z] = c + (up ? 1 : -1); } var open = new HashSet<string>(); foreach (var q in e) if (q.Value != 0) { var s = q.Key.Split('|'); open.Add(s[0]); open.Add(s[1]); } foreach (var q in key) if (open.Contains(q.Value)) rim[q.Key] = true; }

        sealed class Index
        {
            readonly Sheet s; readonly double cell; readonly Dictionary<long, List<int>> at = new Dictionary<long, List<int>>(Mix.It);
            public Index(Sheet s, double size) { this.s = s; cell = Math.Max(1e-3, size / Math.Max(6, Math.Min(60, Math.Sqrt(s.T.Count)))); for (int t = 0; t < s.T.Count; t++) Add(t); }
            public void Add(int t) { var q = s.T[t]; V3 a = s.P[q[0]], b = s.P[q[1]], c = s.P[q[2]]; int x0 = F(Math.Min(a.X, Math.Min(b.X, c.X))), x1 = F(Math.Max(a.X, Math.Max(b.X, c.X))), y0 = F(Math.Min(a.Y, Math.Min(b.Y, c.Y))), y1 = F(Math.Max(a.Y, Math.Max(b.Y, c.Y))), z0 = F(Math.Min(a.Z, Math.Min(b.Z, c.Z))), z1 = F(Math.Max(a.Z, Math.Max(b.Z, c.Z))); if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) * (z1 - z0 + 1) > 20000) return; for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++) { List<int> l; long k = Cell(x, y, z); if (!at.TryGetValue(k, out l)) at[k] = l = new List<int>(3); l.Add(t); } }
            int F(double v) { return (int)Math.Floor(v / cell); }
            /// <summary>Is there surface at this place that faces the same way?</summary>
            public bool Has(V3 p, V3 dir, double tol)
            {
                int x0 = F(p.X - tol), x1 = F(p.X + tol), y0 = F(p.Y - tol), y1 = F(p.Y + tol), z0 = F(p.Z - tol), z1 = F(p.Z + tol); for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++) { List<int> l; if (!at.TryGetValue(Cell(x, y, z), out l)) continue; foreach (int t in l) { var q = s.T[t]; if (Far(p, s.P[q[0]], s.P[q[1]], s.P[q[2]]) <= tol && Dot(Unit(s.D[q[0]] + s.D[q[1]] + s.D[q[2]]), dir) > 0.2) return true; } } return false;
            }
        }
        Index grid;
        static double Far(V3 p, V3 a, V3 b, V3 c)
        {
            V3 u = b - a, v = c - a, w = p - a; double uu = Dot(u, u), uv = Dot(u, v), vv = Dot(v, v), wu = Dot(w, u), wv = Dot(w, v), d = uu * vv - uv * uv; if (d > 1e-18) { double s = (vv * wu - uv * wv) / d, t = (uu * wv - uv * wu) / d; if (s >= 0 && t >= 0 && s + t <= 1) return (w - u.By(s) - v.By(t)).Len; } return Math.Min(Line(p, a, b), Math.Min(Line(p, b, c), Line(p, c, a)));
        }
        internal static double FarT(V3 p, V3 a, V3 b, V3 c) { return Far(p, a, b, c); }
        static double Line(V3 p, V3 a, V3 b) { var u = b - a; double l = Dot(u, u), t = l < 1e-16 ? 0 : Math.Max(0, Math.Min(1, Dot(p - a, u) / l)); return (p - a - u.By(t)).Len; }

        public static Sheet Mirror(Sheet s, double plane)
        {
            int n = s.P.Length; var r = new Sheet { P = new V3[n], D = new V3[n], U = s.U, W = s.W, HasUv = s.HasUv }; for (int i = 0; i < n; i++) { r.P[i] = new V3(2 * plane - s.P[i].X, s.P[i].Y, s.P[i].Z); r.D[i] = new V3(-s.D[i].X, s.D[i].Y, s.D[i].Z); } foreach (var t in s.T) r.T.Add(new[] { t[0], t[2], t[1] }); return r;
        }
        public static Sheet Move(Sheet s, V3 from, V3 to, double k) { int n = s.P.Length; var r = new Sheet { P = new V3[n], D = s.D, U = s.U, W = s.W, HasUv = s.HasUv, T = s.T }; for (int i = 0; i < n; i++) r.P[i] = (s.P[i] - from).By(k) + to; return r; }

        /// <summary>Middles where the left half can lie on the right one, best first.</summary>
        IEnumerable<double> Planes()
        {
            var pts = new List<V3>(); for (int i = 0; i < m.P.Length; i++) if (used[i] && !bad[i]) pts.Add(m.P[i]); pts = pts.OrderBy(p => p.Y).ToList(); int step = Math.Max(1, pts.Count / 2500); var vote = new Dictionary<int, int>(); double tol = 0.001 + size * 0.0004;
            for (int i = 0; i < pts.Count; i += step) { int seen = 0; for (int j = i + 1; j < pts.Count && seen < 300 && pts[j].Y - pts[i].Y < tol; j++, seen++) { if (Math.Abs(pts[j].Z - pts[i].Z) > tol || Math.Abs(pts[j].X - pts[i].X) < 4 * tol) continue; int k = (int)Math.Round((pts[i].X + pts[j].X) / 2 / 0.002), c; vote.TryGetValue(k, out c); vote[k] = c + 1; } }
            var r = new List<double> { 0, (low.X + high.X) / 2 }; r.AddRange(vote.OrderByDescending(v => v.Value).Take(4).Select(v => v.Key * 0.002)); return r;
        }

        /// <summary>The other half of the part itself.</summary>
        public int OwnHalf(int most)
        {
            if (m.T.Count < 40 || size < 1e-3) return 0; double top = 0, plane = 0; int step = Math.Max(1, m.T.Count / 500); foreach (double x0 in Planes()) foreach (double d in new[] { 0, -0.001, 0.001 }) { double x = x0 + d; if (x < low.X + 0.15 * (high.X - low.X) || x > high.X - 0.15 * (high.X - low.X)) continue; double all = 0, ok = 0; for (int t = 0; t < m.T.Count; t += step) { var q = m.T[t]; V3 a = m.P[q[0]], b = m.P[q[1]], c = m.P[q[2]], g = (a + b + c).By(1 / 3.0), n = Unit(m.D[q[0]] + m.D[q[1]] + m.D[q[2]]); double w = Cross(b - a, c - a).Len; all += w; if (grid.Has(new V3(2 * x - g.X, g.Y, g.Z), new V3(-n.X, n.Y, n.Z), Tol)) ok += w; } if (all > 0 && ok / all > top + 0.002) { top = ok / all; plane = x; } }
            Agreed = top; double alike = top > 0.3 ? Twins(plane) : 0; Even = alike; if (Log != null) Log("own half? surface " + top.ToString("0.00") + " points " + alike.ToString("0.00") + " middle " + plane.ToString("0.000") + " of " + m.T.Count + " size " + size.ToString("0.00")); if (top < Least && alike < 0.8) return 0; return Lay(Mirror(m, plane), most, alike >= 0.8 ? 0.3 : Least, alike >= 0.8 ? 0.4 : Near);
        }
        public double Even;
        /// <summary>Where left and right of the surface meet, found by moving the mirror until most of the good points lie on the mirrored surface.</summary>
        public double Middle(Sheet s, IEnumerable<double> near, out double on)
        {
            double best = 0; on = -1; foreach (double x in near.Concat(Planes()).ToList()) for (int k = -8; k <= 8; k++) { double v = On(Mirror(s, x + k * 0.0015)); if (v > on) { on = v; best = x + k * 0.0015; } } double mid = best; for (int k = -5; k <= 5; k++) { double v = On(Mirror(s, mid + k * 0.0003), 0.35); if (k == -5 || v > on) { on = v; best = mid + k * 0.0003; } } on = On(Mirror(s, best)); return best;
        }
        /// <summary>Without the triangles that lie on one of the other surfaces.</summary>
        public static Sheet Without(Sheet s, IEnumerable<Sheet> others, double size, double tol) { var g = others.Where(o => o.T.Count > 0).Select(o => new Index(o, size)).ToList(); var r = new Sheet { P = s.P, D = s.D, U = s.U, W = s.W, HasUv = s.HasUv }; foreach (var t in s.T) { var c = (s.P[t[0]] + s.P[t[1]] + s.P[t[2]]).By(1 / 3.0); var d = Unit(s.D[t[0]] + s.D[t[1]] + s.D[t[2]]); if (!g.Any(q => q.Has(c, d, tol))) r.T.Add(t); } return r; }
        /// <summary>Share of the points that have a partner on the other side, counted against the points that can still have one.</summary>
        double Twins(double plane)
        {
            double t = Tol * 0.7; var at = new Dictionary<long, List<int>>(Mix.It); int good = 0; for (int i = 0; i < m.P.Length; i++) { if (bad[i] || m.P[i].X == 0 && m.P[i].Y == 0 && m.P[i].Z == 0) continue; good++; long k = Cell((long)Math.Floor(m.P[i].X / t), (long)Math.Floor(m.P[i].Y / t), (long)Math.Floor(m.P[i].Z / t)); List<int> l; if (!at.TryGetValue(k, out l)) at[k] = l = new List<int>(2); l.Add(i); }
            int hit = 0; for (int i = 0; i < m.P.Length; i++) { if (bad[i] || m.P[i].X == 0 && m.P[i].Y == 0 && m.P[i].Z == 0) continue; var p = new V3(2 * plane - m.P[i].X, m.P[i].Y, m.P[i].Z); long a = (long)Math.Floor(p.X / t), b = (long)Math.Floor(p.Y / t), c = (long)Math.Floor(p.Z / t); bool ok = false; for (int q = 0; q < 27 && !ok; q++) { List<int> l; if (at.TryGetValue(Cell(a + q % 3 - 1, b + q / 3 % 3 - 1, c + q / 9 - 1), out l)) foreach (int j in l) if ((m.P[j] - p).Len <= t && m.D[j].Y * m.D[i].Y + m.D[j].Z * m.D[i].Z - m.D[j].X * m.D[i].X > 0.7) { ok = true; break; } } if (ok) hit++; } return good == 0 ? 0 : (double)hit / good / Math.Max(0.5, (double)good / m.P.Length);
        }
        /// <summary>Share of the undamaged points that lie on the other surface: when nearly all do, the other one is the same part.</summary>
        public double On(Sheet s, double part = 1.3) { var g = new Index(s, size); int all = 0, ok = 0, step = Math.Max(1, m.P.Length / 800); for (int i = 0; i < m.P.Length; i += step) { if (bad[i] || m.P[i].X == 0 && m.P[i].Y == 0 && m.P[i].Z == 0 || m.D[i].Len < 0.5) continue; all++; if (g.Has(m.P[i], m.D[i], Tol * part)) ok++; } return all > 8 ? (double)ok / all : 0; }
        /// <summary>The same part is whole elsewhere: its triangles are used, the points of this part stay.</summary>
        public int Empty() { int n = m.T.Count; m.T.Clear(); grid = new Index(m, size); for (int i = 0; i < rim.Length; i++) rim[i] = used[i]; return n; }
        /// <summary>Triangles of this part that do not lie on the same part elsewhere are wrongly joined.</summary>
        public int Clean(Sheet s, bool twin) { var g = new Index(s, size); int was = m.T.Count; m.T.RemoveAll(q => { V3 a = m.P[q[0]], b = m.P[q[1]], c = m.P[q[2]], n = Unit(m.D[q[0]] + m.D[q[1]] + m.D[q[2]]), z = (a + b + c).By(1 / 3.0); if (!twin && !bad[q[0]] && !bad[q[1]] && !bad[q[2]]) { V3 e = b - a, f = c - a, h = Unit(new V3(e.Y * f.Z - e.Z * f.Y, e.Z * f.X - e.X * f.Z, e.X * f.Y - e.Y * f.X)); if (h.Len < 0.5 || q.All(v => Math.Abs(h.X * m.D[v].X + h.Y * m.D[v].Y + h.Z * m.D[v].Z) > 0.25)) return false; } return !(g.Has(z, n, Tol * 1.5) && g.Has((z + a).By(0.5), n, Tol * 1.5) && g.Has((z + b).By(0.5), n, Tol * 1.5) && g.Has((z + c).By(0.5), n, Tol * 1.5)); }); if (was != m.T.Count) { Array.Clear(used, 0, used.Length); foreach (var t in m.T) used[t[0]] = used[t[1]] = used[t[2]] = true; grid = new Index(m, size); Array.Clear(rim, 0, rim.Length); Edges(); sample = null; } return was - m.T.Count; }
        double Tol { get { return Math.Max(Slack, Math.Max(0.0012, Math.Min(0.006, size * 0.005))); } }
        /// <summary>A coarser detail level lies a little beside the fine one: how far is still the same surface.</summary>
        public double Slack; public double Size { get { return size; } }
        /// <summary>Only what lies inside the ball of the damaged part.</summary>
        public static Sheet Clip(Sheet s, V3 c, double r) { var o = new Sheet { P = s.P, D = s.D, U = s.U, W = s.W, HasUv = s.HasUv }; foreach (var t in s.T) if ((s.P[t[0]] - c).Len <= r && (s.P[t[1]] - c).Len <= r && (s.P[t[2]] - c).Len <= r) o.T.Add(t); return o; }

        /// <summary>Lays the surface over the part and takes what is missing.</summary>
        public int Lay(Sheet s, int most, double least, double nearby = -1, bool same = false)
        {
            if (m.T.Count == 0 && !same || s.T.Count == 0) return 0; if (nearby < 0) nearby = Near; double tol = Tol; var need = new List<int>(); double all = 0, have = 0; var area = new double[s.T.Count]; var state = new byte[s.T.Count]; var want = new bool[s.T.Count];
            for (int t = 0; t < s.T.Count; t++) { var q = s.T[t]; V3 a = s.P[q[0]], b = s.P[q[1]], c = s.P[q[2]], g = (a + b + c).By(1 / 3.0), n = Unit(s.D[q[0]] + s.D[q[1]] + s.D[q[2]]); area[t] = Cross(b - a, c - a).Len / 2; if (area[t] < 1e-9) continue; all += area[t]; int hit = 0; foreach (var p in new[] { g, (g + a).By(0.5), (g + b).By(0.5), (g + c).By(0.5) }) if (grid.Has(p, n, tol)) hit++; if (hit >= 3) { have += area[t]; state[t] = 1; } else if (hit <= 1 || hit == 2 && area[t] > tol * tol) { need.Add(t); want[t] = true; } }
            Agreed = all > 0 ? have / all : 0; if (Agreed < least && !same || need.Count == 0) return 0;
            // points of the part, to join the new surface to
            double grip = Math.Max(tol * 1.5, 0.002); var near = new Dictionary<long, List<int>>(Mix.It); double cg = grip * 2; for (int i = 0; i < m.P.Length; i++) if (used[i] || !bad[i]) { long k = Cell((long)Math.Floor(m.P[i].X / cg), (long)Math.Floor(m.P[i].Y / cg), (long)Math.Floor(m.P[i].Z / cg)); List<int> l; if (!near.TryGetValue(k, out l)) near[k] = l = new List<int>(3); l.Add(i); }
            Func<V3, V3, bool, int> find = (p, d, edge) => { int r = -1; double best = 1e9; long x = (long)Math.Floor(p.X / cg), y = (long)Math.Floor(p.Y / cg), z = (long)Math.Floor(p.Z / cg); for (int q = 0; q < 27; q++) { List<int> l; if (!near.TryGetValue(Cell(x + q % 3 - 1, y + q / 3 % 3 - 1, z + q / 9 - 1), out l)) continue; foreach (int i in l) { double f = (m.P[i] - p).Len; if (f > grip || edge && !rim[i]) continue; double v = f / grip + (1 - Dot(m.D[i], d)) * 2 + (used[i] ? 0 : 0.2); if (v < best && Dot(m.D[i], d) > (edge ? -2 : 0.5)) { best = v; r = i; } } } return r; };
            // groups that hang together
            var place = new Dictionary<string, int>(); var id = new int[s.P.Length]; for (int i = 0; i < id.Length; i++) { string k = Math.Round(s.P[i].X * 4000) + "," + Math.Round(s.P[i].Y * 4000) + "," + Math.Round(s.P[i].Z * 4000); int v; if (!place.TryGetValue(k, out v)) place[k] = v = place.Count; id[i] = v; }
            var up = Enumerable.Range(0, place.Count).ToArray(); Func<int, int> root = i => { while (up[i] != i) i = up[i] = up[up[i]]; return i; }; foreach (int t in need) { var q = s.T[t]; up[root(id[q[0]])] = root(id[q[1]]); up[root(id[q[1]])] = root(id[q[2]]); }
            int made = 0; foreach (var g in need.GroupBy(t => root(id[s.T[t][0]])).OrderByDescending(g => g.Sum(t => area[t])))
            {
                double z = g.Sum(t => area[t]); if (!same && (z > all * 0.35 || made + g.Count() > most * 1.5 + 6)) continue; var spots = g.SelectMany(t => s.T[t]).GroupBy(i => id[i]).Select(i => i.First()).ToList(); var hold = new List<int>(); foreach (int i in spots) { int r = find(s.P[i], s.D[i], true); if (r >= 0) hold.Add(r); }
                // it must begin at open edges, and at least one of them beside the damage
                if (!same && (hold.Count < 2 || !hold.Any(i => hurt[i]))) continue;
                // and what lies around it must be the same on both surfaces
                var c0 = new V3(0, 0, 0); foreach (int i in spots) c0 = c0 + s.P[i]; c0 = c0.By(1.0 / spots.Count); double r0 = spots.Max(i => (s.P[i] - c0).Len); r0 = Math.Max(r0 * 1.3, r0 + size * 0.02); double around = 0, alike = 0; for (int t = 0; t < s.T.Count; t++) { var q = s.T[t]; if (area[t] < 1e-9 || (s.P[q[0]] - c0).Len > r0 && (s.P[q[1]] - c0).Len > r0 && (s.P[q[2]] - c0).Len > r0) continue; if (state[t] == 1) { around += area[t]; alike += area[t]; } else if (root(id[q[0]]) != g.Key || !want[t]) around += area[t]; } if (!same && (around <= 0 || alike < nearby * around)) continue;
                var fit = Fit(s, spots, find); var made1 = new Dictionary<int, int>(); foreach (int t in g)
                {
                    var q = s.T[t]; var w = new int[3]; for (int k = 0; k < 3; k++) { int i = q[k], v; if (!made1.TryGetValue(i, out v)) { v = find(s.P[i], s.D[i], false); if (v >= 0 && m.HasUv && fit != null) { double du = fit[0] * s.U[i] + fit[1] * s.W[i] + fit[2] - m.U[v], dv = fit[3] * s.U[i] + fit[4] * s.W[i] + fit[5] - m.W[v]; if (Math.Abs(du) + Math.Abs(dv) > 0.08) v = -1; } if (v < 0) { int like = Nearest(s.P[i], s.D[i]); var f = new Fresh { Like = like, D = Unit(s.D[i]), P = s.P[i] }; int e = find(s.P[i], s.D[i], true); if (e >= 0) f.P = m.P[e]; if (fit != null) { f.U = fit[0] * s.U[i] + fit[1] * s.W[i] + fit[2]; f.W = fit[3] * s.U[i] + fit[4] * s.W[i] + fit[5]; } else { f.U = m.U[like]; f.W = m.W[like]; } v = m.P.Length + Points.Count; Points.Add(f); } made1[i] = v; } w[k] = v; }
                    if (w[0] == w[1] || w[1] == w[2] || w[0] == w[2]) continue; Added.Add(w); made++;
                }
                if (Log != null) Log("group " + g.Count() + " area " + (z * 1e4).ToString("0.0") + " cm2 held " + hold.Count + " of " + spots.Count + " agreed " + Agreed.ToString("0.00"));
            }
            return made;
        }
        int[] sample; int Nearest(V3 p, V3 d) { if (sample == null) sample = Enumerable.Range(0, m.P.Length).Where(i => used[i] && !bad[i]).ToArray(); if (sample.Length == 0) return 0; int r = sample[0]; double best = 1e9; foreach (int i in sample) { double v = (m.P[i] - p).Len / size + 0.05 * (1 - Dot(m.D[i], d)); if (v < best) { best = v; r = i; } } return r; }

        /// <summary>How the picture places of the other surface go over into those of this part, from the points both have around the hole.</summary>
        double[] Fit(Sheet s, List<int> spots, Func<V3, V3, bool, int> find)
        {
            if (!m.HasUv || !s.HasUv) return null; var c = new V3(0, 0, 0); foreach (int i in spots) c = c + s.P[i]; c = c.By(1.0 / spots.Count); double r = spots.Max(i => (s.P[i] - c).Len) + size * 0.03; var pair = new List<int[]>(); for (int go = 0; go < 3 && pair.Count < 12; go++, r *= 1.7) { pair.Clear(); for (int i = 0; i < s.P.Length && pair.Count < 4000; i++) { if ((s.P[i] - c).Len > r) continue; int v = find(s.P[i], s.D[i], false); if (v >= 0 && used[v] && !bad[v] && (m.P[v] - s.P[i]).Len < Tol) pair.Add(new[] { i, v }); } } if (pair.Count < 3) return null;
            // least squares, twice: the second time without those that do not follow (another piece of the picture)
            double[] f = null; for (int go = 0; go < 4; go++)
            {
                if (pair.Count < 3) return f; double[,] a = new double[3, 5]; foreach (var q in pair) { double[] x = { s.U[q[0]], s.W[q[0]], 1 }; for (int i = 0; i < 3; i++) { for (int j = 0; j < 3; j++) a[i, j] += x[i] * x[j]; a[i, 3] += x[i] * m.U[q[1]]; a[i, 4] += x[i] * m.W[q[1]]; } } for (int i = 0; i < 2; i++) a[i, i] += 1e-9;
                for (int i = 0; i < 3; i++) { int p = i; for (int k = i + 1; k < 3; k++) if (Math.Abs(a[k, i]) > Math.Abs(a[p, i])) p = k; if (Math.Abs(a[p, i]) < 1e-14) return f; for (int j = 0; j < 5; j++) { double t = a[i, j]; a[i, j] = a[p, j]; a[p, j] = t; } for (int k = 0; k < 3; k++) if (k != i) { double z = a[k, i] / a[i, i]; for (int j = 0; j < 5; j++) a[k, j] -= z * a[i, j]; } }
                f = new[] { a[0, 3] / a[0, 0], a[1, 3] / a[1, 1], a[2, 3] / a[2, 2], a[0, 4] / a[0, 0], a[1, 4] / a[1, 1], a[2, 4] / a[2, 2] }; var g = f; var err = pair.Select(q => Math.Abs(g[0] * s.U[q[0]] + g[1] * s.W[q[0]] + g[2] - m.U[q[1]]) + Math.Abs(g[3] * s.U[q[0]] + g[4] * s.W[q[0]] + g[5] - m.W[q[1]])).ToList(); var sort = err.OrderBy(e => e).ToList(); double lim = Math.Max(0.002, sort[sort.Count / 2] * 2); if (sort[sort.Count - 1] <= lim) break; pair = pair.Where((q, i) => err[i] <= lim).ToList();
            }
            return f;
        }
    }
}
