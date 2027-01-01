// A brother is the same shape stored a second time with other values per point (the wiper of a car and its shadow in the cockpit file).
// It is often damaged too, but in other places: both together are nearly complete.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        sealed class Kin { public string Key; public long Value; public int Rate; }
        sealed class Brother { public int N, C; public float[] Pos, Norm, Uv; public bool[] Doubt, Gone; public uint[] Ix; }
        [ThreadStatic] static bool rawOpen;      // only read and line up the shapes, do not complete them
        static Dictionary<string, List<Kin>> brothers; static readonly Dictionary<string, Brother> brotherData = new Dictionary<string, Brother>(); static readonly List<string> brotherAge = new List<string>();

        static Dictionary<string, List<Kin>> BrotherList()
        {
            lock (donorGate)
            {
                if (brothers != null) return brothers; brothers = new Dictionary<string, List<Kin>>(StringComparer.OrdinalIgnoreCase);
                using (var s = typeof(Archive).Assembly.GetManifestResourceStream("brothers.txt")) if (s != null) using (var r = new StreamReader(s)) for (string l = r.ReadLine(); l != null; l = r.ReadLine())
                            {
                                var c = l.Split('\t'); if (c.Length < 4) continue; string k = c[0] + "|" + c[1]; List<Kin> q; if (!brothers.TryGetValue(k, out q)) brothers[k] = q = new List<Kin>(); q.Add(new Kin { Key = c[2], Value = long.Parse(c[3]), Rate = c.Length > 4 ? int.Parse(c[4]) : 256 });
                            }
                return brothers;
            }
        }

        /// <summary>Reads single shapes of another file without going through all of it.</summary>
        static Archive OpenShapes(string path, IEnumerable<long> at, int rate)
        {
            var x = new Archive(path); x.Data = Load(path); x.P = x.Data.Ptr; x.N = x.Data.Length; x.gapRate = rate;
            foreach (long o in at)
            {
                string decl = null; long s = o - 20; for (int n = 10; n < 400 && s - n - 4 > 0 && decl == null; n++) if (x.I32(s - n - 4) == n) decl = x.Str(s - n - 4, 8, 400); if (decl == null || !decl.StartsWith("/vdecl/", StringComparison.Ordinal)) continue;
                var m = x.TryMesh(decl, s); if (m != null && !m.Intact) { long e = x.NextRecord(m); if (e > 0) x.RepairMesh(m, e); }
            }
            return x;
        }

        Brother Sketch(Mesh m)
        {
            int N = m.VertexCount, st = m.Stride; byte* V = VertexData(m); uint* ix = IndexData(m); var b = new Brother { N = N, C = m.IndexCount, Pos = new float[3 * N], Doubt = new bool[N], Gone = new bool[m.IndexCount / 3], Ix = new uint[m.IndexCount] };
            if (m.NormalAt >= 0) b.Norm = new float[3 * N]; if (m.UvAt >= 0) b.Uv = new float[2 * N];
            for (int i = 0; i < N; i++) { float* f = (float*)(V + (long)i * st + m.PosAt); for (int k = 0; k < 3; k++) b.Pos[3 * i + k] = f[k]; if (b.Norm != null) { f = (float*)(V + (long)i * st + m.NormalAt); for (int k = 0; k < 3; k++) b.Norm[3 * i + k] = f[k]; } if (b.Uv != null) m.Uv(V + (long)i * st, out b.Uv[2 * i], out b.Uv[2 * i + 1]); }
            for (int i = 0; i < m.IndexCount; i++) b.Ix[i] = ix[i];
            if (m.Harm != null) { foreach (int v in Doubtful(m)) b.Doubt[v] = true; foreach (var r in m.Harm.Ranges) for (int t = r[0] / 3; t <= (r[1] - 1) / 3 && t < b.Gone.Length; t++) b.Gone[t] = true; }
            return b;
        }

        /// <summary>Points that are missing, next to a gap, copied from a guess, or empty.</summary>
        HashSet<int> Doubtful(Mesh m)
        {
            var h = m.Harm; var d = new HashSet<int>(h.Points); foreach (int v in h.Maybe) { d.Add(v); if (v > 0) d.Add(v - 1); } foreach (var c in h.Copies) for (int v = c[0]; v < c[1]; v++) d.Add(v); byte* V = VertexData(m); int empty = 0;
            for (int i = 0; i < m.VertexCount; i++) { float* f = (float*)(V + (long)i * m.Stride + m.PosAt); if (f[0] == 0 && f[1] == 0 && f[2] == 0 && ++empty > 0) d.Add(i); } d.RemoveWhere(v => v < 0 || v >= m.VertexCount); return d;
        }

        void UseBrothers(List<Mesh> todo)
        {
            if (NoDonors) return; string full = System.IO.Path.GetFullPath(Path), low = full.ToLowerInvariant(); int cut = low.LastIndexOf("\\car_models\\", StringComparison.Ordinal); if (cut < 0) return; string root = full.Substring(0, cut + 12), here = full.Substring(cut + 12); var list = BrotherList();
            var own = new Dictionary<long, Brother>(); var jobs = new List<KeyValuePair<Mesh, Kin>>();
            foreach (var m in todo) { List<Kin> l; if (m.Harm.Points.Count == 0 && m.Harm.Ranges.Count == 0 && m.Harm.Copies.Count == 0) continue; if (list.TryGetValue(here + "|" + m.VertexOffset, out l)) foreach (var b in l) jobs.Add(new KeyValuePair<Mesh, Kin>(m, b)); }
            if (jobs.Count == 0) return;
            foreach (var g in jobs.GroupBy(j => j.Value.Key)) if (string.Equals(g.Key, here, StringComparison.OrdinalIgnoreCase)) foreach (var j in g) { var m = Meshes.FirstOrDefault(x => x.VertexOffset == j.Value.Value && x.Intact); if (m != null && !own.ContainsKey(m.VertexOffset)) own[m.VertexOffset] = Sketch(m); }
                else
                {
                    bool all; lock (donorGate) all = g.All(j => brotherData.ContainsKey(g.Key + "|" + j.Value.Value)); if (all) continue; string path = System.IO.Path.Combine(root, g.Key); if (!File.Exists(path)) continue;
                    bool was = rawOpen; rawOpen = true;
                    try
                    {
                        using (var x = OpenShapes(path, g.Select(j => j.Value.Value).Distinct().ToList(), g.First().Value.Rate)) foreach (long at in g.Select(j => j.Value.Value).Distinct())
                            {
                                var m = x.Meshes.FirstOrDefault(q => q.VertexOffset == at && q.Intact); var b = m == null ? null : x.Sketch(m);
                                lock (donorGate) { string k = g.Key + "|" + at; brotherData[k] = b; brotherAge.Add(k); while (brotherAge.Count > 60) { brotherData.Remove(brotherAge[0]); brotherAge.RemoveAt(0); } }
                            }
                    }
                    catch (Exception) { }
                    rawOpen = was;
                }
            foreach (var j in jobs)
            {
                if (j.Key.Harm == null) continue; Brother b; if (string.Equals(j.Value.Key, here, StringComparison.OrdinalIgnoreCase)) own.TryGetValue(j.Value.Value, out b); else lock (donorGate) brotherData.TryGetValue(j.Value.Key + "|" + j.Value.Value, out b);
                if (b == null) continue; try { if (Merge(j.Key, b)) { string f = j.Value.Key.Substring(0, j.Value.Key.IndexOf('.')); j.Key.Harm.From = f.Substring(f.IndexOf('\\') + 1).Replace('\\', ' '); if (j.Key.Harm.Points.Count == 0 && j.Key.Harm.Ranges.Count == 0) { j.Key.Note = j.Key.Gaps + (j.Key.Gaps == 1 ? " gap" : " gaps") + " rebuilt with the same shape in " + j.Key.Harm.From; j.Key.Harm = null; j.Key.LostTriangles = j.Key.Guessed = 0; } } } catch (InvalidOperationException) { }
            }
        }

        static bool No(string why) { if (Environment.GetEnvironmentVariable("R3E_TRACE") != null) Console.Error.WriteLine("brother refused: " + why); return false; }
        static double[] FitMove(Brother b, byte* V, Mesh m, List<int> on, double tol, out int hits)
        {
            hits = 0; if (on.Count < 8) return null; var buf = new byte[(long)b.N * m.Stride]; List<int> fits;
            fixed (byte* U = buf) { for (int i = 0; i < b.N; i++) { float* f = (float*)(U + (long)i * m.Stride + m.PosAt); for (int k = 0; k < 3; k++) f[k] = b.Pos[3 * i + k]; } var M = Affine(V, U, m, on, out fits, tol); hits = M == null ? 0 : fits.Count; return M; }
        }
        static Vec At(Brother b, int i) { return new Vec(b.Pos[3 * i], b.Pos[3 * i + 1], b.Pos[3 * i + 2]); }

        /// <summary>Takes everything that is missing here and known in the brother. Values that only this shape has are looked up among its own bytes first.</summary>
        bool Merge(Mesh m, Brother b)
        {
            int N = m.VertexCount, C = m.IndexCount, T = C / 3, st = m.Stride; if (b.N != N || b.C != C || m.Own == null) return No("size"); var h = m.Harm; byte* V = m.Own.Ptr; uint* ix = (uint*)(V + (long)N * st); sizes = null; float fitMid = m.NormalAt < 0 ? 1 : Usual(m); double fitBefore = m.NormalAt < 0 ? 0 : Total(m, fitMid);
            var gone = new bool[T]; foreach (var r in h.Ranges) for (int t = r[0] / 3; t <= (r[1] - 1) / 3 && t < T; t++) gone[t] = true;
            int seen = 0; var same = new int[3]; var turn = new[] { new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 2, 1, 0 } };
            // compared as a set: behind a gap the list can stand a little too early or too late
            Func<uint, uint, uint, long> name = (p, q, r) => (long)p * 2097143 * 2097143 + (long)q * 2097143 + r; var theirs = new HashSet<long>(Mix.It); for (int t = 0; t < T; t++) if (!b.Gone[t]) theirs.Add(name(b.Ix[3 * t], b.Ix[3 * t + 1], b.Ix[3 * t + 2]));
            for (int t = 0; t < T; t++) { if (gone[t]) continue; seen++; uint p = ix[3 * t], q = ix[3 * t + 1], r = ix[3 * t + 2]; if (theirs.Contains(name(p, q, r))) same[0]++; if (theirs.Contains(name(p, r, q))) same[1]++; if (theirs.Contains(name(r, q, p))) same[2]++; }
            int way = Enumerable.Range(0, 3).OrderByDescending(o => same[o]).First(); if (seen < 8 || same[way] < seen * 0.5) return No("triangles " + same[way] + "/" + seen);
            var doubt = Doubtful(m); double size = m.Sphere == null ? 0.5 : Math.Max(0.02, m.Sphere[3]), tol = Math.Min(0.001, Math.Max(2e-5, size * 0.0004)); var known = Enumerable.Range(0, N).Where(i => !doubt.Contains(i) && !b.Doubt[i]).ToList();
            // the numbers in front of the first gap are certain; behind it whole groups can stand at the wrong numbers
            int front = h.Points.Concat(h.Maybe).Concat(h.Copies.Select(c => c[0])).DefaultIfEmpty(N).Min(); double[] M = null; int hits;
            if (known.Count(i => (At(b, i) - PosOf(V, m, i)).Length <= tol) > Math.Max(8, known.Count * 0.1)) M = new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 };
            if (M == null) { M = FitMove(b, V, m, known, tol, out hits); if (M != null && hits < known.Count * 0.8) M = null; }
            if (M == null) { var first = known.Where(i => i < front).ToList(); M = FitMove(b, V, m, first, tol, out hits); if (M != null && (hits < first.Count * 0.9 || first.Count < 24)) M = null; }
            var move = new double[N][]; if (M != null && !Solid(M)) return No("not solid");
            if (M != null) for (int i = 0; i < N; i++) move[i] = M;
            else
            {   // arm and blade can stand in another pose: every connected piece is placed by itself
                var up = Enumerable.Range(0, N).ToArray(); Func<int, int> root = x => { while (up[x] != x) x = up[x] = up[up[x]]; return x; }; for (int t = 0; t < T; t++) if (!b.Gone[t]) { int p = root((int)b.Ix[3 * t]), q = root((int)b.Ix[3 * t + 1]); up[q] = p; q = root((int)b.Ix[3 * t + 2]); up[q] = root(p); }
                var spot = new Grid(); var first = new Dictionary<int, int>(); for (int i = 0; i < N; i++) { if (b.Doubt[i]) continue; int g = spot.Add(At(b, i), 2e-5f), o; if (first.TryGetValue(g, out o)) up[root(i)] = root(o); else first[g] = i; }
                foreach (var g in Enumerable.Range(0, N).Where(i => !b.Doubt[i]).GroupBy(root))
                {
                    var on = g.Where(i => !doubt.Contains(i)).ToList(); if (on.Count < 10) continue; var A = FitMove(b, V, m, on, tol, out hits); if (A == null || hits < on.Count * 0.8 || !Solid(A)) { on = on.Where(i => i < front).ToList(); A = on.Count < 12 ? null : FitMove(b, V, m, on, tol, out hits); if (A == null || hits < on.Count * 0.9 || !Solid(A)) continue; }
                    foreach (int i in g) move[i] = A; if (M == null) M = A;
                }
                if (M == null) return No("no piece fits"); bool[] d = (bool[])b.Doubt.Clone(); for (int i = 0; i < N; i++) if (move[i] == null) d[i] = true; b = new Brother { N = b.N, C = b.C, Pos = b.Pos, Norm = b.Norm, Uv = b.Uv, Ix = b.Ix, Gone = b.Gone, Doubt = d };
            }
            var want = new Vec[N]; for (int i = 0; i < N; i++) if (move[i] != null) want[i] = Map(move[i], At(b, i));
            var todo = new List<int>(); int good = 0; for (int i = 0; i < N; i++) { if (b.Doubt[i]) { if (h.Points.Contains(i)) continue; continue; } bool near = (want[i] - PosOf(V, m, i)).Length <= tol * 2; if (near && !h.Points.Contains(i)) { good++; continue; } todo.Add(i); }
            // a point the file still has stays where it is. Only when most points behind the first gap differ do they stand at wrong numbers;
            // a few that differ mean the other car has another shape there (281 points of the hood of the 911 GT3 R 2022)
            int differ = todo.Count(i => i >= front && !doubt.Contains(i)), behind = Enumerable.Range(front, N - front).Count(i => !doubt.Contains(i) && !b.Doubt[i]); bool shifted = differ * 2 > behind; int before = todo.Count; todo.RemoveAll(i => !doubt.Contains(i) && (i < front || !shifted)); bool other = todo.Count < before;
            if (good < 12) return No("good " + good);
            // the stored bytes of a point that only stands at a wrong number are still there
            long have = Math.Min((long)N * st, Data.Length - m.VertexOffset - 64); byte* S = P + m.VertexOffset; var found = new Dictionary<int, long>(); long hint = -1;
            foreach (int i in todo)
            {
                long best = -1; long top = Math.Min((long)i * st, have - 2 * st), low = Math.Max(0, (long)i * st - Math.Min(120000, (long)N * st)); Func<long, int, bool> fits = (s, k) => k >= 0 && k < N && !b.Doubt[k] && s >= 0 && s + st <= have && (PosOf(S + s, m, 0) - want[k]).Length <= tol;
                if (hint >= 0 && fits(hint, i) && Good(m, S + hint)) best = hint; else for (long s = top; s >= low && best < 0; s--) if (Math.Abs(*(float*)(S + s + m.PosAt) - want[i].X) <= tol && fits(s, i) && (fits(s + st, i + 1) || fits(s - st, i - 1)) && Good(m, S + s)) best = s;
                if (best >= 0) { found[i] = best; hint = best + st; } else hint = -1;
            }
            // kept to go back: a brother whose parts stand in another pose would pull sound points of this shape apart
            var keep = new byte[(long)N * st + (long)C * 4]; fixed (byte* o = keep) NativeBuffer.Copy(V, o, keep.Length); var keepPoints = new HashSet<int>(h.Points); var keepMaybe = new HashSet<int>(h.Maybe); var keepCopies = h.Copies.ToList(); var keepRanges = h.Ranges.ToList();
            var moved = new HashSet<int>(todo.Where(i => !found.ContainsKey(i) && !doubt.Contains(i) && !h.Points.Contains(i))); int wildBefore, liveBefore; var skipBefore = new HashSet<int>(h.Points); skipBefore.UnionWith(doubt); Wild(m, V, ix, gone, skipBefore, moved, out wildBefore, out liveBefore);
            var empty = new HashSet<int>(); var old = new byte[(long)N * st]; fixed (byte* o = old) { NativeBuffer.Copy(V, o, (long)N * st); }
            foreach (int i in todo)
            {
                byte* v = V + (long)i * st; long s; if (found.TryGetValue(i, out s)) { NativeBuffer.Copy(S + s, v, st); h.Points.Remove(i); h.Maybe.Remove(i); continue; }
                for (int k = 0; k < st; k++) v[k] = 0; float* f = (float*)(v + m.PosAt); f[0] = want[i].X; f[1] = want[i].Y; f[2] = want[i].Z; empty.Add(i); h.Points.Remove(i); h.Maybe.Remove(i);
            }
            foreach (int i in Enumerable.Range(0, N)) if (!b.Doubt[i]) h.Maybe.Remove(i);
            h.Copies.RemoveAll(c => Enumerable.Range(c[0], c[1] - c[0]).All(i => !b.Doubt[i]));
            // triangles
            for (int t = 0; t < T; t++) if (!b.Gone[t]) { bool sane = true; for (int k = 0; k < 3; k++) sane &= b.Ix[3 * t + k] < N; if (!sane || other && !shifted && !gone[t]) continue; for (int k = 0; k < 3; k++) ix[3 * t + k] = b.Ix[3 * t + turn[way][k]]; gone[t] = false; }
            h.Ranges.Clear(); for (int t = 0; t < T; t++) if (gone[t]) { int e = t; while (e < T && gone[e]) e++; h.Ranges.Add(new[] { 3 * t, 3 * e }); t = e; }
            if (empty.Count > 0) FillValues(m, b, move, empty, h.Points, gone);
            int wildAfter, liveAfter; Wild(m, V, ix, gone, h.Points, moved, out wildAfter, out liveAfter);
            if (Environment.GetEnvironmentVariable("R3E_TRACE") != null) Console.Error.WriteLine("brother " + m.Name + ": stretched before " + wildBefore + "/" + liveBefore + " after " + wildAfter + "/" + liveAfter);
            double fitAfter = m.NormalAt < 0 ? 0 : Total(m, fitMid);
            if (wildAfter > wildBefore + 5 && wildAfter > 2 * wildBefore || fitAfter > fitBefore + 3)
            {
                fixed (byte* o = keep) NativeBuffer.Copy(o, V, keep.Length); h.Points.Clear(); h.Points.UnionWith(keepPoints); h.Maybe.Clear(); h.Maybe.UnionWith(keepMaybe); h.Copies.Clear(); h.Copies.AddRange(keepCopies); h.Ranges.Clear(); h.Ranges.AddRange(keepRanges);
                return No("more stretched triangles");
            }
            return true;
        }

        /// <summary>Triangles far longer than the usual ones of this shape, among those that stand, touch no unknown point and touch a point the brother moved.</summary>
        static void Wild(Mesh m, byte* V, uint* ix, bool[] gone, HashSet<int> skip, HashSet<int> touch, out int wild, out int live)
        {
            var len = new List<float>(); var all = new List<float>(); int N = m.VertexCount;
            for (int t = 0; t < gone.Length; t++)
            {
                if (gone[t]) continue; int x = (int)ix[3 * t], y = (int)ix[3 * t + 1], z = (int)ix[3 * t + 2]; if (x >= N || y >= N || z >= N || skip.Contains(x) || skip.Contains(y) || skip.Contains(z)) continue;
                Vec p = PosOf(V, m, x), q = PosOf(V, m, y), r = PosOf(V, m, z); float e = Math.Max((p - q).Length, Math.Max((q - r).Length, (r - p).Length)); all.Add(e); if (touch.Contains(x) || touch.Contains(y) || touch.Contains(z)) len.Add(Math.Max((p - q).Length, Math.Max((q - r).Length, (r - p).Length)));
            }
            live = len.Count; wild = 0; if (all.Count < 8 || live == 0) return; var s = all.OrderBy(v => v).ToList(); float mid = s[s.Count / 2], lim = Math.Max(6 * mid, 1e-3f); wild = len.Count(v => v > lim);
        }

        /// <summary>Values of points whose place came from the brother: directions from it or from the surface, the rest from the neighbours.</summary>
        static bool Solid(double[] M)
        {
            double d = M[0] * (M[5] * M[10] - M[6] * M[9]) - M[1] * (M[4] * M[10] - M[6] * M[8]) + M[2] * (M[4] * M[9] - M[5] * M[8]); if (Math.Abs(d) > 0.2 && Math.Abs(d) < 5) return true;
            // the same shape stored smaller or larger and turned (the left wiper of the McLaren 570S GT4 is the cockpit copy at 0.18): a turn with one scale
            double ax = Math.Sqrt(M[0] * M[0] + M[4] * M[4] + M[8] * M[8]), ay = Math.Sqrt(M[1] * M[1] + M[5] * M[5] + M[9] * M[9]), az = Math.Sqrt(M[2] * M[2] + M[6] * M[6] + M[10] * M[10]);
            double k = (ax + ay + az) / 3; if (k < 0.02 || k > 50 || Math.Abs(ax - k) > 0.03 * k || Math.Abs(ay - k) > 0.03 * k || Math.Abs(az - k) > 0.03 * k) return false;
            double xy = (M[0] * M[1] + M[4] * M[5] + M[8] * M[9]) / (k * k), xz = (M[0] * M[2] + M[4] * M[6] + M[8] * M[10]) / (k * k), yz = (M[1] * M[2] + M[5] * M[6] + M[9] * M[10]) / (k * k);
            return Math.Abs(xy) < 0.03 && Math.Abs(xz) < 0.03 && Math.Abs(yz) < 0.03;
        }
        void FillValues(Mesh m, Brother b, double[][] move, HashSet<int> empty, HashSet<int> still, bool[] gone)
        {
            int N = m.VertexCount, st = m.Stride; byte* V = m.Own.Ptr; uint* ix = (uint*)(V + (long)N * st); var next = new Dictionary<int, HashSet<int>>(); foreach (int i in empty) next[i] = new HashSet<int>();
            for (int t = 0; t < gone.Length; t++) if (!gone[t]) for (int k = 0; k < 3; k++) { HashSet<int> l; int a = (int)ix[3 * t + k]; if (next.TryGetValue(a, out l)) { l.Add((int)ix[3 * t + (k + 1) % 3]); l.Add((int)ix[3 * t + (k + 2) % 3]); } }
            // the same place in space is as good as a neighbour
            var spot = new Grid(); var at = new int[N]; var of = new Dictionary<int, List<int>>(); for (int i = 0; i < N; i++) { if (still.Contains(i)) { at[i] = -1; continue; } at[i] = spot.Add(PosOf(V, m, i), 2e-5f); List<int> l; if (!of.TryGetValue(at[i], out l)) of[at[i]] = l = new List<int>(); l.Add(i); }
            // is the picture layout the same in the brother?
            bool uv = false; if (b.Uv != null && m.UvAt >= 0) { int eq = 0, n = 0; for (int i = 0; i < N; i++) { if (empty.Contains(i) || still.Contains(i) || b.Doubt[i]) continue; float x, y; m.Uv(V + (long)i * st, out x, out y); n++; if (Math.Abs(x - b.Uv[2 * i]) + Math.Abs(y - b.Uv[2 * i + 1]) < 4e-3) eq++; } uv = n > 8 && eq > n * 0.95; }
            var open = new HashSet<int>(empty); var floats = new List<int>(); foreach (int u in m.Floats) if (u < m.PosAt || u >= m.PosAt + 12) floats.Add(u);
            while (open.Count > 0)
            {
                var now = new List<int>(); foreach (int i in open)
                {
                    var from = of[at[i]].Where(o => !open.Contains(o)).ToList(); if (from.Count == 0) from = next[i].Where(o => !open.Contains(o) && !still.Contains(o)).ToList(); if (from.Count == 0) continue;
                    byte* v = V + (long)i * st; var p = PosOf(V, m, i); NativeBuffer.Copy(V + (long)from[0] * st, v, st); foreach (int u in floats) { double s = 0; foreach (int o in from) s += *(float*)(V + (long)o * st + u); *(float*)(v + u) = (float)(s / from.Count); } float* f = (float*)(v + m.PosAt); f[0] = p.X; f[1] = p.Y; f[2] = p.Z; now.Add(i);
                }
                if (now.Count == 0)
                {   // a loose piece: start from the nearest known point
                    int i = open.First(); var p = PosOf(V, m, i); int best = -1; float off = float.MaxValue; for (int o = 0; o < N; o++) { if (open.Contains(o) || still.Contains(o)) continue; float d = (PosOf(V, m, o) - p).Length; if (d < off) { off = d; best = o; } } if (best < 0) return;
                    NativeBuffer.Copy(V + (long)best * st, V + (long)i * st, st); float* f = (float*)(V + (long)i * st + m.PosAt); f[0] = p.X; f[1] = p.Y; f[2] = p.Z; now.Add(i);
                }
                foreach (int i in now) open.Remove(i);
            }
            if (uv) foreach (int i in empty) if (!m.UvHalf) { float* f = (float*)(V + (long)i * st + m.UvAt); f[0] = b.Uv[2 * i]; f[1] = 1 - b.Uv[2 * i + 1]; }
            if (m.NormalAt < 0) return; var sum = new Dictionary<int, Vec>(); double side = 0;
            for (int t = 0; t < gone.Length; t++) if (!gone[t])
                {
                    int x = (int)ix[3 * t], y = (int)ix[3 * t + 1], z = (int)ix[3 * t + 2]; if (still.Contains(x) || still.Contains(y) || still.Contains(z)) continue; var n = Vec.Cross(PosOf(V, m, y) - PosOf(V, m, x), PosOf(V, m, z) - PosOf(V, m, x)); if (n.Length < 1e-14f) continue;
                    foreach (int i in new[] { x, y, z }) if (empty.Contains(i)) { Vec o; sum.TryGetValue(i, out o); sum[i] = o + n; } else { float* f = (float*)(V + (long)i * st + m.NormalAt); side += Vec.Dot(n, new Vec(f[0], f[1], f[2])) / n.Length; }
                }
            foreach (int i in empty)
            {
                Vec n; var M = move[i]; if (b.Norm != null && !b.Doubt[i] && M != null) { double x = b.Norm[3 * i], y = b.Norm[3 * i + 1], z = b.Norm[3 * i + 2]; n = new Vec((float)(M[0] * x + M[1] * y + M[2] * z), (float)(M[4] * x + M[5] * y + M[6] * z), (float)(M[8] * x + M[9] * y + M[10] * z)); }
                else { if (!sum.TryGetValue(i, out n)) continue; if (side < 0) n = Times(n, -1); }
                if (!(n.Length > 1e-14f)) continue; n = Unit(n); float* f = (float*)(V + (long)i * st + m.NormalAt); f[0] = n.X; f[1] = n.Y; f[2] = n.Z;
            }
        }

        /// <summary>Compares all shapes of all cars and writes which damaged shape has which brothers.</summary>
        public static void FindBrothers(string carModels, string output, Action<string> say)
        {
            var all = new List<object[]>(); var gate = new object(); carModels = carModels.TrimEnd('\\'); var files = Directory.GetFiles(carModels, "*_template.kluns.public", SearchOption.AllDirectories).Where(f => !f.Contains("simulation")).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            System.Threading.Tasks.Parallel.ForEach(files, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, f =>
            {
                rawOpen = true; try
                {
                    using (var x = Open(f)) foreach (var m in x.Meshes)
                        {
                            if (!m.Intact || m.VertexCount < 24) continue; int v, c; x.Stored(m, out v, out c); if (v != m.VertexCount || c != m.IndexCount) continue; uint* ix = x.IndexData(m); var gone = new HashSet<int>(); if (m.Harm != null) foreach (var r in m.Harm.Ranges) for (int t = r[0] / 3; t <= (r[1] - 1) / 3; t++) gone.Add(t);
                            // the 48 smallest numbers made from the triangles stand for the whole list
                            var low = new SortedSet<ulong>(); for (int t = 0; t < c / 3; t++) { if (gone.Contains(t)) continue; uint p = ix[3 * t], q = ix[3 * t + 1], s = ix[3 * t + 2], k; if (p > q) { k = p; p = q; q = k; } if (q > s) { k = q; q = s; s = k; } if (p > q) { k = p; p = q; q = k; } ulong z = unchecked(((ulong)p * 73856093UL ^ (ulong)q * 19349663UL << 7 ^ (ulong)s * 83492791UL << 17) * 0x9E3779B97F4A7C15UL); z ^= z >> 29; if (low.Count < 48) low.Add(z); else if (z < low.Max) { low.Add(z); if (low.Count > 48) low.Remove(low.Max); } }
                            lock (gate) all.Add(new object[] { f.Substring(carModels.Length + 1), m.VertexOffset, v + "/" + c, m.Stride, m.Gaps, low.ToArray(), m.Harm == null ? 0 : m.Harm.Points.Count + gone.Count, x.gapRate < 0 ? 256 : x.gapRate });
                        }
                }
                catch (Exception e) { say(f + ": " + e.Message); }
                rawOpen = false;
            });
            var sb = new StringBuilder(); int hurt = 0; foreach (var g in all.GroupBy(a => (string)a[2])) foreach (var a in g.Where(a => (int)a[6] > 0).OrderBy(a => (string)a[0], StringComparer.Ordinal).ThenBy(a => (long)a[1]))
                {
                    string car = System.IO.Path.GetDirectoryName((string)a[0]); var mine = (ulong[])a[5];
                    var like = g.Where(o => o != a && ((ulong[])o[5]).Intersect(mine).Count() >= 24).OrderBy(o => System.IO.Path.GetDirectoryName((string)o[0]) == car ? 0 : 1).ThenBy(o => (int)o[6]).ThenBy(o => (string)o[0], StringComparer.Ordinal).ThenBy(o => (long)o[1]).Take(3).ToList(); if (like.Count == 0) continue; hurt++;
                    foreach (var o in like) sb.Append(a[0]).Append('\t').Append(a[1]).Append('\t').Append(o[0]).Append('\t').Append(o[1]).Append('\t').Append(o[7]).Append("\r\n");
                }
            File.WriteAllText(output, sb.ToString()); say(hurt + " damaged shapes have a brother");
        }
    }
}