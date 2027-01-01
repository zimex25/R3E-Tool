// Points that no triangle uses any more: their triangles were lost, but place, direction and picture place are still stored.
// They are joined again: every such point needs triangles, neighbours in number are neighbours in the surface, and the new
// triangles must face like their points and close the open edges around them.
using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
    internal sealed unsafe class Knit
    {
        public struct V3 { public double X, Y, Z; public V3(double x, double y, double z) { X = x; Y = y; Z = z; } public static V3 operator -(V3 a, V3 b) { return new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); } public static V3 operator +(V3 a, V3 b) { return new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); } public double Len { get { return Math.Sqrt(X * X + Y * Y + Z * Z); } } public V3 By(double k) { return new V3(X * k, Y * k, Z * k); } }
        static double Dot(V3 a, V3 b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
        static V3 Cross(V3 a, V3 b) { return new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X); }
        readonly int N; readonly V3[] P, D; readonly double[] U, W; readonly bool hasUv; readonly bool[] bad, used, free; readonly int[] weld; readonly List<int[]> tris = new List<int[]>();
        readonly Dictionary<long, int> edge = new Dictionary<long, int>(Mix.It); readonly Dictionary<long, int> idEdge = new Dictionary<long, int>(Mix.It); double[] scale; readonly HashSet<long> have = new HashSet<long>(Mix.It);
        readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>(Mix.It); double cell; double[] reach; double side = 1, sideSure, uvSign, uvSure; public readonly List<int[]> Added = new List<int[]>(); public int FreePoints; public static double HW = 0.25, EW = 1.3, LOW = 1.9, UW = 0.5, LONG = 0.9, SEC = 0; 
        readonly Dictionary<int, int> habit = new Dictionary<int, int>(); int habits;
        static int Habit(int a, int b, int c) { int lo = Math.Min(a, Math.Min(b, c)), p, q; if (lo == a) { p = b - a; q = c - a; } else if (lo == b) { p = c - b; q = a - b; } else { p = a - c; q = b - c; } int s = Math.Min(p, q), l = Math.Max(p, q); Func<int, int> z = v => v <= 8 ? v : v <= 16 ? 9 : v <= 32 ? 10 : v <= 64 ? 11 : v <= 200 ? 12 : 13; return z(p) * 16 + z(q); }
        double Usual(int a, int b, int c) { int pk = Habit(a, b, c), pn; habit.TryGetValue(pk, out pn); int p = pk / 16, q = pk % 16; double room = Room(p) * Room(q); return Math.Log((pn + 0.3) / (habits + 30.0) / room); }
        static double Room(int z) { return z <= 8 ? 1 : z == 9 ? 8 : z == 10 ? 16 : z == 11 ? 32 : z == 12 ? 136 : 400; }
        static long Key(int a, int b) { return (long)a << 32 | (uint)b; }

        public Knit(int n, Func<int, float[]> point, bool uv, uint* ix, int T, ICollection<int> broken)
        {
            N = n; hasUv = uv; P = new V3[n]; D = new V3[n]; U = new double[n]; W = new double[n]; bad = new bool[n]; used = new bool[n]; free = new bool[n]; weld = new int[n]; foreach (int i in broken) if (i >= 0 && i < n) bad[i] = true;
            for (int i = 0; i < n; i++) { var f = point(i); P[i] = new V3(f[0], f[1], f[2]); D[i] = new V3(f[3], f[4], f[5]); U[i] = f[6]; W[i] = f[7]; double l = D[i].Len; if (!(P[i].Len < 100) || !(l > 0.9 && l < 1.1) || uv && !(Math.Abs(U[i]) + Math.Abs(W[i]) < 1000) || P[i].X == 0 && P[i].Y == 0 && P[i].Z == 0) { bad[i] = true; if (!(P[i].Len < 100)) P[i] = new V3(0, 0, 0); } }
            var at = new Dictionary<long, List<int>>(Mix.It); for (int i = 0; i < n; i++) { const double g = 1e-4; long a = (long)Math.Floor(P[i].X / g), b = (long)Math.Floor(P[i].Y / g), c = (long)Math.Floor(P[i].Z / g); int r = -1; for (int q = 0; q < 27 && r < 0; q++) { List<int> l; if (at.TryGetValue(Cell(a + q % 3 - 1, b + q / 3 % 3 - 1, c + q / 9 - 1), out l)) foreach (int j in l) if ((P[j] - P[i]).Len < 5e-5) { r = j; break; } } if (r < 0) { r = i; List<int> l; long k = Cell(a, b, c); if (!at.TryGetValue(k, out l)) at[k] = l = new List<int>(2); l.Add(i); } weld[i] = r; }
            double up = 0, down = 0, up2 = 0, down2 = 0; var lens = new List<double>();
            for (int t = 0; t < T; t++)
            {
                int a = (int)ix[3 * t], b = (int)ix[3 * t + 1], c = (int)ix[3 * t + 2]; if (a >= n || b >= n || c >= n || a == b || b == c || a == c) continue; used[a] = used[b] = used[c] = true; tris.Add(new[] { a, b, c }); Enter(a, b, c, 1);
                var f = Cross(P[b] - P[a], P[c] - P[a]); double l = f.Len; if (l < 1e-12) continue; if (!(bad[a] || bad[b] || bad[c])) { double s = Dot(f, D[a] + D[b] + D[c]) / l; if (s > 1) up++; else if (s < -1) down++; if (hasUv) { double z = (U[b] - U[a]) * (W[c] - W[a]) - (U[c] - U[a]) * (W[b] - W[a]); if (z > 0) up2++; else if (z < 0) down2++; } }
                lens.Add((P[a] - P[b]).Len); lens.Add((P[b] - P[c]).Len); { int pk = Habit(a, b, c), pn; habit.TryGetValue(pk, out pn); habit[pk] = pn + 1; habits++; }
            }
            side = up >= down ? 1 : -1; sideSure = Math.Max(up, down) / Math.Max(1, up + down); uvSign = up2 >= down2 ? 1 : -1; uvSure = Math.Max(up2, down2) / Math.Max(1, up2 + down2);
            for (int i = 0; i < n; i++) if (!used[i] && !bad[i]) { free[i] = true; FreePoints++; }
            lens.Sort(); double mid = lens.Count == 0 ? 0.05 : lens[lens.Count / 2], far = lens.Count == 0 ? 0.3 : lens[(int)(lens.Count * 0.97)]; cell = Math.Max(mid * 1.5, 1e-3); Reach(far, mid);
        }
        static long Cell(long a, long b, long c) { return a * 73856093L ^ b * 19349663L ^ c * 83492791L; }
        void Enter(int a, int b, int c, int d) { have.Add(Name(weld[a], weld[b], weld[c])); Put(edge, weld[a], weld[b], d); Put(edge, weld[b], weld[c], d); Put(edge, weld[c], weld[a], d); Put(idEdge, a, b, d); Put(idEdge, b, c, d); Put(idEdge, c, a, d); }
        static void Put(Dictionary<long, int> e, int a, int b, int d) { int v; e.TryGetValue(Key(a, b), out v); e[Key(a, b)] = v + d; }
        static int Get(Dictionary<long, int> e, int a, int b) { int v; return e.TryGetValue(Key(a, b), out v) ? v : 0; }
        static long Name(int a, int b, int c) { int lo = Math.Min(a, Math.Min(b, c)), hi = Math.Max(a, Math.Max(b, c)); return Turn(lo, (int)((long)a + b + c - lo - hi), hi); }
        static long Turn(int a, int b, int c) { return ((long)a * 2097143L + b) * 2097143L + c; }

        /// <summary>How long an edge can be around each point: like the edges of the points beside it in number.</summary>
        void Reach(double far, double mid)
        {
            reach = new double[N]; var longest = new double[N]; foreach (var t in tris) for (int k = 0; k < 3; k++) { double l = (P[t[k]] - P[t[(k + 1) % 3]]).Len; if (bad[t[k]] || bad[t[(k + 1) % 3]]) continue; longest[t[k]] = Math.Max(longest[t[k]], l); }
            const int block = 32; int m = N / block + 1; var top = new double[m]; for (int b = 0; b < m; b++) { var l = new List<double>(); for (int i = Math.Max(0, b * block - 48); i < Math.Min(N, b * block + block + 48); i++) if (longest[i] > 0) l.Add(longest[i]); l.Sort(); top[b] = l.Count < 8 ? far : l[(int)(l.Count * 0.9)]; }
            for (int i = 0; i < N; i++) reach[i] = Math.Max(top[i / block] * 1.5, mid);
            if (!hasUv) return; scale = new double[N]; var sum = new double[m]; var cnt = new int[m]; foreach (var t in tris) { double z = Scale(t[0], t[1], t[2]); if (double.IsNaN(z) || bad[t[0]] || bad[t[1]] || bad[t[2]]) continue; int b = t[0] / block; sum[b] += z; cnt[b]++; }
            for (int i = 0; i < N; i++) { int b = i / block; double q = 0; int n = 0; for (int j = Math.Max(0, b - 1); j <= Math.Min(m - 1, b + 1); j++) { q += sum[j]; n += cnt[j]; } scale[i] = n < 8 ? double.NaN : q / n; }
        }
        double Scale(int a, int b, int c)
        {
            double z = Math.Abs((U[b] - U[a]) * (W[c] - W[a]) - (U[c] - U[a]) * (W[b] - W[a])), l = Cross(P[b] - P[a], P[c] - P[a]).Len; return z < 1e-12 || l < 1e-12 ? double.NaN : 0.5 * Math.Log(z / l);
        }

        sealed class Cand { public int A, B, C, Spot = -1; public double Base, Habit, Shift; public bool Inside, Ban, Never; public int On; public int[] T; }

        double Rate(int a, int b, int c, out int hits)
        {
            hits = 0; int x = weld[a], y = weld[b], z = weld[c]; int e1 = Get(edge, x, y), e2 = Get(edge, y, z), e3 = Get(edge, z, x), r1 = Get(edge, y, x), r2 = Get(edge, z, y), r3 = Get(edge, x, z); if (e1 > r1 || e2 > r2 || e3 > r3) return -1;      // one side is already taken
            if (e1 > 0 && e1 >= r1 || e2 > 0 && e2 >= r2 || e3 > 0 && e3 >= r3) return -1; if (have.Contains(Name(x, y, z))) return -1; double s = 0; if (r1 > e1) { hits++; s += Get(idEdge, b, a) > 0 ? 1.0 : 0.6; } if (r2 > e2) { hits++; s += Get(idEdge, c, b) > 0 ? 1.0 : 0.6; } if (r3 > e3) { hits++; s += Get(idEdge, a, c) > 0 ? 1.0 : 0.6; } return s;
        }

        /// <summary>What a triangle is worth by itself: faces like its points, short, points close in number, picture not mirrored.</summary>
        double Worth(int a, int b, int c)
        {
            if (weld[a] == weld[b] || weld[b] == weld[c] || weld[a] == weld[c]) return -1; var f = Cross(P[b] - P[a], P[c] - P[a]); double l = f.Len; double ab = (P[a] - P[b]).Len, bc = (P[b] - P[c]).Len, ca = (P[c] - P[a]).Len, big = Math.Max(ab, Math.Max(bc, ca)), lim = Math.Max(reach[a], Math.Max(reach[b], reach[c])); if (big > lim || l < big * big * 0.002 || l < 1e-11) return -1;
            double d1 = side * Dot(f, D[a]) / l, d2 = side * Dot(f, D[b]) / l, d3 = side * Dot(f, D[c]) / l, low = Math.Min(d1, Math.Min(d2, d3)), s; if (sideSure > 0.9) { if (low < 0.25) return -1; s = d1 + d2 + d3 - 3; } else { double q = Math.Min(Math.Abs(d1), Math.Min(Math.Abs(d2), Math.Abs(d3))); if (q < 0.3 || Math.Sign(d1) != Math.Sign(d2) || Math.Sign(d2) != Math.Sign(d3)) return -1; s = Math.Abs(d1) + Math.Abs(d2) + Math.Abs(d3) - 3; }
            s *= 1.6; if (hasUv) { double z = (U[b] - U[a]) * (W[c] - W[a]) - (U[c] - U[a]) * (W[b] - W[a]); if (uvSure > 0.97 && z * uvSign < 0) s -= 1.2; double span = Math.Max(Math.Abs(U[a] - U[b]) + Math.Abs(W[a] - W[b]), Math.Max(Math.Abs(U[c] - U[b]) + Math.Abs(W[c] - W[b]), Math.Abs(U[a] - U[c]) + Math.Abs(W[a] - W[c]))); if (span > 0.5) s -= Math.Min(1.5, span - 0.5); double w0 = scale[a], w1 = Scale(a, b, c); if (!double.IsNaN(w0) && !double.IsNaN(w1)) s -= UW * Math.Min(2, Math.Max(0, Math.Abs(w1 - w0) - 0.4)); }
            int lo = Math.Min(a, Math.Min(b, c)), hi = Math.Max(a, Math.Max(b, c)), mi = a ^ b ^ c ^ lo ^ hi; s += habits < 60 ? hi - lo <= 2 ? 1.1 : hi - lo <= 4 ? 0.8 : 0.35 * (Math.Exp(-(mi - lo) / 12.0) + Math.Exp(-(hi - mi) / 12.0)) : 1.3 + hw * Math.Max(-13, Usual(a, b, c)); s -= LONG * big / lim; double fat = l / (big * big); s += Math.Min(0.3, fat * 0.35); return s + 2;
        }

        double hw; public static double[] Steps = { 0.35, 0.25, 0.18, 0.1 }; public static int Turns = 10; public static double WLen = 1, WLoose = 1.5, WWorth = 1, Heat = 0.6; bool[] hurt; int want; double mid1 = 0.02; public double Start, End;
        // all triangles that could be there, by the points they use
        readonly Dictionary<int, List<Cand>> byPoint = new Dictionary<int, List<Cand>>(); readonly List<Cand> live = new List<Cand>(); uint seed = 12345; double Chance() { seed = seed * 1664525 + 1013904223; return (seed >> 8) / 16777216.0; }

        public void Run(int most)
        {
            want = most; first = tris.ToList(); if (FreePoints == 0 || want <= 0) return; hurt = new bool[N]; for (int i = 0; i < N; i++) if (free[i] || bad[i]) for (int j = Math.Max(0, i - 24); j <= Math.Min(N - 1, i + 24); j++) hurt[j] = true;
            var lens = new List<double>(); for (int t = 0; t < tris.Count; t += 1 + tris.Count / 4000) lens.Add((P[tris[t][0]] - P[tris[t][1]]).Len); lens.Sort(); if (lens.Count > 0) mid1 = Math.Max(1e-4, lens[lens.Count / 2]);
            Pool(); foreach (double strict in Steps) { hw = strict; Greedy(byPoint.Values.SelectMany(l => l).Distinct().ToList(), 0); } hw = 0.2; Start = Cost(); Search(); End = Cost(); foreach (var q in live) Added.Add(new[] { q.A, q.B, q.C });
        }

        void Pool()
        {
            var rim = new HashSet<int>(); foreach (var t in tris) for (int k = 0; k < 3; k++) { int a = t[k], b = t[(k + 1) % 3]; if (Get(edge, weld[a], weld[b]) > Get(edge, weld[b], weld[a])) { rim.Add(weld[a]); rim.Add(weld[b]); } }
            var ends = new HashSet<int>(); for (int i = 0; i < N; i++) if (!bad[i] && (free[i] || used[i] && rim.Contains(weld[i]))) ends.Add(i); var torn = new HashSet<int>(ends.Where(i => hurt[i]).Select(i => weld[i]));
            foreach (int v in ends) { long k = Cell((long)Math.Floor(P[v].X / cell), (long)Math.Floor(P[v].Y / cell), (long)Math.Floor(P[v].Z / cell)); List<int> l; if (!cells.TryGetValue(k, out l)) cells[k] = l = new List<int>(); l.Add(v); }
            var cand = new HashSet<long>(Mix.It); foreach (int v in ends)
            {
                if (!torn.Contains(weld[v])) continue; var near = new List<int>(); for (int j = Math.Max(0, v - 10); j <= Math.Min(N - 1, v + 10); j++) if (j != v && ends.Contains(j) && (P[j] - P[v]).Len <= reach[v]) near.Add(j);
                var close = new List<KeyValuePair<double, int>>(); long a = (long)Math.Floor(P[v].X / cell), b = (long)Math.Floor(P[v].Y / cell), c = (long)Math.Floor(P[v].Z / cell); for (int r = 1; r <= 3; r++) { close.Clear(); for (int x = -r; x <= r; x++) for (int y = -r; y <= r; y++) for (int z = -r; z <= r; z++) { List<int> l; if (cells.TryGetValue(Cell(a + x, b + y, c + z), out l)) foreach (int j in l) if (weld[j] != weld[v]) { double d = (P[j] - P[v]).Len; if (d <= reach[v]) close.Add(new KeyValuePair<double, int>(d, j)); } } if (close.Count >= 24) break; }
                foreach (var q in close.OrderBy(o => o.Key).Take(28)) if (!near.Contains(q.Value)) near.Add(q.Value); var mine = new List<Cand>();
                for (int i = 0; i < near.Count; i++) for (int j = i + 1; j < near.Count; j++) for (int turn = 0; turn < 2; turn++)
                {
                    int p = near[i], q = near[j]; if (turn == 1) { int o = p; p = q; q = o; } int A, B, C; if (v < p && v < q) { A = v; B = p; C = q; } else if (p < q) { A = p; B = q; C = v; } else { A = q; B = v; C = p; }
                    hw = 0; double w = Worth(A, B, C); if (w <= 0) continue; double h = habits < 60 ? 0 : Math.Max(-13, Usual(A, B, C)); if (w + 0.1 * h < -0.2) continue; mine.Add(new Cand { A = A, B = B, C = C, Base = w, Habit = h });
                }
                foreach (var q in mine.OrderByDescending(o => o.Base + 0.2 * o.Habit).Take(60)) if (cand.Add(Turn(q.A, q.B, q.C))) foreach (int u in new[] { weld[q.A], weld[q.B], weld[q.C] }) { List<Cand> l; if (!byPoint.TryGetValue(u, out l)) byPoint[u] = l = new List<Cand>(); l.Add(q); }
            }
        }

        // the state: how often a point is used, how many edges are open and how long they are, how many points are still loose
        int[] uses; int open, loose; double openLen, worth;
        void Prime() { uses = new int[N]; foreach (var t in tris) foreach (int v in t) uses[v]++; loose = 0; for (int i = 0; i < N; i++) if (free[i] && uses[i] == 0) loose++; open = 0; openLen = 0; foreach (var q in edge) { int a = (int)(q.Key >> 32), b = (int)q.Key; int over = q.Value - Get(edge, b, a); if (over > 0) { open += over; openLen += over * (P[a] - P[b]).Len; } } }
        void Side(int a, int b, int d) { int x = weld[a], y = weld[b], f = Get(edge, x, y), r = Get(edge, y, x), was = Math.Abs(f - r), now = Math.Abs(f + d - r); edge[Key(x, y)] = f + d; open += now - was; openLen += (now - was) * (P[x] - P[y]).Len; Put(idEdge, a, b, d); }
        double Value(Cand q) { return q.Base + 0.2 * q.Habit; }
        void Set(Cand q, int d)
        {
            Side(q.A, q.B, d); Side(q.B, q.C, d); Side(q.C, q.A, d); foreach (int v in new[] { q.A, q.B, q.C }) { if (uses[v] == 0 && free[v]) loose--; uses[v] += d; used[v] = uses[v] > 0; if (uses[v] == 0 && free[v]) loose++; }
            worth += d * Value(q); var t = q.T ?? (q.T = new[] { q.A, q.B, q.C }); if (d > 0) { have.Add(Name(weld[q.A], weld[q.B], weld[q.C])); Lay(set, t, null); q.Spot = live.Count; live.Add(q); } else { have.Remove(Name(weld[q.A], weld[q.B], weld[q.C])); Unlay(set, t); var o = live[live.Count - 1]; live[q.Spot] = o; o.Spot = q.Spot; live.RemoveAt(live.Count - 1); q.Spot = -1; }
        }
        double Cost() { return open + WLen * openLen / mid1 + WLoose * loose - WWorth * worth; }

        /// <summary>Adds the best triangles one after the other as long as there are good ones.</summary>
        void Greedy(List<Cand> from, double noise)
        {
            if (uses == null) { Prime(); laid = new Dictionary<long, List<int[]>>(Mix.It); set = new Dictionary<long, List<int[]>>(Mix.It); big = cell * 3; var ask = new HashSet<long>(Mix.It); foreach (int u in byPoint.Keys) { long i = (long)Math.Floor(P[u].X / big), j = (long)Math.Floor(P[u].Y / big), k = (long)Math.Floor(P[u].Z / big); for (int r = 0; r < 125; r++) ask.Add(Cell(i + r % 5 - 2, j + r / 5 % 5 - 2, k + r / 25 - 2)); } foreach (var t in tris) Lay(laid, t, ask); }
            var heap = new Heap(); foreach (var q in from) if (q.Spot < 0) { q.Shift = noise > 0 ? noise * (Chance() - 0.5) : 0; q.Inside = true; double v = Now(q); if (v > 0) heap.Push(v, q); }
            while (heap.Count > 0 && live.Count < want)
            {
                double v; var q = heap.Pop(out v); if (q.Spot >= 0) continue; double z = Now(q); if (z <= 0) continue; if (z < v - 1e-9) { heap.Push(z, q); continue; } if (q.On == 0) q.On = Over(laid, q.A, q.B, q.C) ? 2 : 1; if (q.On == 2) { q.Ban = q.Never = true; continue; } if (Over(set, q.A, q.B, q.C)) continue;
                Set(q, 1); fresh.Add(q); foreach (int u in new[] { weld[q.A], weld[q.B], weld[q.C] }) foreach (var o in byPoint[u]) if (o.Inside && o.Spot < 0) { double w = Now(o); if (w > 0) heap.Push(w, o); }
            }
            foreach (var q in from) q.Inside = false;
        }
        double Now(Cand q)
        {
            if (q.Ban) return -1; int hits; double s = Rate(q.A, q.B, q.C, out hits); if (s < 0) return -1; int news = (used[q.A] ? 0 : 1) + (used[q.B] ? 0 : 1) + (used[q.C] ? 0 : 1); if (news == 0 && hits < 2) return -1; int span = Math.Max(q.A, Math.Max(q.B, q.C)) - q.A;
            double v = q.Base + 1.3 * (habits < 60 ? 0 : 1) * 0 + hw * q.Habit + EW * s + (news > 0 ? 0.3 : 0) - (hits == 0 && span > 3 ? 1.0 : 0) + q.Shift; return v < LOW ? -1 : v;
        }
        readonly List<Cand> fresh = new List<Cand>();

        /// <summary>
        /// Takes a doubtful triangle and what lies around it away, joins the place again a little differently, and keeps the result
        /// when fewer edges are open and fewer points are loose.
        /// </summary>
        void Search()
        {
            if (live.Count == 0 && loose == 0) return; double now = Cost(), best = now; var top = live.ToList(); int turns = Math.Min(20000, Turns * Math.Min(want, 40 + live.Count + loose)); var ends = byPoint.Keys.ToList(); if (ends.Count == 0) return;
            for (int go = 0; go < turns; go++)
            {
                double heat = Heat * (1 - go / (double)turns); int spot = -1; Cand no = null;
                for (int t = 0; t < 12 && spot < 0; t++)
                {
                    if (live.Count > 0 && Chance() < 0.7) { var q = live[(int)(Chance() * live.Count)]; int gap = 0; foreach (var e in new[] { new[] { q.A, q.B }, new[] { q.B, q.C }, new[] { q.C, q.A } }) if (Get(edge, weld[e[0]], weld[e[1]]) != Get(edge, weld[e[1]], weld[e[0]])) gap++; if (gap == 0 && Chance() < 0.93) continue; spot = weld[Chance() < 0.34 ? q.A : Chance() < 0.5 ? q.B : q.C]; if (Chance() < 0.6) no = q; }
                    else { spot = ends[(int)(Chance() * ends.Count)]; bool idle = byPoint[spot].Any(q => !used[q.A] || !used[q.B] || !used[q.C]); if (!idle && Chance() < 0.9) spot = -1; }
                }
                if (spot < 0) continue; var zone = new HashSet<int> { spot }; if (no != null) { zone.Add(weld[no.A]); zone.Add(weld[no.B]); zone.Add(weld[no.C]); } var off = new List<Cand>(); foreach (int u in zone.ToList()) foreach (var q in byPoint[u]) if (q.Spot >= 0 && !off.Contains(q)) off.Add(q); if (off.Count > 40) continue;
                foreach (var q in off) { Set(q, -1); zone.Add(weld[q.A]); zone.Add(weld[q.B]); zone.Add(weld[q.C]); } if (no != null) no.Ban = true; fresh.Clear(); hw = 0.1 + 0.2 * Chance(); var from = new List<Cand>(); foreach (int u in zone) foreach (var q in byPoint[u]) if (!q.Inside) { q.Inside = true; from.Add(q); }
                Greedy(from, 1.5 * Chance()); if (no != null) no.Ban = no.Never; double then = Cost(); if (then <= now || Chance() < Math.Exp((now - then) / Math.Max(1e-3, heat))) { now = then; if (now < best - 1e-6) { best = now; top = live.ToList(); } continue; }
                foreach (var q in fresh.ToList()) Set(q, -1); foreach (var q in off) Set(q, 1);
            }
            foreach (var q in live.ToList()) Set(q, -1); foreach (var q in top) Set(q, 1);
        }
        sealed class Heap
        {
            readonly List<KeyValuePair<double, Cand>> a = new List<KeyValuePair<double, Cand>>(); public int Count { get { return a.Count; } }
            public void Push(double v, Cand c) { a.Add(new KeyValuePair<double, Cand>(v, c)); int i = a.Count - 1; while (i > 0) { int p = (i - 1) / 2; if (a[p].Key >= a[i].Key) break; var t = a[p]; a[p] = a[i]; a[i] = t; i = p; } }
            public Cand Pop(out double v) { var r = a[0]; v = r.Key; var l = a[a.Count - 1]; a.RemoveAt(a.Count - 1); int n = a.Count; if (n > 0) { a[0] = l; int i = 0; for (;;) { int c = 2 * i + 1; if (c >= n) break; if (c + 1 < n && a[c + 1].Key > a[c].Key) c++; if (a[i].Key >= a[c].Key) break; var t = a[i]; a[i] = a[c]; a[c] = t; i = c; } } return r.Value; }
        }
        /// <summary>
        /// Triangles that join points which do not belong together: they face away from the stored directions of their points or are far
        /// longer than all others around, and at least two of their sides have no neighbour.
        /// </summary>
        public List<int> Odd(bool[] zone = null)
        {
            var r = new List<int>(); for (int t = 0; t < tris.Count; t++)
            {
                int a = tris[t][0], b = tris[t][1], c = tris[t][2]; if (bad[a] && bad[b] && bad[c] || zone != null && !zone[a] && !zone[b] && !zone[c]) continue; int gap = 0; for (int k = 0; k < 3; k++) { int x = weld[tris[t][k]], y = weld[tris[t][(k + 1) % 3]]; if (Get(edge, x, y) != Get(edge, y, x)) gap++; } if (gap < 2) continue;
                var f = Cross(P[b] - P[a], P[c] - P[a]); double l = f.Len, big = Math.Max((P[a] - P[b]).Len, Math.Max((P[b] - P[c]).Len, (P[c] - P[a]).Len)); if (l < 1e-12) continue; double low = 1; foreach (int v in new[] { a, b, c }) if (!bad[v]) low = Math.Min(low, side * Dot(f, D[v]) / l);
                double lim = Math.Max(reach[a], Math.Max(reach[b], reach[c])); if (low < -0.2 && sideSure > 0.9 || low < 0.35 && big > 0.7 * lim || big > 1.6 * lim) r.Add(t);
            }
            return r;
        }
        /// <summary>Takes the wrongly joined triangles beside the damage out, layer by layer, so that their points can be joined again.</summary>
        public int Peel()
        {
            var zone = new bool[N]; for (int i = 0; i < N; i++) if (bad[i] || !used[i]) for (int j = Math.Max(0, i - 200); j <= Math.Min(N - 1, i + 200); j++) zone[j] = true; int all = 0;
            for (int go = 0; go < 12; go++) { var o = Odd(zone); if (o.Count == 0 || all + o.Count > tris.Count / 5) break; for (int k = o.Count - 1; k >= 0; k--) { var t = tris[o[k]]; Enter(t[0], t[1], t[2], -1); have.Remove(Name(weld[t[0]], weld[t[1]], weld[t[2]])); tris.RemoveAt(o[k]); } all += o.Count; }
            if (all > 0) { for (int i = 0; i < N; i++) used[i] = false; foreach (var t in tris) used[t[0]] = used[t[1]] = used[t[2]] = true; FreePoints = 0; for (int i = 0; i < N; i++) { free[i] = !used[i] && !bad[i]; if (free[i]) FreePoints++; } } return all;
        }
        public List<int[]> Kept { get { return first ?? tris; } }

        /// <summary>How good a set of new triangles is as a whole: open edges, loose points and odd triangles cost.</summary>
        internal double[] Energy(IEnumerable<int[]> set, double wide)
        {
            var e = new Dictionary<long, int>(Mix.It); var u = new bool[N]; foreach (var t in first) { for (int k = 0; k < 3; k++) { u[t[k]] = true; Put(e, weld[t[k]], weld[t[(k + 1) % 3]], 1); } } double worth = 0; int n = 0; hw = wide; foreach (var t in set) { n++; for (int k = 0; k < 3; k++) { u[t[k]] = true; Put(e, weld[t[k]], weld[t[(k + 1) % 3]], 1); } worth += Math.Max(-1, Worth(t[0], t[1], t[2])); }
            int open = 0; double len = 0; foreach (var q in e) { int a = (int)(q.Key >> 32), b = (int)q.Key; int back = Get(e, b, a); if (q.Value > back) { open += q.Value - back; len += (P[a] - P[b]).Len; } } int loose = 0; for (int i = 0; i < N; i++) if (free[i] && !u[i]) loose++; return new[] { worth, open, len, loose, n };
        }
        List<int[]> first;

        // surface that is already there, to see when a new triangle would lie on it
        Dictionary<long, List<int[]>> laid, set; double big;
        void Lay(Dictionary<long, List<int[]>> laid, int[] t, HashSet<long> ask) { var m = (P[t[0]] + P[t[1]] + P[t[2]]).By(1 / 3.0); long k = Cell((long)Math.Floor(m.X / big), (long)Math.Floor(m.Y / big), (long)Math.Floor(m.Z / big)); List<int[]> l; if (ask != null && !ask.Contains(k)) return; if (!laid.TryGetValue(k, out l)) laid[k] = l = new List<int[]>(); l.Add(t); }
        void Unlay(Dictionary<long, List<int[]>> laid, int[] t) { var m = (P[t[0]] + P[t[1]] + P[t[2]]).By(1 / 3.0); List<int[]> l; if (laid.TryGetValue(Cell((long)Math.Floor(m.X / big), (long)Math.Floor(m.Y / big), (long)Math.Floor(m.Z / big)), out l)) l.Remove(t); }
        bool Over(Dictionary<long, List<int[]>> laid, int a, int b, int c)
        {
            var m = (P[a] + P[b] + P[c]).By(1 / 3.0); var f = Cross(P[b] - P[a], P[c] - P[a]); double fl = f.Len, size = Math.Sqrt(fl); long x = (long)Math.Floor(m.X / big), y = (long)Math.Floor(m.Y / big), z = (long)Math.Floor(m.Z / big);
            for (int q = 0; q < 27; q++) { List<int[]> l; if (!laid.TryGetValue(Cell(x + q % 3 - 1, y + q / 3 % 3 - 1, z + q / 9 - 1), out l)) continue; foreach (var t in l) { V3 p = P[t[0]], u = P[t[1]] - p, v = P[t[2]] - p, g = Cross(u, v); double gl = g.Len; if (gl < 1e-14 || Dot(f, g) < 0.8 * fl * gl) continue; if (In(m, p, u, v, g, gl, size * 0.04)) return true; var w = (P[t[0]] + P[t[1]] + P[t[2]]).By(1 / 3.0); if (In(w, P[a], P[b] - P[a], P[c] - P[a], f, fl, size * 0.04)) return true; } }
            return false;
        }
        static bool In(V3 m, V3 p, V3 u, V3 v, V3 g, double gl, double tol) { var w = m - p; if (Math.Abs(Dot(w, g)) / gl > tol) return false; double s = Dot(Cross(w, v), g) / (gl * gl), t = Dot(Cross(u, w), g) / (gl * gl); return s > 0.02 && t > 0.02 && s + t < 0.98; }
    }
}
