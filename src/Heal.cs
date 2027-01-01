// Finds the true place of points and triangles that are missing in repaired meshes.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace R3E
{
    public struct Vec
    {
        public float X, Y, Z; public Vec(float x, float y, float z) { X = x; Y = y; Z = z; }
        public static Vec operator -(Vec a, Vec b) { return new Vec(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        public static Vec operator +(Vec a, Vec b) { return new Vec(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static Vec Cross(Vec a, Vec b) { return new Vec(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X); }
        public static float Dot(Vec a, Vec b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
        public float Length { get { return (float)Math.Sqrt((double)X * X + (double)Y * Y + (double)Z * Z); } }
        public bool Near(Vec b, float tol) { return Math.Abs(X - b.X) <= tol && Math.Abs(Y - b.Y) <= tol && Math.Abs(Z - b.Z) <= tol; }
    }

    /// <summary>Pairs of neighbouring numbers get very similar keys; this spreads them.</summary>
    sealed class Mix : IEqualityComparer<long>
    {
        public static readonly Mix It = new Mix(); public bool Equals(long a, long b) { return a == b; }
        public int GetHashCode(long v) { unchecked { ulong x = (ulong)v * 0x9E3779B97F4A7C15UL; return (int)(x >> 32); } }
    }

    /// <summary>What is missing in a mesh: points, and ranges of the triangle list (first index, end index).</summary>
    public sealed class Damage
    {
        public HashSet<int> Points = new HashSet<int>(), Maybe = new HashSet<int>();      // Maybe: first point after a gap, its position can be cut
        public List<int[]> Ranges = new List<int[]>();
        public Dictionary<int, List<Vec>> Hints = new Dictionary<int, List<Vec>>();      // positions read from half a point that is left beside a gap
        public List<Cut> Cuts = new List<Cut>(); public List<int[]> Copies = new List<int[]>();      // Copies: points that were taken from earlier data (first, end, length of the match)
        internal HashSet<int> Open; internal bool[] Missing; internal string From; internal bool Listed;      // Listed: the triangles came from an undamaged copy
        public int Copied, Fitted, Guessed, Dropped, TriLost, TriBack;
    }

    /// <summary>Bytes left beside a gap: the start of point First followed by the end of point Last. Where one becomes the other is unknown.</summary>
    public sealed class Cut { public int First, Last; public byte[] Left; }

    public unsafe sealed partial class Archive
    {
        void HealAll()
        {
            var todo = Meshes.Where(m => m.Intact && m.Harm != null).ToList(); if (todo.Count == 0) return; var first = todo.ToDictionary(m => m, m => m.IndexCount / 3); foreach (var m in todo) m.Stored = m.IndexCount / 3;
            if (rawOpen) return; try { UseTwins(todo); } catch (Exception) { } todo.RemoveAll(m => m.Harm == null);
            var sure = new Dictionary<Mesh, bool[]>(); front.Clear(); foreach (var m in todo) { var d = new bool[m.VertexCount]; int fv = m.VertexCount; foreach (int v in Doubtful(m)) { d[v] = true; fv = Math.Min(fv, v); } sure[m] = d; front[m] = new[] { m.Harm.Ranges.Count == 0 ? m.IndexCount / 3 : m.Harm.Ranges.Min(r => r[0]) / 3, fv }; }
            try { UseOrders(todo); } catch (Exception) { } foreach (var m in todo) if (m.Harm == null) sure.Remove(m); todo.RemoveAll(m => m.Harm == null); try { UseBrothers(todo); } catch (Exception) { } todo.RemoveAll(m => m.Harm == null); try { UseMates(todo, sure); } catch (Exception) { } todo.RemoveAll(m => m.Harm == null); if (todo.Count == 0) { foreach (var kv in sure) Sheets(kv.Key, kv.Value); return; }
            Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = Limits.Threads }, m =>
            {
                try { Heal(m, Meshes); }
                catch (Exception)
                {   // never lose a whole car over one part: leave out what is missing in it
                    var h = m.Harm; h.Open = h.Points; h.Missing = new bool[m.IndexCount / 3 + 1]; foreach (var r in h.Ranges) for (int t = r[0] / 3; t <= (r[1] - 1) / 3 && t < h.Missing.Length; t++) h.Missing[t] = true;
                }
            });
            var healed = new Dictionary<Mesh, HashSet<int>>(); foreach (var m in todo) { Finish(m); healed[m] = m.Harm.Points; m.Shaky = new HashSet<int>(m.Harm.Points); bool[] sh; if (sure.TryGetValue(m, out sh)) for (int i = 0; i < sh.Length; i++) if (sh[i]) m.Shaky.Add(i); m.Harm = null; }
            if (Environment.GetEnvironmentVariable("NOSHIFT") == null) foreach (var m in todo) try { Drift(m); Renumber(m); } catch (Exception) { }
            foreach (var m in todo) try { Zeros(m, healed[m]); } catch (Exception) { }
            foreach (var m in todo) if (!Replace(m)) try { Graft(m, healed[m]); } catch (Exception) { }
            if (Environment.GetEnvironmentVariable("NORELAX") == null) foreach (var kv in sure) if (kv.Key.Intact && (kv.Key.Note == null || !kv.Key.Note.StartsWith("replaced", StringComparison.Ordinal) && !kv.Key.Note.Contains("made again"))) { HashSet<int> h; healed.TryGetValue(kv.Key, out h); try { Relax(kv.Key, kv.Value, h); } catch (Exception) { } }
            foreach (var kv in sure) if (kv.Key.Intact && (kv.Key.Note == null || !kv.Key.Note.StartsWith("replaced", StringComparison.Ordinal))) Sheets(kv.Key, kv.Value);
            Cleaner(sure);
            foreach (var kv in sure) if (kv.Key.Intact && kv.Key.BoneAt < 0 && (kv.Key.Note == null || !kv.Key.Note.Contains("made again"))) try { Halves(kv.Key); } catch (Exception) { }
            foreach (var kv in sure) if (kv.Key.BoneAt >= 0 && kv.Key.Intact && (kv.Key.Note == null || !kv.Key.Note.Contains("made again") && !kv.Key.Note.StartsWith("taken from", StringComparison.Ordinal) && !kv.Key.Note.StartsWith("replaced", StringComparison.Ordinal)))
            {
                var r = new bool[kv.Key.VertexCount]; for (int i = 0; i < r.Length && i < kv.Value.Length; i++) r[i] = kv.Value[i]; HashSet<int> h; if (healed.TryGetValue(kv.Key, out h)) foreach (int i in h) if (i < r.Length) r[i] = true; kv.Key.Rebuilt = r;
            }
            foreach (var kv in sure) if (kv.Key.Intact && (kv.Key.Note == null || !kv.Key.Note.StartsWith("replaced", StringComparison.Ordinal) && !kv.Key.Note.Contains("made again") && !kv.Key.Note.StartsWith("taken from", StringComparison.Ordinal))) try { Loose(kv.Key, kv.Value); } catch (Exception) { }
            if (Environment.GetEnvironmentVariable("NOCOVER") == null) try { Covers(first, healed); } catch (Exception) { }
        }

        static string Bare(Mesh m) { var n = (m.Name ?? "").Split((char)47).Last().ToLowerInvariant(); return n; }
        static bool LampGlass(Mesh m) { var n = Bare(m); return n.Contains("light") && n.Contains("glass") || n.Contains("lamp") && n.Contains("glass"); }
        static string Other(string n)
        {   // the same part on the other side of the car
            var sw = new[] { new[] { "lf_", "rf_" }, new[] { "lr_", "rr_" }, new[] { "left", "right" }, new[] { "_l_", "_r_" } };
            foreach (var p in sw) { if (n.StartsWith(p[0]) || p[0].Length > 3 && n.Contains(p[0])) return n.Replace(p[0], p[1]); if (n.StartsWith(p[1]) || p[1].Length > 3 && n.Contains(p[1])) return n.Replace(p[1], p[0]); }
            return null;
        }

        /// <summary>
        /// A lamp glass that lost some triangles while the same glass on the other side of the car came through whole
        /// (same number of points and triangles in the file): the mirror image of the whole one is exact, a patched hole is not.
        /// </summary>
        bool TwinIsWhole(Mesh m, Dictionary<Mesh, int> first)
        {
            int mine; if (!first.TryGetValue(m, out mine) || m.IndexCount / 3 >= mine) return false; string on = Other(Bare(m)); if (on == null) return false;
            var tw = Meshes.FirstOrDefault(q => q != m && q.Intact && q.Stride == m.Stride && q.Decl == m.Decl && Bare(q) == on); if (tw == null || tw.VertexCount != m.VertexCount) return false;
            int theirs; if (first.TryGetValue(tw, out theirs)) return theirs == mine && tw.IndexCount / 3 >= theirs; return tw.IndexCount / 3 == mine;
        }

        /// <summary>
        /// Lamp glass that lost most of its triangles and many of its points (in both lamps) cannot be repaired piece by piece.
        /// Its good points, with the mirrored good points of the lamp on the other side, still show where the glass is:
        /// the glass is closed again over them as one smooth cover. Each point keeps its own place in the picture.
        /// </summary>
        void Covers(Dictionary<Mesh, int> first, Dictionary<Mesh, HashSet<int>> healed)
        {
            var want = first.Where(kv => kv.Key.Intact && kv.Key.BoneAt < 0 && kv.Key.NormalAt >= 0 && kv.Value >= 8 && LampGlass(kv.Key) && (kv.Key.IndexCount / 3 < kv.Value * 0.35f || TwinIsWhole(kv.Key, first)) && (kv.Key.Note == null || !kv.Key.Note.Contains("made again"))).Select(kv => kv.Key).ToList();
            if (want.Count == 0) return;
            var good = new Dictionary<Mesh, List<byte[]>>();
            Func<Mesh, List<byte[]>> Good = m =>
            {
                List<byte[]> r; if (good.TryGetValue(m, out r)) return r; r = new List<byte[]>(); byte* V = VertexData(m); int st = m.Stride; HashSet<int> h; healed.TryGetValue(m, out h);
                var seen = new Grid(); for (int i = 0; i < m.VertexCount; i++)
                {
                    if (h != null && h.Contains(i)) continue; var p = PosOf(V, m, i); if (!(p.Length > 1e-3f) || float.IsNaN(p.X) || p.Length > 50) continue;
                    float* nn = (float*)(V + (long)i * st + m.NormalAt); float nl = (float)Math.Sqrt(nn[0] * nn[0] + nn[1] * nn[1] + nn[2] * nn[2]); if (nl < 0.5f || nl > 1.5f) continue;
                    if (seen.Find(p, 0.0005f) >= 0) continue; seen.Add(p, 0.0005f); var b = new byte[st]; for (int k = 0; k < st; k++) b[k] = V[(long)i * st + k]; r.Add(b);
                }
                good[m] = r; return r;
            };
            foreach (var m in want)
            {
                int st = m.Stride; var pts = new List<byte[]>(Good(m)); string on = Other(Bare(m)); int fromTwin = 0;
                Mesh tw = on == null ? null : Meshes.FirstOrDefault(q => q != m && q.Intact && q.Stride == st && q.PosAt == m.PosAt && q.NormalAt == m.NormalAt && q.UvAt == m.UvAt && Bare(q) == on);
                int twFirst; bool twWhole = tw != null && (!first.TryGetValue(tw, out twFirst) || tw.IndexCount / 3 >= twFirst * 0.97f) && tw.IndexCount >= 24;
                if (twWhole)
                {   // the lamp on the other side is whole: this one is made again as its mirror image
                    int S = tw.VertexCount; byte* U = VertexData(tw); uint* jx = IndexData(tw); long vb2 = (long)S * st; var cp = new NativeBuffer(vb2 + 4L * tw.IndexCount); NativeBuffer.Copy(U, cp.Ptr, vb2);
                    for (int j = 0; j < S; j++) { byte* v = cp.Ptr + (long)j * st; float* f = (float*)(v + m.PosAt); f[0] = -f[0]; foreach (int u in m.Units) { float* g = (float*)(v + u); g[0] = -g[0]; } }
                    uint* oo = (uint*)(cp.Ptr + vb2); for (int k = 0; k + 2 < tw.IndexCount; k += 3) { oo[k] = jx[k]; oo[k + 1] = jx[k + 2]; oo[k + 2] = jx[k + 1]; }
                    if (m.Own != null) m.Own.Dispose(); m.Own = cp; m.VertexCount = S; m.IndexCount = tw.IndexCount; m.LostTriangles = 0; m.Note += "; made again as the mirror image of " + on.Replace("shape", ""); continue;
                }
                if (tw != null)
                {
                    var mine = new Grid(); foreach (var b in pts) fixed (byte* p = b) mine.Add(PosOf(p, m, 0), 0.003f);
                    var mirrored = new List<byte[]>(); int match = 0;
                    foreach (var src in Good(tw))
                    {
                        var b = (byte[])src.Clone(); fixed (byte* p = b) { float* f = (float*)(p + m.PosAt); f[0] = -f[0]; foreach (int u in m.Units) { float* g = (float*)(p + u); g[0] = -g[0]; } if (mine.Find(PosOf(p, m, 0), 0.003f) >= 0) match++; } mirrored.Add(b);
                    }
                    int own = pts.Count; int ownMatch = 0; var their = new Grid(); foreach (var b in mirrored) fixed (byte* p = b) their.Add(PosOf(p, m, 0), 0.003f); foreach (var b in pts) fixed (byte* p = b) if (their.Find(PosOf(p, m, 0), 0.003f) >= 0) ownMatch++;
                    if (own == 0 || ownMatch >= own * 0.5f || match >= mirrored.Count * 0.5f) { foreach (var b in mirrored) fixed (byte* p = b) if (mine.Find(PosOf(p, m, 0), 0.003f) < 0) { pts.Add(b); mine.Add(PosOf(p, m, 0), 0.003f); fromTwin++; } }
                }
                if (pts.Count < 6) continue;
                var P = pts.Select(b => { fixed (byte* p = b) return PosOf(p, m, 0); }).ToList();
                // stray points far from the rest are left out
                var c0 = new Vec(P.Average(q => q.X), P.Average(q => q.Y), P.Average(q => q.Z)); var dist = P.Select(q => (q - c0).Length).OrderBy(q => q).ToList(); float lim = dist[dist.Count / 2] * 3 + 0.01f;
                var keep = Enumerable.Range(0, P.Count).Where(i => (P[i] - c0).Length <= lim).ToList(); if (keep.Count < 6) continue;
                pts = keep.Select(i => pts[i]).ToList(); P = keep.Select(i => P[i]).ToList();
                var c = new Vec(P.Average(q => q.X), P.Average(q => q.Y), P.Average(q => q.Z));
                double[,] C = new double[3, 3]; foreach (var q in P) { double[] d = { q.X - c.X, q.Y - c.Y, q.Z - c.Z }; for (int a = 0; a < 3; a++) for (int b = 0; b < 3; b++) C[a, b] += d[a] * d[b]; }
                Func<double[], double[]> mul = v => new[] { C[0, 0] * v[0] + C[0, 1] * v[1] + C[0, 2] * v[2], C[1, 0] * v[0] + C[1, 1] * v[1] + C[1, 2] * v[2], C[2, 0] * v[0] + C[2, 1] * v[1] + C[2, 2] * v[2] };
                Func<double[], double[]> unit = v => { double l = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]); return l < 1e-30 ? v : new[] { v[0] / l, v[1] / l, v[2] / l }; };
                var e1 = unit(new[] { 0.577, 0.577, 0.577 }); for (int k = 0; k < 60; k++) e1 = unit(mul(e1));
                var e2 = unit(new[] { e1[1] - e1[2], e1[2] - e1[0], e1[0] - e1[1] }); for (int k = 0; k < 60; k++) { var x = mul(e2); double d = x[0] * e1[0] + x[1] * e1[1] + x[2] * e1[2]; e2 = unit(new[] { x[0] - d * e1[0], x[1] - d * e1[1], x[2] - d * e1[2] }); }
                Vec A1 = new Vec((float)e1[0], (float)e1[1], (float)e1[2]), A2 = new Vec((float)e2[0], (float)e2[1], (float)e2[2]); Vec n = Vec.Cross(A1, A2); n = new Vec(n.X / n.Length, n.Y / n.Length, n.Z / n.Length);
                // face the way most stored directions face
                float sum = 0; foreach (var b in pts) fixed (byte* p = b) { float* f = (float*)(p + m.NormalAt); sum += f[0] * n.X + f[1] * n.Y + f[2] * n.Z; } if (sum < 0) n = new Vec(-n.X, -n.Y, -n.Z);
                // one point for each place seen from the front: the frontmost
                var flat = new Dictionary<long, int>(); for (int i = 0; i < P.Count; i++)
                {
                    var d = P[i] - c; long key = ((long)Math.Round(Vec.Dot(d, A1) / 0.003f) << 32) ^ (uint)(int)Math.Round(Vec.Dot(d, A2) / 0.003f); int j;
                    if (!flat.TryGetValue(key, out j) || Vec.Dot(P[i], n) > Vec.Dot(P[j], n)) flat[key] = i;
                }
                var use = flat.Values.OrderBy(i => i).ToList(); if (use.Count < 4) continue;
                var X = use.Select(i => (double)Vec.Dot(P[i] - c, A1)).ToArray(); var Y = use.Select(i => (double)Vec.Dot(P[i] - c, A2)).ToArray();
                Corner(m, pts, P, use, ref X, ref Y, c, A1, A2);
                var tris = Delaunay(X, Y); if (tris.Count < 2) continue;
                int Nn = use.Count; long vb = (long)Nn * st; var buf = new NativeBuffer(vb + 4L * 3 * tris.Count);
                for (int k = 0; k < Nn; k++) { var src = pts[use[k]]; byte* v = buf.Ptr + (long)k * st; for (int q = 0; q < st; q++) v[q] = src[q]; float* f = (float*)(v + m.NormalAt); f[0] = n.X; f[1] = n.Y; f[2] = n.Z; float* ps = (float*)(v + m.PosAt); float dd = (ps[0] - c.X) * n.X + (ps[1] - c.Y) * n.Y + (ps[2] - c.Z) * n.Z; ps[0] -= dd * n.X; ps[1] -= dd * n.Y; ps[2] -= dd * n.Z; }      /* the few good points scatter a little around the glass: laid onto one plane the cover has no folds */
                uint* o = (uint*)(buf.Ptr + vb); int w = 0;
                foreach (var tr in tris)
                {
                    Vec a = P[use[tr[0]]], b = P[use[tr[1]]], cc = P[use[tr[2]]]; bool flip = Vec.Dot(Vec.Cross(b - a, cc - a), n) < 0;
                    o[w++] = (uint)tr[0]; o[w++] = (uint)(flip ? tr[2] : tr[1]); o[w++] = (uint)(flip ? tr[1] : tr[2]);
                }
                if (m.Own != null) m.Own.Dispose(); m.Own = buf; m.VertexCount = Nn; m.IndexCount = w; m.LostTriangles = 0;
                m.Note += "; glass closed again over its " + (Nn - fromTwin < 0 ? 0 : Nn) + " good points" + (fromTwin > 0 ? " (with the lamp on the other side)" : "");
            }
        }

        /// <summary>
        /// A cover closed over few points can lack one corner: a long edge then cuts across it. Its two neighbours, made longer, meet in the corner.
        /// Used only when the corner lies inside the ball that the file stores for the part.
        /// </summary>
        void Corner(Mesh m, List<byte[]> pts, List<Vec> P, List<int> use, ref double[] X, ref double[] Y, Vec c, Vec A1, Vec A2)
        {
            if (m.Sphere == null || m.UvAt < 0) return; double[] x = X, y = Y; int n = x.Length; if (n < 5) return;
            var order = Enumerable.Range(0, n).OrderBy(i => x[i]).ThenBy(i => y[i]).ToList(); var hull = new List<int>(); Func<int, int, int, double> turn = (p, q, r) => (x[q] - x[p]) * (y[r] - y[p]) - (y[q] - y[p]) * (x[r] - x[p]);
            for (int pass = 0; pass < 2; pass++) { int from = hull.Count; foreach (int i in order) { while (hull.Count >= from + 2 && turn(hull[hull.Count - 2], hull[hull.Count - 1], i) <= 0) hull.RemoveAt(hull.Count - 1); hull.Add(i); } hull.RemoveAt(hull.Count - 1); order.Reverse(); }
            int H = hull.Count; if (H < 4) return; double area = 0, wide = 0; for (int k = 0; k < H; k++) { int p = hull[k], q = hull[(k + 1) % H]; area += x[p] * y[q] - x[q] * y[p]; foreach (int r in hull) wide = Math.Max(wide, Math.Sqrt((x[p] - x[r]) * (x[p] - x[r]) + (y[p] - y[r]) * (y[p] - y[r]))); } area /= 2;
            // the wide end of a cut-off corner; tiny edges next to it do not tell a direction, the next one that is long enough does
            double bestAdd = 0, bx = 0, by = 0; for (int k = 0; k < H; k++)
            {
                int p = hull[k], q = hull[(k + 1) % H]; double len = Math.Sqrt((x[p] - x[q]) * (x[p] - x[q]) + (y[p] - y[q]) * (y[p] - y[q])); if (len < 0.25 * wide) continue; int p0 = -1, q0 = -1;
                for (int z = 1; z < H - 1 && p0 < 0; z++) { int o = hull[(k - z + H) % H]; if (o != q && Math.Sqrt((x[p] - x[o]) * (x[p] - x[o]) + (y[p] - y[o]) * (y[p] - y[o])) > 0.12 * wide) p0 = o; } for (int z = 2; z < H && q0 < 0; z++) { int o = hull[(k + z) % H]; if (o != p && Math.Sqrt((x[q] - x[o]) * (x[q] - x[o]) + (y[q] - y[o]) * (y[q] - y[o])) > 0.12 * wide) q0 = o; } if (p0 < 0 || q0 < 0) continue;
                double ax = x[p] - x[p0], ay = y[p] - y[p0], cx = x[q] - x[q0], cy = y[q] - y[q0], det = ax * cy - ay * cx; if (Math.Abs(det) < 1e-12) continue; double s = ((x[q] - x[p]) * cy - (y[q] - y[p]) * cx) / det, w = ((x[q] - x[p]) * ay - (y[q] - y[p]) * ax) / det; if (s <= 0 || w <= 0) continue;
                double nx = x[p] + s * ax, ny = y[p] + s * ay, add = Math.Abs((x[q] - x[p]) * (ny - y[p]) - (y[q] - y[p]) * (nx - x[p])) / 2; if (add < 0.03 * area || add > 0.25 * area || add < bestAdd) continue;
                var v = c + Times(A1, (float)nx) + Times(A2, (float)ny); if ((v - new Vec(m.Sphere[0], m.Sphere[1], m.Sphere[2])).Length > m.Sphere[3] * 1.02f) continue; bestAdd = add; bx = nx; by = ny;
            }
            if (bestAdd == 0) return; var a = new double[3, 5]; for (int i = 0; i < n; i++) fixed (byte* b = pts[use[i]]) { float u, v; m.Uv(b, out u, out v); double[] g = { x[i], y[i], 1 }; for (int r = 0; r < 3; r++) { for (int e = 0; e < 3; e++) a[r, e] += g[r] * g[e]; a[r, 3] += g[r] * u; a[r, 4] += g[r] * v; } } for (int r = 0; r < 3; r++) a[r, r] += 1e-9;
            var uv = Solve(a, 3, 2); if (uv == null) return; int near = Enumerable.Range(0, n).OrderBy(i => (x[i] - bx) * (x[i] - bx) + (y[i] - by) * (y[i] - by)).First(); var made = (byte[])pts[use[near]].Clone(); var at = c + Times(A1, (float)bx) + Times(A2, (float)by);
            fixed (byte* b = made) { float* z = (float*)(b + m.PosAt); z[0] = at.X; z[1] = at.Y; z[2] = at.Z; SetUv(m, b, (float)(uv[0] * bx + uv[1] * by + uv[2]), (float)(uv[3] * bx + uv[4] * by + uv[5])); }
            use.Add(pts.Count); pts.Add(made); P.Add(at); X = x.Concat(new[] { bx }).ToArray(); Y = y.Concat(new[] { by }).ToArray();
        }
        /// <summary>
        /// Glass and tiny parts (gauge needles) often store point directions that lean far away from their own surface:
        /// the game bends them for its reflections. In a 3D program that shows as patchy dark shading, so these parts get
        /// directions that follow their surface. Each point keeps the side it faced.
        /// </summary>
        void Straighten()
        {
            foreach (var m in Meshes)
            {
                if (!m.Intact || m.Helper || m.BoneAt >= 0 || m.NormalAt < 0 || m.IndexCount < 3 || m.Home != null && m.Home != this) continue;
                var n0 = Bare(m); bool glass = n0.Contains("glass") || n0.Contains("window") || n0.Contains("windscreen") || n0.Contains("windshield");
                byte* V = VertexData(m); uint* ix = IndexData(m); int T = m.IndexCount / 3, N = m.VertexCount, st = m.Stride; if (N == 0) continue;
                Vec lo = PosOf(V, m, 0), hi = lo; for (int i = 1; i < N; i++) { var p = PosOf(V, m, i); lo = new Vec(Math.Min(lo.X, p.X), Math.Min(lo.Y, p.Y), Math.Min(lo.Z, p.Z)); hi = new Vec(Math.Max(hi.X, p.X), Math.Max(hi.Y, p.Y), Math.Max(hi.Z, p.Z)); }
                bool tiny = T <= 64 && (hi - lo).Length < 0.15f; if (!glass && !tiny) continue;
                var fn = new Vec[T]; double all = 0, off = 0; var ok = new bool[T];
                for (int t = 0; t < T; t++)
                {
                    uint a = ix[3 * t], b = ix[3 * t + 1], c = ix[3 * t + 2]; if (a >= N || b >= N || c >= N) continue; Vec A = PosOf(V, m, (int)a), B = PosOf(V, m, (int)b), C = PosOf(V, m, (int)c);
                    var x = Vec.Cross(B - A, C - A); float l = x.Length; if (!(l > 1e-12f)) continue; fn[t] = new Vec(x.X / l, x.Y / l, x.Z / l); ok[t] = true; all += l;
                    float f = 0; foreach (uint v in new[] { a, b, c }) { float* q = (float*)(V + (long)v * st + m.NormalAt); f += Math.Abs(q[0] * fn[t].X + q[1] * fn[t].Y + q[2] * fn[t].Z); } if (f / 3 < 0.7f) off += l;
                }
                if (all <= 0 || off < all * (glass ? 0.2 : 0.05)) continue;
                var sum = new Vec[N];
                for (int t = 0; t < T; t++) if (ok[t]) { float ar = 1; for (int k = 0; k < 3; k++) { uint v = ix[3 * t + k]; float* q = (float*)(V + (long)v * st + m.NormalAt); float s = q[0] * fn[t].X + q[1] * fn[t].Y + q[2] * fn[t].Z < 0 ? -ar : ar; sum[v] = sum[v] + new Vec(fn[t].X * s, fn[t].Y * s, fn[t].Z * s); } }
                if (m.Own == null && (m.Home == null || m.Home == this)) { }      // the unpacked data is the tool's own copy: it can be changed in place
                int changed = 0; for (int i = 0; i < N; i++) { float l = sum[i].Length; if (!(l > 1e-6f)) continue; float* q = (float*)(V + (long)i * st + m.NormalAt); q[0] = sum[i].X / l; q[1] = sum[i].Y / l; q[2] = sum[i].Z / l; changed++; }
                if (changed > 0) m.Note += (m.Note.Length > 0 ? "; " : "") + "point directions set to follow the surface";
            }
        }

        /// <summary>Delaunay triangles of points in a plane (few points: the simple way).</summary>
        static List<int[]> Delaunay(double[] X, double[] Y)
        {
            int n = X.Length; double minX = X.Min(), maxX = X.Max(), minY = Y.Min(), maxY = Y.Max(), d = Math.Max(maxX - minX, maxY - minY) * 20 + 1, mx = (minX + maxX) / 2, my = (minY + maxY) / 2;
            var px = new List<double>(X) { mx - d, mx, mx + d }; var py = new List<double>(Y) { my - d, my + d, my - d };
            var tri = new List<int[]> { new[] { n, n + 1, n + 2 } };
            for (int i = 0; i < n; i++)
            {
                var bad = new List<int[]>(); foreach (var t in tri) if (InCircle(px, py, t, px[i], py[i])) bad.Add(t);
                var edges = new List<int[]>(); foreach (var t in bad) for (int e = 0; e < 3; e++) { int a = t[e], b = t[(e + 1) % 3]; int k = edges.FindIndex(q => q[0] == b && q[1] == a || q[0] == a && q[1] == b); if (k >= 0) edges.RemoveAt(k); else edges.Add(new[] { a, b }); }
                foreach (var t in bad) tri.Remove(t); foreach (var e in edges) tri.Add(new[] { e[0], e[1], i });
            }
            tri.RemoveAll(t => t[0] >= n || t[1] >= n || t[2] >= n);
            tri.RemoveAll(t => Math.Abs((px[t[1]] - px[t[0]]) * (py[t[2]] - py[t[0]]) - (px[t[2]] - px[t[0]]) * (py[t[1]] - py[t[0]])) < 1e-9);
            return tri;
        }
        static bool InCircle(List<double> px, List<double> py, int[] t, double x, double y)
        {
            double ax = px[t[0]] - x, ay = py[t[0]] - y, bx = px[t[1]] - x, by = py[t[1]] - y, cx = px[t[2]] - x, cy = py[t[2]] - y;
            double det = (ax * ax + ay * ay) * (bx * cy - cx * by) - (bx * bx + by * by) * (ax * cy - cx * ay) + (cx * cx + cy * cy) * (ax * by - bx * ay);
            double o = (px[t[1]] - px[t[0]]) * (py[t[2]] - py[t[0]]) - (px[t[2]] - px[t[0]]) * (py[t[1]] - py[t[0]]);
            return o > 0 ? det > 0 : det < 0;
        }

        /// <summary>
        /// Points whose place is only zeros or tiny garbage numbers are data the file lost without a sign of a gap. Their triangles are
        /// left out and the points count as rebuilt, so that an equal part can fill the place; else they draw spikes to the zero point.
        /// </summary>
        /// <summary>Numbers no model has: tiny powers of two such as 1e-38, or all three at the zero point.</summary>
        static bool Junk(float* f, byte* p)
        {
            float a = Math.Abs(f[0]), b = Math.Abs(f[1]), c = Math.Abs(f[2]); if (a > 0 && a < 1e-12f || b > 0 && b < 1e-12f || c > 0 && c < 1e-12f) return true;
            return Math.Max(a, Math.Max(b, c)) < 1e-4f && Odd(p);
        }

        void Zeros(Mesh m, HashSet<int> healed)
        {
            if (!m.Intact || m.NormalAt < 0) return; byte* V = VertexData(m); uint* ix = IndexData(m); int N = m.VertexCount, T = m.IndexCount / 3, st = m.Stride; var zero = new bool[N]; int nz = 0;
            for (int i = 0; i < N; i++) { uint* p = (uint*)(V + (long)i * st + m.PosAt); float* n = (float*)(V + (long)i * st + m.NormalAt); if (Junk((float*)p, (byte*)p)) { zero[i] = true; nz++; } }
            if (nz < 3) return; int w = 0, gone = 0;      /* one point can stand at the zero point on purpose, several such are lost data */
            for (int t = 0; t < T; t++) { uint a = ix[3 * t], b = ix[3 * t + 1], c = ix[3 * t + 2]; if (a < N && b < N && c < N && (zero[a] || zero[b] || zero[c])) { gone++; continue; } ix[3 * w] = a; ix[3 * w + 1] = b; ix[3 * w + 2] = c; w++; }
            for (int i = 0; i < N; i++) if (zero[i]) healed.Add(i); if (gone == 0) return; m.IndexCount = 3 * w; m.LostTriangles += gone; m.Note += ", " + gone + " triangles of empty points left out";
        }

        /// <summary>
        /// A part that is the same on both sides of the car (a wing, a splitter) and has long wrong triangles on one side only:
        /// those are left out and the side is closed again with the mirror image of the sound side.
        /// </summary>
        void Halves(Mesh m)
        {
            if (m.NormalAt < 0 || m.IndexCount < 300 || m.Note == null || !(m.Note.Contains("gap") || m.Note.Contains("taken from")) || !(m.Name ?? "").ToLowerInvariant().Contains("wing")) return;      /* wings only: a splitter or bumper is often not the same on both sides */      /* only parts the game file damaged */
            byte* V = VertexData(m); uint* ix = IndexData(m); int T = m.IndexCount / 3, N = m.VertexCount, st = m.Stride;
            var key = new Dictionary<long, int>(Mix.It); var id = new int[N]; var groups = new List<List<int>>();
            Func<Vec, long> K = p => ((long)Math.Round(p.X * 500) & 0x1FFFFF) << 42 | ((long)Math.Round(p.Y * 500) & 0x1FFFFF) << 21 | (long)Math.Round(p.Z * 500) & 0x1FFFFF;
            for (int i = 0; i < N; i++) { long k = K(PosOf(V, m, i)); int g; if (!key.TryGetValue(k, out g)) { key[k] = g = groups.Count; groups.Add(new List<int>()); } id[i] = g; groups[g].Add(i); }
            var mg = new int[groups.Count]; int paired = 0; for (int g = 0; g < groups.Count; g++) { var p = PosOf(V, m, groups[g][0]); int h; mg[g] = key.TryGetValue(K(new Vec(-p.X, p.Y, p.Z)), out h) ? h : -1; if (mg[g] >= 0) paired++; }
            if (paired < groups.Count * 0.95) return;
            Func<int, int, int, long> S = (p, q, r) => { int a = Math.Min(p, Math.Min(q, r)), c = Math.Max(p, Math.Max(q, r)), b = p + q + r - a - c; return (long)a << 42 | (long)b << 21 | (long)c; };
            var have = new HashSet<long>(Mix.It); for (int t = 0; t < T; t++) have.Add(S(id[ix[3 * t]], id[ix[3 * t + 1]], id[ix[3 * t + 2]]));
            var odd = new List<int>[2] { new List<int>(), new List<int>() }; var L = new float[T];
            for (int t = 0; t < T; t++)
            {
                int a = id[ix[3 * t]], b = id[ix[3 * t + 1]], c = id[ix[3 * t + 2]]; if (mg[a] < 0 || mg[b] < 0 || mg[c] < 0 || have.Contains(S(mg[a], mg[b], mg[c]))) continue;
                Vec A = PosOf(V, m, (int)ix[3 * t]), B = PosOf(V, m, (int)ix[3 * t + 1]), C = PosOf(V, m, (int)ix[3 * t + 2]); L[t] = Math.Max((B - A).Length, Math.Max((C - B).Length, (A - C).Length)); odd[A.X + B.X + C.X > 0 ? 1 : 0].Add(t);
            }
            Func<List<int>, float> mean = l => l.Count == 0 ? 0 : l.Average(t => L[t]); int bad = mean(odd[1]) > mean(odd[0]) ? 1 : 0, good = 1 - bad;
            if (odd[bad].Count < 5 || mean(odd[bad]) < 3 * Math.Max(mean(odd[good]), 1e-4f)) return; float lim = 3 * Math.Max(mean(odd[good]), 1e-4f);
            var gone = new HashSet<int>(odd[bad].Where(t => L[t] > lim)); if (gone.Count < 5) return;
            // open edges of the bad side after the wrong triangles are gone
            var edges = new Dictionary<long, int>(Mix.It); Func<int, int, long> E = (p, q) => p < q ? (long)p << 32 | (uint)q : (long)q << 32 | (uint)p;
            for (int t = 0; t < T; t++) if (!gone.Contains(t)) for (int k = 0; k < 3; k++) { long e = E(id[ix[3 * t + k]], id[ix[3 * t + (k + 1) % 3]]); int c; edges.TryGetValue(e, out c); edges[e] = c + 1; }
            // mirror images of sound-side triangles that close those edges, one ring after the other
            var add = new List<int[]>(); var todo = new HashSet<int>(odd[good]); bool more = true;
            while (more)
            {
                more = false;
                foreach (int t in todo.ToList())
                {
                    int a = mg[id[ix[3 * t]]], b = mg[id[ix[3 * t + 1]]], c = mg[id[ix[3 * t + 2]]]; int open = 0; int x;
                    if (edges.TryGetValue(E(a, b), out x) && x == 1) open++; if (edges.TryGetValue(E(b, c), out x) && x == 1) open++; if (edges.TryGetValue(E(c, a), out x) && x == 1) open++; if (open == 0) continue;
                    todo.Remove(t); more = true; var tri = new int[3];
                    for (int k = 0; k < 3; k++)
                    {   // of the points at the mirror place take the one whose direction is the mirror of this one
                        int v = (int)ix[3 * t + k]; float* f = (float*)(V + (long)v * st + m.NormalAt); var want = new Vec(-f[0], f[1], f[2]); int g = mg[id[v]]; int best = groups[g][0]; float bd = -2;
                        foreach (int u in groups[g]) { float* h = (float*)(V + (long)u * st + m.NormalAt); float d = Vec.Dot(want, new Vec(h[0], h[1], h[2])); if (d > bd) { bd = d; best = u; } } tri[k] = best;
                    }
                    add.Add(new[] { tri[0], tri[2], tri[1] }); foreach (var e in new[] { E(a, b), E(b, c), E(c, a) }) { int q; edges.TryGetValue(e, out q); edges[e] = q + 1; }
                }
            }
            if (add.Count == 0) return;      /* nothing on the sound side to close the place: keep the part as it is */
            int n2 = T - gone.Count + add.Count; long vb = (long)N * st; var own = new NativeBuffer(vb + 12L * n2); NativeBuffer.Copy(V, own.Ptr, vb); uint* o = (uint*)(own.Ptr + vb); int w = 0;
            for (int t = 0; t < T; t++) { if (gone.Contains(t)) continue; o[w++] = ix[3 * t]; o[w++] = ix[3 * t + 1]; o[w++] = ix[3 * t + 2]; }
            foreach (var q in add) { o[w++] = (uint)q[0]; o[w++] = (uint)q[1]; o[w++] = (uint)q[2]; }
            if (m.Own != null) m.Own.Dispose(); m.Own = own; m.IndexCount = 3 * n2; m.Note += ", " + gone.Count + " wrong triangles on one side replaced by " + add.Count + " from the other side";
        }

        /// <summary>A small piece that hangs free of the rest and is made mostly of rebuilt points was put together from wrong points: it is left out.</summary>
        /// <summary>
        /// A guessed point that stands far out of the ring of points around it makes a spike. Such a point is put back
        /// in the middle of its ring (again and again, so a run of wrong points settles on the surface). Points read without doubt never move.
        /// </summary>
        void Relax(Mesh m, bool[] doubt, HashSet<int> healed)
        {
            if (!m.Intact || m.IndexCount < 30) return; byte* V = VertexData(m); uint* ix = IndexData(m); int T = m.IndexCount / 3, N = m.VertexCount, st = m.Stride;
            var may = new bool[N]; int last = -1000; for (int i = 0; i < N; i++) { if (i < doubt.Length && doubt[i] || healed != null && healed.Contains(i)) { may[i] = true; last = i; } else if (i - last <= 16) may[i] = true; }
            var nb = new List<int>[N]; for (int t = 0; t < T; t++) for (int k = 0; k < 3; k++) { uint a = ix[3 * t + k], b = ix[3 * t + (k + 1) % 3]; if (a >= N || b >= N || a == b) continue; if (may[a]) { if (nb[a] == null) nb[a] = new List<int>(6); if (!nb[a].Contains((int)b)) nb[a].Add((int)b); } if (may[b]) { if (nb[b] == null) nb[b] = new List<int>(6); if (!nb[b].Contains((int)a)) nb[b].Add((int)a); } }
            Func<int, Vec> P = v => { float* f = (float*)(V + (long)v * st + m.PosAt); return new Vec(f[0], f[1], f[2]); };
            var moved = new bool[N]; int count = 0;
            for (int round = 0; round < 6; round++)
            {
                int now = 0;
                for (int v = 0; v < N; v++)
                {
                    if (!may[v] || nb[v] == null || nb[v].Count < 3) continue; var ring = nb[v]; Vec c = new Vec(0, 0, 0); int good = 0; foreach (int u in ring) { c = c + P(u); if (!may[u] || moved[u]) good++; } if (good < 2) continue;
                    c = new Vec(c.X / ring.Count, c.Y / ring.Count, c.Z / ring.Count); float r = 0; foreach (int u in ring) r += (P(u) - c).Length; r /= ring.Count; Vec p = P(v); float d = (p - c).Length;
                    if (!(r > 1e-6f) || float.IsNaN(d) || d <= 2.5f * r && !float.IsInfinity(d) && Math.Abs(p.X) < 1e4f) continue;
                    float* f = (float*)(V + (long)v * st + m.PosAt); f[0] = c.X; f[1] = c.Y; f[2] = c.Z;
                    if (m.NormalAt >= 0) { Vec n = new Vec(0, 0, 0); foreach (int u in ring) { float* g = (float*)(V + (long)u * st + m.NormalAt); n = n + new Vec(g[0], g[1], g[2]); } float ln = n.Length; if (ln > 1e-6f) { float* g = (float*)(V + (long)v * st + m.NormalAt); g[0] = n.X / ln; g[1] = n.Y / ln; g[2] = n.Z / ln; } }
                    if (!moved[v]) count++; moved[v] = true; now++;
                }
                if (now == 0) break;
            }
            if (count > 0) m.Note += ", " + count + " stray points put back on the surface";
        }

        /// <summary>
        /// Some lists slip against their points by one or two again and again (the front wheels of the 911 GT3 R in the second detail level).
        /// The whole list is looked at in one go: which row of small moves makes the triangles lie on their points with the fewest changes?
        /// </summary>
        bool Drift(Mesh m)
        {
            if (!m.Intact || m.NormalAt < 0 || m.IndexCount < 600 || m.BoneAt >= 0) return false; byte* V = VertexData(m); uint* ix = IndexData(m); int T = m.IndexCount / 3, N = m.VertexCount, st = m.Stride; const int S = 8, W = 2 * S + 1;
            Func<int, Vec> P = v => { float* f = (float*)(V + (long)v * st + m.PosAt); return new Vec(f[0], f[1], f[2]); };
            Func<int, Vec> Nm = v => { float* f = (float*)(V + (long)v * st + m.NormalAt); return new Vec(f[0], f[1], f[2]); };
            Func<long, long, long, float> lies = (a, b, c) =>
            {   // longest side when the triangle lies on its points, -1 when not
                if (a < 0 || b < 0 || c < 0 || a >= N || b >= N || c >= N || a == b || b == c || a == c) return -1; Vec A = P((int)a), B = P((int)b), C = P((int)c); var n = Vec.Cross(B - A, C - A); float l = n.Length; if (!(l > 1e-14f)) return -1;
                foreach (long v in new[] { a, b, c }) { var d = Nm((int)v); float ld = d.Length; if (!(ld > 1e-6f) || Math.Abs(Vec.Dot(n, d)) < 0.5f * l * ld) return -1; } return Math.Max((A - B).Length, Math.Max((B - C).Length, (C - A).Length));
            };
            int off = 0; var sides = new List<float>(); for (int t = 0; t < T; t++) { float l = lies(ix[3 * t], ix[3 * t + 1], ix[3 * t + 2]); if (l < 0) off++; else sides.Add(l); }
            if (off < 20 || sides.Count < 50) return false; sides.Sort(); float big = 8 * sides[sides.Count / 2];
            Func<int, int, float> cost = (t, s) => { float l = lies((long)ix[3 * t] + s, (long)ix[3 * t + 1] + s, (long)ix[3 * t + 2] + s); return (l < 0 ? 1f : l > big ? 0.7f : 0f) + 0.002f * Math.Abs(s); };
            var sum = new float[W]; for (int k = 0; k < W; k++) sum[k] = k == S ? 0 : 4; var way = new byte[(long)T * W];
            for (int t = 0; t < T; t++)
            {
                int low = 0; for (int k = 1; k < W; k++) if (sum[k] < sum[low]) low = k; float jump = sum[low] + 4; var next = new float[W];
                for (int k = 0; k < W; k++) { bool stay = sum[k] <= jump; way[(long)t * W + k] = (byte)(stay ? k : low); next[k] = (stay ? sum[k] : jump) + cost(t, k - S); } sum = next;
            }
            int at = 0; for (int k = 1; k < W; k++) if (sum[k] < sum[at]) at = k; var move = new int[T]; for (int t = T - 1; t >= 0; t--) { move[t] = at - S; at = way[(long)t * W + at]; }
            // each moved stretch must earn it: wrong in good part as it is, right nearly everywhere once moved
            int runs = 0; for (int t = 0; t < T; ) { int e = t; while (e < T && move[e] == move[t]) e++; if (move[t] != 0) { int w0 = 0, w1 = 0; for (int q = t; q < e; q++) { if (cost(q, 0) > 0.5f) w0++; if (cost(q, move[t]) > 0.5f) w1++; } if (w0 < 10 || w0 * 4 < e - t || w1 * 3 > w0 || w1 * 5 > e - t) { for (int q = t; q < e; q++) move[q] = 0; } else runs++; } t = e; }
            if (runs == 0) return false;
            // the move of a point: what most of its triangles say; triangles that reach back into an earlier stretch are joined point by point
            var says = new Dictionary<uint, int[]>(); for (int t = 0; t < T; t++) if (cost(t, move[t]) < 0.5f) for (int k = 0; k < 3; k++) { int[] c; uint v = ix[3 * t + k]; if (!says.TryGetValue(v, out c)) says[v] = c = new int[W]; c[move[t] + S]++; }
            var of = new Dictionary<uint, int>(); foreach (var kv in says) { int b = S; for (int k = 0; k < W; k++) if (kv.Value[k] > kv.Value[b]) b = k; of[kv.Key] = b - S; }
            var neu = new uint[3 * T]; int left = 0, moved = 0;
            for (int t = 0; t < T; t++)
            {
                long a = ix[3 * t], b = ix[3 * t + 1], c = ix[3 * t + 2]; int s = move[t]; long x = a + s, y = b + s, z = c + s; float l = lies(x, y, z);
                if (l < 0 || l > big)
                {
                    int p, q, r; if (!of.TryGetValue((uint)a, out p)) p = s; if (!of.TryGetValue((uint)b, out q)) q = s; if (!of.TryGetValue((uint)c, out r)) r = s; float l2 = lies(a + p, b + q, c + r);
                    if (l2 >= 0 && l2 <= big) { x = a + p; y = b + q; z = c + r; l = l2; } else { float l0 = lies(a, b, c); if (l0 >= 0 && l0 <= big || l < 0) { x = a; y = b; z = c; l = l0; } }
                }
                if (l < 0) left++; if (x != a || y != b || z != c) moved++; neu[3 * t] = (uint)x; neu[3 * t + 1] = (uint)y; neu[3 * t + 2] = (uint)z;
            }
            if (Environment.GetEnvironmentVariable("R3E_TRACE") != null) Console.Error.WriteLine("drift " + (m.Name ?? "").Split('/').Last() + " off " + off + " left " + left + " moved " + moved + " of " + T + " runs " + runs + " | " + System.IO.Path.GetDirectoryName(Path).Split((char)92).Last());
            if (moved < 10 || left >= off) return false;
            for (int k = 0; k < 3 * T; k++) ix[k] = neu[k]; m.Note += ", " + moved + " triangles joined to their right points again"; return true;
        }
        /// <summary>
        /// After a gap the points can come out a few places off: every triangle behind it then joins wrong points, and the part is torn
        /// into spikes. Such a stretch is found because its triangles fit the stored point directions again when all their numbers
        /// are moved by the same amount; they are joined to those points.
        /// </summary>
        void Renumber(Mesh m)
        {
            if (!m.Intact || m.NormalAt < 0 || m.IndexCount < 60) return; byte* V = VertexData(m); uint* ix = IndexData(m); int T = m.IndexCount / 3, N = m.VertexCount, st = m.Stride; const int S = 64;
            Func<int, Vec> P = v => { float* f = (float*)(V + (long)v * st + m.PosAt); return new Vec(f[0], f[1], f[2]); };
            Func<int, Vec> Nm = v => { float* f = (float*)(V + (long)v * st + m.NormalAt); return new Vec(f[0], f[1], f[2]); };
            Func<int, int, float> len = (t, s) => { int a = (int)ix[3 * t] + s, b = (int)ix[3 * t + 1] + s, c = (int)ix[3 * t + 2] + s; if (a < 0 || b < 0 || c < 0 || a >= N || b >= N || c >= N) return -1; Vec A = P(a), B = P(b), C = P(c); return Math.Max((A - B).Length, Math.Max((B - C).Length, (C - A).Length)); };
            Func<int, int, bool> fits = (t, s) =>
            {
                int a = (int)ix[3 * t] + s, b = (int)ix[3 * t + 1] + s, c = (int)ix[3 * t + 2] + s; if (a < 0 || b < 0 || c < 0 || a >= N || b >= N || c >= N) return false;
                Vec A = P(a); var n = Vec.Cross(P(b) - A, P(c) - A); float l = n.Length; if (!(l > 1e-14f)) return false;
                foreach (int v in new[] { a, b, c }) { var d = Nm(v); float ld = d.Length; if (!(ld > 1e-6f) || Math.Abs(Vec.Dot(n, d)) < 0.8f * l * ld) return false; } return true;
            };
            // the size of a sound triangle, from those that fit as they are
            var sz = new List<float>(); for (int t = 0; t < T; t += Math.Max(1, T / 400)) if (fits(t, 0)) { float l = len(t, 0); if (l > 0) sz.Add(l); } if (sz.Count < 10) return; sz.Sort(); float md = sz[sz.Count / 2];
            Func<int, int, bool> good = (t, s) => { float l = len(t, s); return l > 0 && l < 4 * md && fits(t, s); };
            // only a triangle that clearly lies across its own points is wrong (a long one on a flat panel is fine), and only behind the first damaged point
            int fv = 0; int[] fr; if (front.TryGetValue(m, out fr)) fv = fr[1];
            Func<int, bool> behind = t => ix[3 * t] >= fv || ix[3 * t + 1] >= fv || ix[3 * t + 2] >= fv;
            Func<int, bool> bad0 = t => { float l = len(t, 0); if (behind(t)) return l < 0 || !fits(t, 0) && (l > 1.5f * md || l > 4 * md); return !good(t, 0); };
            int W = Math.Max(24, Math.Min(200, T / 20)); var shift = new int[T]; int moved = 0;
            for (int t0 = 0; t0 < T; t0 += W / 2)
            {
                int t1 = Math.Min(T, t0 + W), n = t1 - t0; if (n < 12) break; int g0 = 0; for (int t = t0; t < t1; t++) if (!bad0(t)) g0++; if (g0 * 10 >= n * 6) continue;
                int best = 0, gb = g0; for (int s = -S; s <= S; s++) { if (s == 0) continue; int g = 0; for (int t = t0; t < t1 && g + (t1 - t) > gb; t++) if (good(t, s)) g++; if (g > gb) { gb = g; best = s; } }
                bool ahead = true; for (int t = t0; t < t1 && ahead; t++) if (behind(t)) ahead = false; if (best == 0 || gb * 10 < n * 6 || gb - g0 < Math.Max(6, n / 4)) continue; if (ahead && (gb * 20 < n * 19 || Math.Abs(best) > 16)) continue;
                // long triangles that fit their points are the straps of a net or the sides of a tube, not damage: a move must make them clearly shorter
                if (Environment.GetEnvironmentVariable("NOLONG") == null)
                {
                    int fit0 = 0; var l0 = new List<float>(); var l1 = new List<float>(); for (int t = t0; t < t1; t++) { if (fits(t, 0)) fit0++; if (!bad0(t) || !good(t, best)) continue; float x = len(t, 0); if (x < 0) x = float.MaxValue; l0.Add(x); l1.Add(len(t, best)); }
                    l0.Sort(); l1.Sort(); if (l0.Count == 0 || fit0 * 10 >= n * 6 && l0[l0.Count / 2] < 3 * l1[l1.Count / 2] || fit0 * 10 >= n * 8 && l0[l0.Count / 2] < 1.3f * sz[(int)(sz.Count * 0.9)]) continue;
                }
                for (int t = t0; t < t1; t++) if (shift[t] == 0 && good(t, best) && bad0(t)) shift[t] = best;
            }
            // each stored point number gets the shift its own stretch has (votes of the triangles that fit); a triangle across two stretches is joined point by point
            if (shift.Any(q => q != 0))
            {
                var votes = new Dictionary<int, int>[N]; Action<int, int> vote = (v, s) => { if (v < 0 || v >= N) return; if (votes[v] == null) votes[v] = new Dictionary<int, int>(); int c; votes[v].TryGetValue(s, out c); votes[v][s] = c + 1; };
                for (int t = 0; t < T; t++) { int s = shift[t] != 0 ? shift[t] : good(t, 0) ? 0 : int.MinValue; if (s == int.MinValue) continue; for (int k = 0; k < 3; k++) vote((int)ix[3 * t + k], s); }
                var vs = new int[N]; var has = new bool[N]; for (int v = 0; v < N; v++) if (votes[v] != null) { vs[v] = votes[v].OrderByDescending(q => q.Value).First().Key; has[v] = true; }
                var near = new int[N]; int lastv = -1; for (int v = 0; v < N; v++) { if (has[v]) lastv = v; near[v] = lastv; }      // a point with no vote takes the shift of the point before it
                for (int t = 0; t < T; t++)
                {
                    if (shift[t] != 0 || !behind(t) || !bad0(t)) continue;      /* in front of the damage only a whole stretch that fits is moved, never single triangles */ var o = new uint[3]; bool ok = true;
                    for (int k = 0; k < 3; k++) { int v = (int)ix[3 * t + k]; int r = v < N && v >= 0 && near[v] >= 0 ? vs[near[v]] : 0; int nv = v + r; if (nv < 0 || nv >= N) { ok = false; break; } o[k] = (uint)nv; }
                    if (!ok || o[0] == ix[3 * t] && o[1] == ix[3 * t + 1] && o[2] == ix[3 * t + 2]) continue;
                    uint a0 = ix[3 * t], a1 = ix[3 * t + 1], a2 = ix[3 * t + 2]; ix[3 * t] = o[0]; ix[3 * t + 1] = o[1]; ix[3 * t + 2] = o[2];
                    if (good(t, 0)) moved++; else { ix[3 * t] = a0; ix[3 * t + 1] = a1; ix[3 * t + 2] = a2; }
                }
            }
            for (int t = 0; t < T; t++) if (shift[t] != 0) { for (int k = 0; k < 3; k++) ix[3 * t + k] = (uint)((int)ix[3 * t + k] + shift[t]); moved++; }
            if (moved > 0) m.Note += ", " + moved + " triangles joined to their right points again";
        }

        void Loose(Mesh m, bool[] doubt)
        {
            byte* V = VertexData(m); uint* ix = IndexData(m); int T = m.IndexCount / 3, N = m.VertexCount; if (T < 20) return; var piece = Pieces(m, V);
            var tris = new Dictionary<int, int>(); var bad = new Dictionary<int, int>(); var pts = new Dictionary<int, int>(); var used = new bool[N];
            for (int t = 0; t < T; t++) { int a = (int)ix[3 * t]; if (a >= N || ix[3 * t + 1] >= N || ix[3 * t + 2] >= N) return; int c; tris.TryGetValue(piece[a], out c); tris[piece[a]] = c + 1; for (int k = 0; k < 3; k++) used[ix[3 * t + k]] = true; }
            var after = new bool[N]; int last = -1000; for (int i = 0; i < N; i++) { if (i < doubt.Length && doubt[i]) last = i; after[i] = i - last <= 16; }      /* the points just behind a gap are often read shifted */
            for (int i = 0; i < N; i++) { if (!used[i]) continue; int c; pts.TryGetValue(piece[i], out c); pts[piece[i]] = c + 1; if (after[i]) { bad.TryGetValue(piece[i], out c); bad[piece[i]] = c + 1; } }
            bool few = tris.Count <= 12;      /* a part of a few pieces (a wiper): a tiny extra piece is foreign; in a part of many small pieces it is a button */
            int top = tris.Values.Max(); var drop = new HashSet<int>(); foreach (var kv in tris) { int b; bad.TryGetValue(kv.Key, out b); if (kv.Value < top && (kv.Value <= Math.Max(4, T * 0.08) && b * 2 > pts[kv.Key] || few && kv.Value <= Math.Min(6, T * 0.03) && b > 0)) drop.Add(kv.Key); }
            if (drop.Count == 0) return; int w = 0, gone = 0;
            for (int t = 0; t < T; t++) { if (drop.Contains(piece[ix[3 * t]])) { gone++; continue; } ix[3 * w] = ix[3 * t]; ix[3 * w + 1] = ix[3 * t + 1]; ix[3 * w + 2] = ix[3 * t + 2]; w++; }
            m.IndexCount = 3 * w; m.LostTriangles += gone; m.Note += ", " + gone + " loose rebuilt triangles left out";
        }

        /// <summary>How much of the surface lies across the directions stored in its own points (per thousand): little in a sound part, much where points stand at wrong numbers.</summary>
        int Chaos(Mesh m)
        {
            if (m.NormalAt < 0) return 0; byte* V = VertexData(m); uint* ix = IndexData(m); int T = m.IndexCount / 3, N = m.VertexCount, st = m.Stride; double all = 0, bad = 0;
            for (int t = 0; t < T; t++)
            {
                uint a = ix[3 * t], b = ix[3 * t + 1], c = ix[3 * t + 2]; if (a >= N || b >= N || c >= N) continue; Vec p = PosOf(V, m, (int)a); var n = Vec.Cross(PosOf(V, m, (int)b) - p, PosOf(V, m, (int)c) - p); float l = n.Length; if (!(l > 1e-14f)) continue; float s = 0;
                foreach (uint v in new[] { a, b, c }) { float* f = (float*)(V + (long)v * st + m.NormalAt); var d = new Vec(f[0], f[1], f[2]); float ld = d.Length; s += ld > 1e-6f ? Math.Abs(Vec.Dot(n, d)) / (l * ld) : 1; }
                all += l; if (s / 3 < 0.5f) bad += l;
            }
            return all > 0 ? (int)(1000 * bad / all) : 0;
        }

        /// <summary>
        /// Some files hold the same shape twice in the same place (two detail levels that are equal), each damaged elsewhere.
        /// After the repair the one that came out clearly cleaner is used for both.
        /// </summary>
        void Cleaner(Dictionary<Mesh, bool[]> sure)
        {
            foreach (var m in sure.Keys.ToList())
            {
                if (!m.Intact || m.Sphere == null) continue; int mine = Chaos(m); if (mine < 20) continue; Mesh best = null; int low = mine;
                foreach (var o in Meshes)
                {
                    if (o == m || !o.Intact || o.VertexCount != m.VertexCount || o.Stride != m.Stride || o.Decl != m.Decl || o.Sphere == null || Math.Abs(o.IndexCount - m.IndexCount) > m.IndexCount / 10) continue;
                    if (new Vec(o.Sphere[0] - m.Sphere[0], o.Sphere[1] - m.Sphere[1], o.Sphere[2] - m.Sphere[2]).Length > m.Sphere[3] * 0.05f) continue;
                    byte* A = VertexData(m), B = VertexData(o); int same = 0, seen = 0; bool[] d; sure.TryGetValue(m, out d);
                    for (int i = 0; i < m.VertexCount; i += Math.Max(1, m.VertexCount / 200)) { if (d != null && d[i]) continue; seen++; if ((PosOf(A, m, i) - PosOf(B, o, i)).Length < 1e-3f) same++; }
                    if (seen < 20 || same < seen * 0.6) continue; int c = Chaos(o); if (c * 2 < low && mine - c >= 20) { low = c; best = o; }
                }
                if (best == null) continue; long vb = (long)best.VertexCount * best.Stride, ib = 4L * best.IndexCount; var own = new NativeBuffer(vb + ib); NativeBuffer.Copy(VertexData(best), own.Ptr, vb); NativeBuffer.Copy((byte*)IndexData(best), own.Ptr + vb, ib);
                if (m.Own != null) m.Own.Dispose(); m.Own = own; m.IndexCount = best.IndexCount; m.LostTriangles = best.LostTriangles; m.Note = "taken from its equal copy in the same file, which came out cleaner";
            }
        }

        /// <summary>
        /// Last look at a repaired part: a triangle that is much longer or larger than every triangle that was read without doubt
        /// is a wrong guess (a sheet or a spike across the part). A small hole is hardly seen, such a sheet is.
        /// </summary>
        /// <summary>Bytes of a damaged place read as a position: at least two of the numbers are round (0, 0.125, 0.03125 ...), which real points almost never are.</summary>
        static bool Odd(byte* p) { int n = 0; for (int k = 0; k < 3; k++) if ((((uint*)p)[k] & 0x7FFFFF) == 0) n++; return n >= 2; }
        readonly Dictionary<Mesh, int[]> front = new Dictionary<Mesh, int[]>();      // triangles and points in front of the first gap: read without doubt
        static bool E(string n) { return Environment.GetEnvironmentVariable(n) == null; }
        void Sheets(Mesh m, bool[] doubt)
        {
            if (!m.Intact || m.IndexCount < 9 || m.NormalAt < 0) return; byte* V = VertexData(m); uint* ix = IndexData(m); int T = m.IndexCount / 3, N = m.VertexCount, st = m.Stride;
            Func<uint, Vec> pos = v => { float* f = (float*)(V + (long)v * st + m.PosAt); return new Vec(f[0], f[1], f[2]); };
            var L = new float[T]; var F = new float[T];
            for (int t = 0; t < T; t++)
            {
                uint a = ix[3 * t], b = ix[3 * t + 1], c = ix[3 * t + 2]; if (a >= N || b >= N || c >= N) { L[t] = -1; continue; } Vec p = pos(a), q = pos(b), r = pos(c);
                L[t] = Math.Max((p - q).Length, Math.Max((q - r).Length, (r - p).Length)); var n = Vec.Cross(q - p, r - p); float l = n.Length; F[t] = 1; if (!(l > 1e-12f)) continue; float s = 0;
                foreach (uint v in new[] { a, b, c }) { float* f = (float*)(V + (long)v * st + m.NormalAt); var d = new Vec(f[0], f[1], f[2]); float ld = d.Length; s += ld > 1e-6f ? Math.Abs(Vec.Dot(n, d)) / (l * ld) : 1; }
                F[t] = s / 3;
            }
            // a triangle that faces the same way as each of its three points, on the side the whole part uses, is right however long it is (the flat sides of a square tube)
            var fine = new bool[T];
            if (E("NOFINE"))
            {
                var lo = new float[T]; var hi = new float[T]; int plus = 0, minus = 0;
                for (int t = 0; t < T; t++)
                {
                    if (!(L[t] > 0)) continue; Vec p = pos(ix[3 * t]); var n = Vec.Cross(pos(ix[3 * t + 1]) - p, pos(ix[3 * t + 2]) - p); float l = n.Length; if (!(l > 1e-12f)) continue; lo[t] = 1; hi[t] = -1;
                    for (int k = 0; k < 3; k++) { float* f = (float*)(V + (long)ix[3 * t + k] * st + m.NormalAt); var d = new Vec(f[0], f[1], f[2]); float ld = d.Length, c = ld > 1e-6f ? Vec.Dot(n, d) / (l * ld) : 0; if (!(c >= -2)) c = 0; lo[t] = Math.Min(lo[t], c); hi[t] = Math.Max(hi[t], c); }
                    if (lo[t] > 0.7f) plus++; else if (hi[t] < -0.7f) minus++;
                }
                Func<int, bool> known = t => { for (int k = 0; k < 3; k++) { uint v = ix[3 * t + k]; if (v >= doubt.Length || doubt[v] || Odd(V + (long)v * st + m.PosAt)) return false; } return true; };
                bool up = plus >= 5 * minus, down = minus >= 5 * plus; var agrees = new bool[T];
                if (up != down) for (int t = 0; t < T; t++) { agrees[t] = L[t] > 0 && (up ? lo[t] > 0.35f : hi[t] < -0.35f); fine[t] = agrees[t] && known(t); }
                // with a rebuilt point it needs a neighbour in the list of about the same length on a shared edge
                var first = (bool[])fine.Clone();
                for (int t = 0; t < T; t++) if (agrees[t] && !first[t]) for (int q = Math.Max(0, t - 4); q < Math.Min(T, t + 5) && !fine[t]; q++)
                        {
                            if (!first[q] || L[t] > 1.3f * L[q]) continue; int same = 0; for (int k = 0; k < 3; k++) for (int j = 0; j < 3; j++) if (ix[3 * t + k] == ix[3 * q + j]) same++; if (same >= 2) fine[t] = true;
                        }
            }
            // compared with the triangles stored around it: much longer, and lying across the directions of its own points
            var cut = new bool[T]; int count = 0; var w = new List<float>(64);
            for (int t = 0; t < T; t++)
            {
                if (L[t] < 0 || float.IsNaN(L[t])) { cut[t] = true; count++; continue; } bool odd = Odd(V + (long)ix[3 * t] * st + m.PosAt) || Odd(V + (long)ix[3 * t + 1] * st + m.PosAt) || Odd(V + (long)ix[3 * t + 2] * st + m.PosAt); if (F[t] >= 0.5f && !odd) continue;
                w.Clear(); for (int span = 30; span <= 240 && w.Count < 6; span *= 2) { w.Clear(); for (int q = Math.Max(0, t - span); q < Math.Min(T, t + span + 1); q++) if (q != t && L[q] > 1e-6f) w.Add(L[q]); } if (w.Count < 6) continue; w.Sort(); float md = w[w.Count / 2];      // triangles squeezed to a point say nothing about size
                if (md > 0 && !fine[t] && L[t] > md * (odd ? 2.5f : 5)) { cut[t] = true; count++; }
            }
            // behind the first damaged point: a large triangle that lies at an angle to its own points, against the size of the triangles that are certainly sound
            int[] fr0; if (Environment.GetEnvironmentVariable("NOBIG") == null && front.TryGetValue(m, out fr0))
            {
                var sz = new List<float>(); for (int t = 0; t < T; t++) if (L[t] > 0 && F[t] >= 0.8f) sz.Add(L[t]);
                if (sz.Count >= 30) { sz.Sort(); float sm = sz[sz.Count / 2], big = sz[(int)(sz.Count * 0.98)]; float fmax = 0; int fn = 0; for (int t = 0; t < T; t++) if (L[t] > 0 && ix[3 * t] < fr0[1] && ix[3 * t + 1] < fr0[1] && ix[3 * t + 2] < fr0[1]) { fn++; fmax = Math.Max(fmax, L[t]); } if (fn < 50 || fn < T * 0.15f) fmax = float.MaxValue;      /* too little sound part to compare with: do not judge */      /* the longest triangle where the part is certainly sound */
                    for (int t = 0; t < T; t++) if (!cut[t] && !fine[t] && E("NOSLANT") && L[t] > 0.2f && F[t] < 0.5f && L[t] > Math.Max(3 * sm, big) && (ix[3 * t] >= fr0[1] || ix[3 * t + 1] >= fr0[1] || ix[3 * t + 2] >= fr0[1])) { cut[t] = true; count++; }
                    // far longer than nearly every sound triangle and built on a rebuilt point: the point was joined to the wrong side of the part
                    for (int t = 0; t < T; t++) if (!cut[t] && !fine[t] && E("NOLONG") && L[t] > 0.2f && L[t] > 8 * sm && F[t] < 0.7f && (ix[3 * t] >= fr0[1] || ix[3 * t + 1] >= fr0[1] || ix[3 * t + 2] >= fr0[1])) { cut[t] = true; count++; }      /* very long and not lying flat on its own points */
                    Func<int, bool> Bent = t => { if (m.NormalAt < 0) return false; float lo = 1; for (int e = 0; e < 3; e++) { float* na = (float*)(V + (long)ix[3 * t + e] * st + m.NormalAt), nb = (float*)(V + (long)ix[3 * t + (e + 1) % 3] * st + m.NormalAt); float la = (float)Math.Sqrt(na[0] * na[0] + na[1] * na[1] + na[2] * na[2]), lb = (float)Math.Sqrt(nb[0] * nb[0] + nb[1] * nb[1] + nb[2] * nb[2]); if (la > 1e-6f && lb > 1e-6f) lo = Math.Min(lo, (na[0] * nb[0] + na[1] * nb[1] + na[2] * nb[2]) / (la * lb)); } return lo < 0.9f; };      /* its points do not all face one way */
                    for (int t = 0; t < T; t++) if (!cut[t] && !fine[t] && E("NOHUGE") && L[t] > 0.5f && L[t] > 4 * sm && (ix[3 * t] >= fr0[1] || ix[3 * t + 1] >= fr0[1] || ix[3 * t + 2] >= fr0[1])) { bool d = false; for (int k = 0; k < 3; k++) { uint v = ix[3 * t + k]; if (v < doubt.Length && doubt[v]) d = true; } if ((L[t] > 1.5f * big && d || L[t] > 1.6f * big && L[t] > 8 * sm && Bent(t)) && L[t] > 1.3f * fmax) { cut[t] = true; count++; } }
                    // a long triangle whose own points face very different ways joins a wall to a floor: wrong
                    if (m.NormalAt >= 0 && Environment.GetEnvironmentVariable("TWIST") != null)      /* off: low-detail shells have smooth directions across sharp corners */
                        for (int t = 0; t < T; t++)
                        {
                            if (cut[t] || L[t] <= 0.2f || L[t] <= 3 * sm || !(ix[3 * t] >= fr0[1] || ix[3 * t + 1] >= fr0[1] || ix[3 * t + 2] >= fr0[1])) continue;
                            float lo = 1;
                            for (int e = 0; e < 3; e++)
                            {
                                float* na = (float*)(V + (long)ix[3 * t + e] * st + m.NormalAt), nb = (float*)(V + (long)ix[3 * t + (e + 1) % 3] * st + m.NormalAt);
                                float la = (float)Math.Sqrt(na[0] * na[0] + na[1] * na[1] + na[2] * na[2]), lb = (float)Math.Sqrt(nb[0] * nb[0] + nb[1] * nb[1] + nb[2] * nb[2]);
                                if (la < 1e-6f || lb < 1e-6f) continue; lo = Math.Min(lo, (na[0] * nb[0] + na[1] * nb[1] + na[2] * nb[2]) / (la * lb));
                            }
                            if (lo < 0.3f) { cut[t] = true; count++; }
                        }
                    // width (height over the longest side): a cage of thin tubes has long but narrow triangles; a wide sheet between its tubes is wrong
                    if (Environment.GetEnvironmentVariable("NOWIDE") == null)
                    {
                        var H = new float[T]; var hs = new List<float>(); for (int t = 0; t < T; t++) { H[t] = -1; if (L[t] <= 0) continue; Vec p = pos(ix[3 * t]), q = pos(ix[3 * t + 1]), r = pos(ix[3 * t + 2]); H[t] = Vec.Cross(q - p, r - p).Length / L[t]; if (F[t] >= 0.8f && !float.IsNaN(H[t])) hs.Add(H[t]); }
                        if (hs.Count >= 50)
                        {
                            hs.Sort(); float wide = Math.Max(hs[(int)(hs.Count * 0.99)] * 2.5f, 0.5f * sm);
                            float p99 = hs[(int)(hs.Count * 0.99)]; for (int t = 0; t < T; t++) if (!cut[t] && !fine[t] && L[t] > 0.2f && H[t] > wide && (F[t] < 0.6f || H[t] > 8 * p99) && (ix[3 * t] >= fr0[1] || ix[3 * t + 1] >= fr0[1] || ix[3 * t + 2] >= fr0[1])) { cut[t] = true; count++; }
                        }
                    }
                    // a large triangle joined to far points covers a very different amount of picture than the sound triangles near it in the list
                    if (m.UvAt >= 0 && Environment.GetEnvironmentVariable("NODENS") == null)
                    {
                        var D = new float[T]; for (int t = 0; t < T; t++)
                        {
                            D[t] = -1; if (L[t] <= 0) continue; Vec p = pos(ix[3 * t]), q = pos(ix[3 * t + 1]), r = pos(ix[3 * t + 2]); float ar = Vec.Cross(q - p, r - p).Length; if (!(ar > 1e-10f)) continue;
                            float* u0 = (float*)(V + (long)ix[3 * t] * st + m.UvAt), u1 = (float*)(V + (long)ix[3 * t + 1] * st + m.UvAt), u2 = (float*)(V + (long)ix[3 * t + 2] * st + m.UvAt);
                            float ua = Math.Abs((u1[0] - u0[0]) * (u2[1] - u0[1]) - (u2[0] - u0[0]) * (u1[1] - u0[1])); if (float.IsNaN(ua) || float.IsInfinity(ua)) continue; D[t] = (float)Math.Sqrt(ua / ar);
                        }
                        var near = new List<float>(256);
                        for (int t = 0; t < T; t++)
                        {
                            if (cut[t] || fine[t] || L[t] <= 0.2f || L[t] <= 2.5f * sm || D[t] < 0 || F[t] >= 0.6f || !(ix[3 * t] >= fr0[1] || ix[3 * t + 1] >= fr0[1] || ix[3 * t + 2] >= fr0[1])) continue;
                            near.Clear(); for (int q = Math.Max(0, t - 300); q < Math.Min(T, t + 300); q++) if (q != t && D[q] > 0 && F[q] >= 0.8f && L[q] <= 2.5f * sm) near.Add(D[q]);      /* small triangles that follow their points: almost all sound */
                            if (near.Count < 20) continue; near.Sort(); float lo = near[near.Count / 10], hi = near[near.Count * 9 / 10];
                            if (D[t] > hi * 2.5f || D[t] < lo / 3) { cut[t] = true; count++; }
                        }
                    }
                }
            }
            // a triangle made of rebuilt points that lies across their stored directions is wrong, however short it is
            string ln = (m.Name ?? "").ToLowerInvariant(); bool halfAll = m.LostTriangles * 2 >= T, half = halfAll && (ln.Contains("glass") || ln.Contains("light"));      /* lamp glass that lost half of itself: guessed triangles cross the lamp */
            for (int t = 0; t < T; t++) if (!cut[t] && L[t] >= 0 && (F[t] < 0.3f || half)) { int nd = 0; for (int k = 0; k < 3; k++) { uint v = ix[3 * t + k]; if (v < doubt.Length && doubt[v]) nd++; } if (F[t] < 0.3f && (nd >= 2 || halfAll) || half && nd >= 1) { cut[t] = true; count++; } }      /* in a part that lost half of itself no such triangle is trusted */
            // where the part is certainly sound its triangles follow the stored directions; if nearly all of them do, one that lies across them was joined to wrong points
            int[] fr; if (front.TryGetValue(m, out fr))
            {
                int base0 = 0, off = 0; for (int t = 0; t < Math.Min(T, fr[0]); t++) { if (L[t] < 0 || ix[3 * t] >= fr[1] || ix[3 * t + 1] >= fr[1] || ix[3 * t + 2] >= fr[1]) continue; base0++; if (F[t] < 0.4f) off++; }
                Func<int, bool> behind = t => t >= fr[0] || ix[3 * t] >= fr[1] || ix[3 * t + 1] >= fr[1] || ix[3 * t + 2] >= fr[1]; int rest = 0, wrong = 0; for (int t = 0; t < T; t++) if (L[t] >= 0 && behind(t)) { rest++; if (F[t] < 0.4f) wrong++; }
                // a short sound beginning is enough when much of the rest lies across its own directions
                if (base0 >= 40 && off * 100 < base0 || base0 >= 8 && off * 20 <= base0 && wrong * 100 >= rest * 15) for (int t = 0; t < T; t++) if (!cut[t] && L[t] >= 0 && F[t] < 0.4f && behind(t)) { cut[t] = true; count++; }
            }
            // a rebuilt triangle whose picture is stretched far more or less than around it got a wrong point
            if (m.UvAt >= 0)
            {
                var D = new float[T]; var bad = new bool[T];
                for (int t = 0; t < T; t++)
                {
                    D[t] = -1; if (L[t] < 0 || cut[t]) continue; uint a = ix[3 * t], b = ix[3 * t + 1], c = ix[3 * t + 2]; bad[t] = a >= doubt.Length || b >= doubt.Length || c >= doubt.Length || doubt[a] || doubt[b] || doubt[c];
                    float ua, va, ub, vb, uc, vc; m.Uv(V + (long)a * st, out ua, out va); m.Uv(V + (long)b * st, out ub, out vb); m.Uv(V + (long)c * st, out uc, out vc);
                    float uv = Math.Abs((ub - ua) * (vc - va) - (uc - ua) * (vb - va)) * 0.5f; Vec p = pos(a); float s = Vec.Cross(pos(b) - p, pos(c) - p).Length * 0.5f;
                    if (s > 1e-12f && uv > 1e-14f && !float.IsNaN(uv)) D[t] = (float)Math.Log(uv / s);
                }
                for (int t = 0; t < T; t++)
                {
                    if (!bad[t] || D[t] == -1 || cut[t]) continue; w.Clear(); for (int q = Math.Max(0, t - 40); q < Math.Min(T, t + 41); q++) if (!bad[q] && D[q] != -1) w.Add(D[q]); if (w.Count < 8) continue; w.Sort();
                    float lo = w[w.Count / 10], hi = w[w.Count * 9 / 10]; if (D[t] > hi + 2.8f || D[t] < lo - 2.8f) { cut[t] = true; count++; }
                }
            }
            // a triangle on its own, far larger than any triangle that hangs together with others
            var uses = new Dictionary<long, int>(); Func<uint, long> key = v => { var p = pos(v); return (long)Math.Round(p.X * 5000) * 73856093L ^ (long)Math.Round(p.Y * 5000) * 19349663L ^ (long)Math.Round(p.Z * 5000) * 83492791L; };
            var area = new float[T]; for (int t = 0; t < T; t++) { if (L[t] < 0) continue; Vec p = pos(ix[3 * t]); area[t] = Vec.Cross(pos(ix[3 * t + 1]) - p, pos(ix[3 * t + 2]) - p).Length * 0.5f; for (int k = 0; k < 3; k++) { long q = key(ix[3 * t + k]); int c; uses.TryGetValue(q, out c); uses[q] = c + 1; } }
            Func<int, bool> alone = t => { for (int k = 0; k < 3; k++) if (uses[key(ix[3 * t + k])] > 1) return false; return true; };
            float joined = 0; for (int t = 0; t < T; t++) if (L[t] >= 0 && !cut[t] && !alone(t)) joined = Math.Max(joined, area[t]);
            if (joined > 0) for (int t = 0; t < T; t++) if (L[t] >= 0 && !cut[t] && area[t] > joined * 4 && alone(t)) { cut[t] = true; count++; }
            if (count == 0) return; int kept = 0; for (int t = 0; t < T; t++) { if (cut[t]) continue; for (int k = 0; k < 3; k++) ix[3 * kept + k] = ix[3 * t + k]; kept++; }
            m.IndexCount = kept * 3; m.LostTriangles += count; m.Note = (m.Note ?? "") + ", " + count + " stretched triangles left out";
        }

        /// <summary>When a large piece of a part is missing, its complete version of the next detail level is the better choice.</summary>
        bool Replace(Mesh m)
        {
            int all = m.IndexCount / 3 + m.LostTriangles; if (m.Name == null || all == 0 || m.LostTriangles < 20 || m.LostTriangles < all * 0.08 && (m.LostTriangles < 300 || m.LostTriangles < all * 0.04)) return false;
            string want = System.Text.RegularExpressions.Regex.Replace(m.Name, @"_a(\d*)(shape\d*)$", "_b$1$2", System.Text.RegularExpressions.RegexOptions.IgnoreCase); if (want == m.Name || m.Sphere == null) return false;
            string stem = want.Substring(0, want.ToLowerInvariant().LastIndexOf("shape") + 5); Mesh best = null; float off = 0.3f;
            foreach (var s in Meshes)
            {
                if (!s.Intact || s.Name == null || s.Sphere == null || !s.Name.StartsWith(stem, StringComparison.OrdinalIgnoreCase) || s.Stride != m.Stride || s.Decl != m.Decl || s.LostTriangles * 50 > s.IndexCount / 3) continue;
                var d = new Vec(s.Sphere[0] - m.Sphere[0], s.Sphere[1] - m.Sphere[1], s.Sphere[2] - m.Sphere[2]).Length / Math.Max(1e-6f, m.Sphere[3]) + Math.Abs(s.Sphere[3] / Math.Max(1e-6f, m.Sphere[3]) - 1); if (d < off) { off = d; best = s; }
            }
            if (best == null) return false; long vb = (long)best.VertexCount * best.Stride, ib = 4L * best.IndexCount; var own = new NativeBuffer(vb + ib); NativeBuffer.Copy(VertexData(best), own.Ptr, vb); NativeBuffer.Copy((byte*)IndexData(best), own.Ptr + vb, ib);
            if (m.Own != null) m.Own.Dispose(); m.Own = own; m.VertexCount = best.VertexCount; m.IndexCount = best.IndexCount; m.Intact = true; m.Problem = null; m.Note = "replaced by the next detail level, " + 100 * m.LostTriangles / all + "% was missing in the game file"; m.LostTriangles = 0; m.Guessed = 0; return true;
        }

        sealed class Work
        {
            public Mesh M; public byte* V; public uint* Ix; public int St, N; public HashSet<int> Open; public int[] PosCopies, NormCopies;
            public int[] Weld; public List<Vec> At; public Dictionary<long, int> Index; public List<List<int>> Of;
            public Dictionary<long, int> Edges = new Dictionary<long, int>(Mix.It); public int Rims;      // how many edges have no neighbour
            public Dictionary<int, HashSet<int>> Out = new Dictionary<int, HashSet<int>>(), In = new Dictionary<int, HashSet<int>>();
            public Vec Pos(int i) { float* f = (float*)(V + (long)i * St + M.PosAt); return new Vec(f[0], f[1], f[2]); }
            public Vec Norm(int i) { if (M.NormalAt < 0) return new Vec(); float* f = (float*)(V + (long)i * St + M.NormalAt); var n = new Vec(f[0], f[1], f[2]); float l = n.Length; return l > 0.99f && l < 1.01f || !(l > 1e-20f) ? n : new Vec(n.X / l, n.Y / l, n.Z / l); }
            static long Key(Vec p) { long a = (long)Math.Round(p.X * 20000.0), b = (long)Math.Round(p.Y * 20000.0), c = (long)Math.Round(p.Z * 20000.0); return (a & 0x1FFFFF) << 42 | (b & 0x1FFFFF) << 21 | c & 0x1FFFFF; }
            public int Find(Vec p) { int w; return Index.TryGetValue(Key(p), out w) && At[w].Near(p, 0.0002f) ? w : -1; }
            public int Join(int v) { var p = Pos(v); long k = Key(p); int w; if (!Index.TryGetValue(k, out w)) { Index[k] = w = At.Count; At.Add(p); Of.Add(new List<int>()); Alt.Add(-1); }
                if (Split && Of[w].Count > 0 && Vec.Dot(Norm(v), Norm(Of[w][0])) < -0.5f) { if (Alt[w] < 0) { Alt[w] = At.Count; At.Add(p); Of.Add(new List<int>()); Alt.Add(w); } w = Alt[w]; }
                Of[w].Add(v); return Weld[v] = w;
            }
            /// <summary>Places on the edge of small holes (up to 14 open edges); real openings of a surface are larger.</summary>
            public HashSet<int> SmallHoles()
            {
                if (small != null) return small; small = new HashSet<int>(); var link = new Dictionary<int, List<int>>();
                foreach (var e in Edges) { int a = (int)(e.Key >> 32), b = (int)e.Key; if (!IsOpen(a, b)) continue; List<int> l; if (!link.TryGetValue(a, out l)) link[a] = l = new List<int>(2); l.Add(b); if (!link.TryGetValue(b, out l)) link[b] = l = new List<int>(2); l.Add(a); }
                var seen = new HashSet<int>(); foreach (int s in link.Keys)
                {
                    if (!seen.Add(s)) continue; var group = new List<int> { s }; int ends = 0; for (int k = 0; k < group.Count; k++) { ends += link[group[k]].Count; foreach (int o in link[group[k]]) if (seen.Add(o)) group.Add(o); }
                    if (ends <= 28) foreach (int g in group) small.Add(g);
                }
                return small;
            }
            HashSet<int> small; public void Forget() { small = null; }
            /// <summary>The longest edge that is usual around a place in the list; a repaired triangle may not be much longer.</summary>
            public float Reach(int t)
            {
                float r = 0; int T = M.IndexCount / 3; for (int q = Math.Max(0, t - 30); q < Math.Min(T, t + 31); q++) for (int k = 0; k < 3; k++) { uint i = Ix[3 * q + k], j = Ix[3 * q + (k + 1) % 3]; if (i >= N || j >= N || Weld[i] < 0 || Weld[j] < 0) continue; r = Math.Max(r, (At[Weld[i]] - At[Weld[j]]).Length); }
                return r * 1.5f;
            }
            public Dictionary<int, List<float[]>> Like; public List<int> Alt = new List<int>(); public bool Split; public float Side = 1;      // Side -1: the surface is stored facing inwards
            /// <summary>The joined place that belongs to the side the normal points to.</summary>
            public int Find(Vec p, Vec n) { int q = Find(p); if (q >= 0 && Alt[q] >= 0 && Of[q].Count > 0 && Vec.Dot(Norm(Of[q][0]), n) < 0) return Alt[q]; return q; }
            public Dictionary<int, Vec> Back = new Dictionary<int, Vec>();      // where a doubtful point was stored
            public Dictionary<long, List<Twin>> Twins; bool[] seen;
            public bool Seen(int v) { if (seen == null) { seen = new bool[N]; for (int i = 0; i < M.IndexCount; i++) if (Ix[i] < N) seen[Ix[i]] = true; } return seen[v]; }
            public bool HasTwin(int a, int b, int c) { List<Twin> l; if (!Twins.TryGetValue(Pair(a, b), out l)) return false; foreach (var o in l) if (o.At.Near(At[c], 0.0002f)) return true; return false; }
            public void BuildWeld() { Weld = new int[N]; At = new List<Vec>(); Of = new List<List<int>>(); Index = new Dictionary<long, int>(N, Mix.It); for (int i = 0; i < N; i++) if (Open.Contains(i)) Weld[i] = -1; else Join(i);
                if (M.NormalAt < 0 || Split) return; int two = 0, many = 0;
                for (int q = 0; q < At.Count; q++) { many++; if (Of[q].Count < 2) continue; var a = Norm(Of[q][0]); foreach (int o in Of[q]) if (Vec.Dot(a, Norm(o)) < -0.8f) { two++; break; } }
                if (two * 4 > many) { Split = true; Alt.Clear(); BuildWeld(); }
            }
            public void FindSide(bool[] missing) { if (M.NormalAt < 0) return; int plus = 0, minus = 0; for (int t = 0; t < M.IndexCount / 3; t++) { if (missing[t]) continue; float f = Facing(this, Ix[3 * t], Ix[3 * t + 1], Ix[3 * t + 2]); if (f > 0.3f && f < 0.9999999f || f > 0.99f) plus++; else if (f < -0.3f) minus++; } if (minus > plus) Side = -1; }
            static long E(int a, int b) { return (long)a << 32 | (uint)b; }
            public int Count(int a, int b) { int c; return Edges.TryGetValue(E(a, b), out c) ? c : 0; }
            public void Remove(int a, int b) { if (a < 0 || b < 0 || a == b) return; Edges[E(a, b)] = Count(a, b) - 1; Rims += IsOpen(b, a) ? 1 : -1; }
            public void Tri(uint a, uint b, uint c, bool add) { int x = Weld[a], y = Weld[b], z = Weld[c]; if (add) { Edge(x, y); Edge(y, z); Edge(z, x); } else { Remove(x, y); Remove(y, z); Remove(z, x); } }
            /// <summary>An edge a-b whose neighbour on the other side is missing.</summary>
            public bool IsOpen(int a, int b) { return Count(a, b) > Count(b, a); }
            public void Edge(int a, int b)
            {
                if (a < 0 || b < 0 || a == b) return; Rims += IsOpen(b, a) ? -1 : 1; Edges[E(a, b)] = Count(a, b) + 1; HashSet<int> h;
                if (!Out.TryGetValue(a, out h)) Out[a] = h = new HashSet<int>(); h.Add(b); if (!In.TryGetValue(b, out h)) In[b] = h = new HashSet<int>(); h.Add(a);
            }
        }

        /// <summary>
        /// A gap can end inside the position of a point. Directions behind it are fine then, but the place is wrong.
        /// Such a point is taken out when it does not fit its surface, and placed again like a lost one.
        /// </summary>
        static void Doubt(Work w, Damage h, bool[] missing)
        {
            var of = h.Maybe.Where(v => v < w.N && !w.Open.Contains(v) && !w.Back.ContainsKey(v)).ToDictionary(v => v, v => new List<int>()); if (of.Count == 0) return; int T = w.M.IndexCount / 3;
            for (int t = 0; t < T; t++) if (!missing[t]) for (int k = 0; k < 3; k++) { List<int> l; if (of.TryGetValue((int)w.Ix[3 * t + k], out l)) l.Add(t); }
            foreach (var kv in of)
            {
                int v = kv.Key, p = w.Weld[v]; if (kv.Value.Count == 0) continue; bool turned = false, loose = w.Of[p].Count == 1; int outer = 0, joined = 0, faces = 0; float reach = w.Reach(kv.Value[0]) * 1.4f; var own = w.At[p];
                float usual = 0; int T0 = kv.Value[0]; for (int t = Math.Max(0, T0 - 25); t < Math.Min(T, T0 + 26); t++) if (!missing[t] && !kv.Value.Contains(t)) for (int k = 0; k < 3; k++) { int a = w.Weld[w.Ix[3 * t + k]], b = w.Weld[w.Ix[3 * t + (k + 1) % 3]]; if (a >= 0 && b >= 0) usual = Math.Max(usual, (w.At[a] - w.At[b]).Length); }
                foreach (int t in kv.Value)
                {
                    uint a = w.Ix[3 * t], b = w.Ix[3 * t + 1], c = w.Ix[3 * t + 2]; if (w.Weld[a] < 0 || w.Weld[b] < 0 || w.Weld[c] < 0) continue; faces++; if (Facing(w, a, b, c) < 0.35f) turned = true;
                    for (int k = 0; k < 3; k++) { int i = (int)w.Ix[3 * t + k], j = (int)w.Ix[3 * t + (k + 1) % 3]; if (i != v && j != v) continue; if (usual > 0 && (w.At[w.Weld[i]] - w.At[w.Weld[j]]).Length > usual * 2.5f) turned = true; outer++; if (w.Count(w.Weld[j], w.Weld[i]) > 0) joined++; }
                }
                if (!loose) continue;                                                        // another point has the same place: it is right
                // the same place except for the bytes in front of the cut
                int near = -1; float off = float.MaxValue; for (int q = 0; q < w.At.Count; q++) { var o = w.At[q]; if (q == p || Math.Abs(o.Z - own.Z) > 5e-5f) continue; float dx = Math.Abs(o.X - own.X), dy = Math.Abs(o.Y - own.Y); if (dy > 5e-5f && !turned) continue; if (dx + dy < off && dx + dy < (turned ? 1e9f : usual)) { off = dx + dy; near = q; } }
                if (!turned && (joined == outer || near < 0)) continue;
                foreach (int t in kv.Value) { int a = w.Weld[w.Ix[3 * t]], b = w.Weld[w.Ix[3 * t + 1]], c = w.Weld[w.Ix[3 * t + 2]]; w.Remove(a, b); w.Remove(b, c); w.Remove(c, a); }
                w.Open.Add(v); w.Weld[v] = -1; w.Of[p].Remove(v); w.Back[v] = own;
                foreach (int t in kv.Value) for (int k = 0; k < 3; k++) { int i = (int)w.Ix[3 * t + k], j = (int)w.Ix[3 * t + (k + 1) % 3]; if (i != v && j != v) w.Edge(w.Weld[i], w.Weld[j]); }
            }
        }

        /// <summary>Offsets inside a point where the position (or normal) is stored a second time.</summary>
        static int[] CopiesOf(Work w, int at, int[] offsets)
        {
            var r = new List<int> { at };
            foreach (int o in offsets)
            {
                if (o == at || o + 12 > w.St) continue; int same = 0, seen = 0;
                for (int i = 0; i < w.N && seen < 60; i += Math.Max(1, w.N / 60)) { if (w.Open.Contains(i)) continue; seen++; float* a = (float*)(w.V + (long)i * w.St + at), b = (float*)(w.V + (long)i * w.St + o); if (Math.Abs(a[0] - b[0]) < 1e-4f && Math.Abs(a[1] - b[1]) < 1e-4f && Math.Abs(a[2] - b[2]) < 1e-4f) same++; }
                if (seen > 0 && same >= seen * 0.95) r.Add(o);
            }
            return r.ToArray();
        }

        internal void Heal(Mesh m, List<Mesh> all)
        {
            var h = m.Harm; var w = new Work { M = m, V = VertexData(m), Ix = IndexData(m), St = m.Stride, N = m.VertexCount, Open = new HashSet<int>(h.Points) };
            w.PosCopies = CopiesOf(w, m.PosAt, m.Floats); w.NormCopies = m.NormalAt < 0 ? new int[0] : CopiesOf(w, m.NormalAt, m.Units);
            var missing = new bool[m.IndexCount / 3 + 1]; foreach (var r in h.Ranges) for (int t = r[0] / 3; t <= (r[1] - 1) / 3 && t < missing.Length; t++) missing[t] = true;
            missing[m.IndexCount / 3] = false;
            foreach (var c in h.Copies) if (!CopyFits(w, h, missing, c)) { for (int v = c[0]; v < c[1]; v++) { h.Points.Add(v); w.Open.Add(v); h.Maybe.Remove(v); h.Maybe.Add(c[1]); for (int x = 0; x < w.St; x++) w.V[(long)v * w.St + x] = 0; } }
            CopyPoints(w, h, all, false);
            BackSides(w, h, missing);
            if (w.Open.Count > 0 || missing.Contains(true) || h.Maybe.Count > 0)
            {
                w.BuildWeld(); w.FindSide(missing);
                for (int t = 0; t < m.IndexCount / 3; t++)
                {
                    if (missing[t]) continue; int a = (int)w.Ix[3 * t], b = (int)w.Ix[3 * t + 1], c = (int)w.Ix[3 * t + 2];
                    w.Edge(w.Weld[a], w.Weld[b]); w.Edge(w.Weld[b], w.Weld[c]); w.Edge(w.Weld[c], w.Weld[a]);
                }
                if (h.Maybe.Count > 0) Doubt(w, h, missing);
                FindTwins(w, missing, all);
                CopyTriangles(w, h, missing, all);
                var part = new List<int>(); if (w.Open.Count > 0) for (int t = 0; t < m.IndexCount / 3; t++) if (!missing[t] && (w.Weld[w.Ix[3 * t]] < 0 || w.Weld[w.Ix[3 * t + 1]] < 0 || w.Weld[w.Ix[3 * t + 2]] < 0)) part.Add(t);
                if (w.Open.Count > 0) { TwinPoints(w, h, part, true); FitPoints(w, h, part); TwinPoints(w, h, part, false); RingPoints(w, h, part); FitPoints(w, h, part); }
                if (h.Maybe.Count > 0 && h.Points.Count > 0)
                {   // once more, now that the neighbours have their places
                    int open = w.Open.Count; Doubt(w, h, missing);
                    if (w.Open.Count > open)
                    {   // neighbours that were fitted to the wrong place are done again as well
                        var again = new HashSet<int>(); int T = m.IndexCount / 3; for (int t = 0; t < T; t++) { if (missing[t]) continue; bool hit = false; for (int k = 0; k < 3; k++) hit |= w.Weld[w.Ix[3 * t + k]] < 0; if (hit) for (int k = 0; k < 3; k++) { int u = (int)w.Ix[3 * t + k]; if (w.Weld[u] >= 0 && h.Points.Contains(u)) again.Add(u); } }
                        for (int t = 0; t < T; t++) if (!missing[t]) for (int k = 0; k < 3; k++) { int i = (int)w.Ix[3 * t + k], j = (int)w.Ix[3 * t + (k + 1) % 3]; if (again.Contains(i) || again.Contains(j)) w.Remove(w.Weld[i], w.Weld[j]); }
                        foreach (int u in again) { w.Of[w.Weld[u]].Remove(u); w.Weld[u] = -1; w.Open.Add(u); }
                        part.Clear(); for (int t = 0; t < m.IndexCount / 3; t++) if (!missing[t] && (w.Weld[w.Ix[3 * t]] < 0 || w.Weld[w.Ix[3 * t + 1]] < 0 || w.Weld[w.Ix[3 * t + 2]] < 0)) part.Add(t); RingPoints(w, h, part); FitPoints(w, h, part); }
                }
                if (w.Open.Count > 0) GuessPoints(w, h, part);
                foreach (var b in w.Back) if (w.Open.Contains(b.Key))
                    {   // no better place found
                        SetPos(w, b.Key, b.Value); w.Open.Remove(b.Key); w.Join(b.Key); var tris = new List<int>(); for (int t = 0; t < m.IndexCount / 3; t++) if (!missing[t] && (w.Ix[3 * t] == b.Key || w.Ix[3 * t + 1] == b.Key || w.Ix[3 * t + 2] == b.Key)) tris.Add(t); Settle(w, b.Key, tris);
                    }
                FillHoles(w, h, missing); Dress(w, h, missing, all, s => (long)VertexData(s));
            }
            foreach (int v in w.Open) { int x = v; while (x > 0 && w.Open.Contains(x)) x--; if (x != v) NativeBuffer.Copy(w.V + (long)x * w.St, w.V + (long)v * w.St, w.St); }
            h.Dropped = w.Open.Count; h.Open = w.Open; h.Missing = missing;
        }

        /// <summary>Points copied from a place that only looks alike leave open edges or stretched triangles behind.</summary>
        static bool CopyFits(Work w, Damage h, bool[] missing, int[] run)
        {
            int T = w.M.IndexCount / 3; uint* ix = w.Ix; var edges = new HashSet<string>(); Func<uint, string> key = i => { var p = w.Pos((int)i); return Math.Round(p.X * 4000 + 0.013) + "," + Math.Round(p.Y * 4000 + 0.013) + "," + Math.Round(p.Z * 4000 + 0.013); };
            var mine = new List<int>(); for (int t = 0; t < T; t++) if (!missing[t]) for (int k = 0; k < 3; k++) if (ix[3 * t + k] >= run[0] && ix[3 * t + k] < run[1]) { mine.Add(t); break; }
            if (mine.Count == 0) return true; var near = new HashSet<int>(); foreach (int t in mine) for (int q = Math.Max(0, t - 30); q < Math.Min(T, t + 31); q++) if (!missing[q] && !w.Open.Contains((int)ix[3 * q]) && !w.Open.Contains((int)ix[3 * q + 1]) && !w.Open.Contains((int)ix[3 * q + 2])) near.Add(q); foreach (int t in mine) near.Remove(t);
            float usual = 0; foreach (int t in near) for (int k = 0; k < 3; k++) usual = Math.Max(usual, (w.Pos((int)ix[3 * t + k]) - w.Pos((int)ix[3 * t + (k + 1) % 3])).Length);
            for (int t = 0; t < T; t++) if (!missing[t]) for (int k = 0; k < 3; k++) edges.Add(key(ix[3 * t + k]) + ">" + key(ix[3 * t + (k + 1) % 3]));
            Func<IEnumerable<int>, float> joined = list => { int all = 0, ok = 0; foreach (int t in list) for (int k = 0; k < 3; k++) { string a = key(ix[3 * t + k]), b = key(ix[3 * t + (k + 1) % 3]); if (a == b) continue; all++; if (edges.Contains(b + ">" + a)) ok++; } return all == 0 ? 1 : (float)ok / all; };
            int odd = 0, flat = 0; foreach (int t in mine) { Vec a = w.Pos((int)ix[3 * t]), b = w.Pos((int)ix[3 * t + 1]), c = w.Pos((int)ix[3 * t + 2]), n = Vec.Cross(b - a, c - a); if (near.Count > 10 && Math.Max((a - b).Length, Math.Max((b - c).Length, (c - a).Length)) > usual * 1.5f) odd++; float l = n.Length; if (l < 1e-10f) flat++; }
            float j0 = joined(near), j1 = joined(mine); bool fits = odd == 0 && j1 > j0 - (run[2] >= 150 ? 0.2f : 0.1f) && flat * 3 <= mine.Count;
            return fits;
        }

        /// <summary>
        /// Last look at the rebuilt points: one that lies outside of everything that was read from the file, or that pulls a long
        /// spike against the stored directions, is wrong. A missing triangle is hardly seen, a spike is.
        /// </summary>
        void Strays(Mesh m, Damage h)
        {
            if (h.Points.Count == 0 || h.Points.Count > m.VertexCount / 2) return; byte* V = VertexData(m); uint* ix = IndexData(m); int T = m.IndexCount / 3, st = m.Stride; const int Near = 40;
            Func<uint, Vec> pos = v => { float* f = (float*)(V + (long)v * st + m.PosAt); return new Vec(f[0], f[1], f[2]); };
            var lo = new Vec(1e9f, 1e9f, 1e9f); var hi = new Vec(-1e9f, -1e9f, -1e9f); var own = new bool[T]; var edge = new float[T];
            for (int t = 0; t < T; t++)
            {
                if (h.Missing[t]) { own[t] = true; continue; }
                for (int k = 0; k < 3; k++)
                {
                    uint v = ix[3 * t + k]; if (h.Points.Contains((int)v)) { own[t] = true; continue; } var p = pos(v);
                    lo = new Vec(Math.Min(lo.X, p.X), Math.Min(lo.Y, p.Y), Math.Min(lo.Z, p.Z)); hi = new Vec(Math.Max(hi.X, p.X), Math.Max(hi.Y, p.Y), Math.Max(hi.Z, p.Z));
                }
                for (int k = 0; k < 3; k++) edge[t] = Math.Max(edge[t], (pos(ix[3 * t + k]) - pos(ix[3 * t + (k + 1) % 3])).Length);
            }
            if (lo.X > hi.X) return; float slack = (hi - lo).Length * 0.02f + 0.001f;
            for (int t = 0; t < T; t++)
            {
                if (!own[t] || h.Missing[t]) continue; bool wrong = false; int firm = 0; float fit = 0; Vec a = pos(ix[3 * t]), n = Vec.Cross(pos(ix[3 * t + 1]) - a, pos(ix[3 * t + 2]) - a); float l = n.Length;
                for (int k = 0; k < 3; k++)
                {
                    uint v = ix[3 * t + k]; var p = pos(v);
                    if (h.Points.Contains((int)v)) wrong |= p.X < lo.X - slack || p.Y < lo.Y - slack || p.Z < lo.Z - slack || p.X > hi.X + slack || p.Y > hi.Y + slack || p.Z > hi.Z + slack;
                    else if (m.NormalAt >= 0 && l > 1e-12f) { float* f = (float*)(V + (long)v * st + m.NormalAt); firm++; fit += Math.Abs(n.X * f[0] + n.Y * f[1] + n.Z * f[2]) / l; }
                }
                if (!wrong)
                {
                    float usual = 0; for (int q = Math.Max(0, t - Near); q < Math.Min(T, t + Near + 1); q++) if (!own[q]) usual = Math.Max(usual, edge[q]);
                    wrong = usual > 0 && edge[t] > usual * 2 && (firm == 0 || fit < firm * 0.6f);
                }
                if (wrong) h.Missing[t] = true;
            }
        }

        /// <summary>Leaves out the triangles that still have no place.</summary>
        void Finish(Mesh m)
        {
            var h = m.Harm; int kept = 0, total = m.IndexCount / 3; uint* ix = IndexData(m); Strays(m, h);
            for (int t = 0; t < total; t++)
            {
                if (h.Missing[t] || h.Open.Contains((int)ix[3 * t]) || h.Open.Contains((int)ix[3 * t + 1]) || h.Open.Contains((int)ix[3 * t + 2])) { h.TriLost++; continue; }
                for (int k = 0; k < 3; k++) ix[kept + k] = ix[3 * t + k]; kept += 3;
            }
            m.LostTriangles = h.TriLost; m.Guessed = h.Guessed; m.IndexCount = kept;
            if (kept == 0) { m.Intact = false; m.Problem = "too much is missing in the game file"; return; }
            m.Note = m.Gaps + (m.Gaps == 1 ? " gap rebuilt" : " gaps rebuilt") + (h.From != null ? " with the same shape in " + h.From : "") + (h.Listed ? ", triangles taken from an undamaged copy" : "") + (h.Copied > 0 ? ", " + h.Copied + " points copied from an equal part" : "") + (h.Fitted > 0 ? ", " + h.Fitted + " points fitted into the hole" : "") + (h.Guessed > 0 ? ", " + h.Guessed + " points estimated" : "") + (h.TriBack > 0 ? ", " + h.TriBack + " triangles restored" : "") + (h.TriLost > 0 ? ", " + h.TriLost + " triangles lost" : "");
        }

        // ---------------------------------------------------------------- equal parts
        /// <summary>
        /// Wheels, detail levels and the two sides of a car repeat the same points in the same order. The points
        /// around a gap are looked up elsewhere (same, or mirrored left-right); what lies between them there is missing here.
        /// </summary>
        void CopyPoints(Work w, Damage h, List<Mesh> all, bool shifted)
        {
            var m = w.M; var runs = new List<int[]>(); int st = m.Stride;
            foreach (int v in w.Open.OrderBy(x => x)) { if (runs.Count > 0 && runs[runs.Count - 1][1] == v) runs[runs.Count - 1][1]++; else runs.Add(new[] { v, v + 1 }); }
            foreach (var r in runs)
            {
                int n = r[1] - r[0], a = r[0], side = 5; var sig = new List<int>();
                for (int k = 1; k <= side; k++) if (a - k >= 0 && !w.Open.Contains(a - k)) sig.Add(-k);
                int before = sig.Count; for (int k = 0; k < side; k++) if (r[1] + k < w.N && !w.Open.Contains(r[1] + k)) sig.Add(n + k);
                if (before < 2 && a > 1 || sig.Count - before < 2 && r[1] < w.N - 1 || sig.Count < side) continue;
                int anchor = sig[before < sig.Count ? before : 0]; Vec p0 = w.Pos(a + anchor); var ps = sig.Select(k => w.Pos(a + k)).ToArray();
                if (ps.Max(q => (q - p0).Length) < 0.001f) continue;
                bool done = false; const float tol = 1e-4f;
                foreach (var s in all.OrderBy(q => q == m ? 0 : 1))
                {
                    if (done) break; if (s.Stride != st || s.Decl != m.Decl || !s.Intact) continue;
                    var gone = s.Harm == null ? null : s.Harm.Points; byte* sv = VertexData(s); int N = s.VertexCount;
                    for (int j = 0; j < N && !done; j++)
                    {
                        float* f = (float*)(sv + (long)j * st + m.PosAt); if (!(Math.Abs(f[1] - p0.Y) <= tol) || !(Math.Abs(f[2] - p0.Z) <= tol)) continue;
                        if (s == m && j == a + anchor) continue; int from = j - anchor; if (from < 0 || from + n > N) continue;
                        for (int flip = 0; flip < 2 && !done; flip++)
                        {
                            float sx = flip == 0 ? 1 : -1; if (!(Math.Abs(f[0] * sx - p0.X) <= tol)) continue; bool ok = true;
                            for (int k = 0; k < sig.Count && ok; k++)
                            {
                                int q = from + sig[k]; if (q < 0 || q >= N) { ok = false; break; }
                                float* g = (float*)(sv + (long)q * st + m.PosAt); ok = new Vec(g[0] * sx, g[1], g[2]).Near(ps[k], tol) && (gone == null || !gone.Contains(q));
                            }
                            for (int k = 0; k < n && ok; k++) ok = gone == null || !gone.Contains(from + k); if (!ok) continue;
                            for (int k = 0; k < n; k++)
                            {
                                byte* d = w.V + (long)(a + k) * st; NativeBuffer.Copy(sv + (long)(from + k) * st, d, st);
                                if (flip == 1) foreach (int u in m.Units) ((float*)(d + u))[0] *= -1;
                                float* p = (float*)(sv + (long)(from + k) * st + m.PosAt); SetPos(w, a + k, new Vec(p[0] * sx, p[1], p[2]));
                            }
                            MatchUv(w, a, n, sig, sv + (long)from * st);
                            for (int k = 0; k < n; k++) w.Open.Remove(a + k);
                            h.Copied += n; done = true;
                        }
                    }
                }
            }
        }

        static void SetPos(Work w, int v, Vec p) { foreach (int o in w.PosCopies) { float* f = (float*)(w.V + (long)v * w.St + o); f[0] = p.X; f[1] = p.Y; f[2] = p.Z; } }

        /// <summary>Equal parts often use another area of the picture: same distances, moved or mirrored.</summary>
        static void MatchUv(Work w, int a, int n, List<int> sig, byte* src)
        {
            var m = w.M; if (m.UvAt < 0 || m.UvHalf) return;
            for (int c = 0; c < 2; c++)
            {
                int cc = c; Func<int, float> S = k => ((float*)(src + (long)k * w.St + m.UvAt))[cc], D = k => ((float*)(w.V + (long)(a + k) * w.St + m.UvAt))[cc];
                foreach (float s in new[] { 1f, -1f })
                {
                    float off = D(sig[0]) - s * S(sig[0]); if (!sig.All(k => Math.Abs(D(k) - s * S(k) - off) < 0.002f)) continue;
                    for (int k = 0; k < n; k++) ((float*)(w.V + (long)(a + k) * w.St + m.UvAt))[c] = s * S(k) + off; break;
                }
            }
        }

        // ---------------------------------------------------------------- twins
        sealed class Twin { public Vec At; public Mesh From; public int V, X; public bool Flip; }
        static long Pair(int a, int b) { return (long)a << 32 | (uint)b; }

        /// <summary>
        /// The same triangle often exists a second time: on another wheel, the other side of the car or in another
        /// detail level. For every edge near the damage this notes the third corners it has elsewhere.
        /// </summary>
        void FindTwins(Work w, bool[] missing, List<Mesh> all)
        {
            var near = new HashSet<int>(); int T = w.M.IndexCount / 3; uint* ix = w.Ix; w.Twins = new Dictionary<long, List<Twin>>(Mix.It);
            for (int t = 0; t < T; t++)
            {
                bool hurt = !missing[t] && (w.Weld[ix[3 * t]] < 0 || w.Weld[ix[3 * t + 1]] < 0 || w.Weld[ix[3 * t + 2]] < 0); if (!missing[t] && !hurt) continue;
                for (int q = Math.Max(0, t - 150); q < Math.Min(T, t + 151); q += 1) { if (missing[q]) continue; for (int k = 0; k < 3; k++) { int v = w.Weld[ix[3 * q + k]]; if (v >= 0) near.Add(v); } }
                int go = t; while (go + 1 < T && missing[go + 1]) go++; t = Math.Max(t, go - 1);
            }
            if (missing.Contains(true)) for (int v = 0; v < w.N; v++) if (w.Weld[v] >= 0 && !w.Seen(v)) near.Add(w.Weld[v]);
            if (near.Count == 0) return; var sieve = new bool[1 << 16]; foreach (int v in near) sieve[Spot(w.At[v])] = true;
            foreach (var s in all)
            {
                if (!s.Intact || s.PosAt < 0) continue; var sh = s.Harm; byte* V = VertexData(s) + s.PosAt; uint* sx = IndexData(s); int N = s.VertexCount, S = s.IndexCount / 3;
                int[] same = null, flip = null;
                for (int v = 0; v < N; v++)
                {
                    float* f = (float*)(V + (long)v * s.Stride); var p = new Vec(f[0], f[1], f[2]); if (!sieve[Spot(p)]) continue; if (s == w.M ? w.Open.Contains(v) : sh != null && sh.Points.Contains(v)) continue;
                    int a = w.Find(p), b = w.Find(new Vec(-p.X, p.Y, p.Z)); if (a >= 0 && !near.Contains(a) && (w.Alt[a] < 0 || !near.Contains(w.Alt[a]))) a = -1; if (b >= 0 && !near.Contains(b) && (w.Alt[b] < 0 || !near.Contains(w.Alt[b]))) b = -1; if (a < 0 && b < 0) continue;
                    if (same == null) { same = new int[N]; flip = new int[N]; } same[v] = a + 1; flip[v] = b + 1;
                }
                if (same == null) continue;
                for (int t = 0; t < S; t++)
                {
                    uint a = sx[3 * t], b = sx[3 * t + 1], c = sx[3 * t + 2]; if (a >= N || b >= N || c >= N) continue;
                    int h1 = (same[a] > 0 ? 1 : 0) + (same[b] > 0 ? 1 : 0) + (same[c] > 0 ? 1 : 0), h2 = (flip[a] > 0 ? 1 : 0) + (flip[b] > 0 ? 1 : 0) + (flip[c] > 0 ? 1 : 0); if (h1 < 2 && h2 < 2) continue;
                    if (s == w.M ? missing[t] || w.Open.Contains((int)a) || w.Open.Contains((int)b) || w.Open.Contains((int)c) : sh != null && (sh.Points.Contains((int)a) || sh.Points.Contains((int)b) || sh.Points.Contains((int)c) || sh.Ranges.Any(r => r[0] < 3 * t + 3 && r[1] > 3 * t))) continue;
                    for (int k = 0; k < 3; k++)
                    {
                        int x = (int)(k == 0 ? a : k == 1 ? b : c), y = (int)(k == 0 ? b : k == 1 ? c : a), z = (int)(k == 0 ? c : k == 1 ? a : b);
                        if (same[x] > 0 && same[y] > 0 && s != w.M) Note(w, same[x] - 1, same[y] - 1, s, V, z, x, false);
                        if (flip[x] > 0 && flip[y] > 0) Note(w, flip[y] - 1, flip[x] - 1, s, V, z, y, true);
                    }
                }
            }
        }
        static int Spot(Vec p) { long a = (long)Math.Round(Math.Abs(p.X) * 2000.0 / 4), b = (long)Math.Round(p.Y * 2000.0 / 4), c = (long)Math.Round(p.Z * 2000.0 / 4); return (int)((a * 31 + b * 1009 + c * 7919) & 0xFFFF); }
        static void Note(Work w, int x, int y, Mesh s, byte* V, int z, int from, bool mirrored, bool back = false)
        {
            if (x == y) return; if (w.Alt[x] >= 0 && w.Alt[y] >= 0 && !back) Note(w, w.Alt[x], w.Alt[y], s, V, z, from, mirrored, true); float* f = (float*)(V + (long)z * s.Stride); var p = new Vec(mirrored ? -f[0] : f[0], f[1], f[2]); List<Twin> l; if (!w.Twins.TryGetValue(Pair(x, y), out l)) w.Twins[Pair(x, y)] = l = new List<Twin>();
            bool fits = s.Stride == w.M.Stride && s.Decl == w.M.Decl; foreach (var o in l) if (o.At.Near(p, 0.0002f)) { if (fits && o.From == null) { o.From = s; o.V = z; o.X = from; o.Flip = mirrored; } return; }
            if (l.Count < 12) l.Add(new Twin { At = p, From = fits ? s : null, V = z, X = from, Flip = mirrored });
        }

        /// <summary>Points that no joined place has yet: taken over from the twin, with its surface data.</summary>
        void TwinPoints(Work w, Damage h, List<int> part, bool onlyNew)
        {
            for (bool again = true; again && w.Open.Count > 0;)
            {
                again = false;
                foreach (int t in part)
                    for (int k = 0; k < 3; k++)
                    {
                        int v = (int)w.Ix[3 * t + k]; if (!w.Open.Contains(v)) continue; int i = (int)w.Ix[3 * t + (k + 1) % 3], j = (int)w.Ix[3 * t + (k + 2) % 3]; int x = w.Weld[i], y = w.Weld[j]; List<Twin> l;
                        if (x < 0 || y < 0 || !w.Twins.TryGetValue(Pair(x, y), out l)) continue; Twin one = null; int count = 0;
                        foreach (var o in l) { var c = Vec.Cross(w.At[x] - o.At, w.At[y] - o.At); float len = c.Length; if (len < 1e-12f || w.M.NormalAt >= 0 && w.Side * (Vec.Dot(c, w.Norm(i)) + Vec.Dot(c, w.Norm(j))) / len < 0.6f) continue; int q = w.Find(o.At, w.Norm(i)); if (q >= 0 && (w.Count(y, q) > 0 || w.Count(q, x) > 0)) continue; one = o; count++; }
                        if (count != 1) continue; var tris = part.Where(q => w.Ix[3 * q] == v || w.Ix[3 * q + 1] == v || w.Ix[3 * q + 2] == v).ToList(); int place = w.Find(one.At, w.Norm(i)); if (place >= 0 && onlyNew) continue;
                        if (place >= 0) Put(w, v, place, tris);
                        else
                        {
                            byte* d = w.V + (long)v * w.St; if (one.From != null) { NativeBuffer.Copy(VertexData(one.From) + (long)one.V * w.St, d, w.St); if (one.Flip) foreach (int u in w.M.Units) ((float*)(d + u))[0] *= -1; } else NativeBuffer.Copy(w.V + (long)i * w.St, d, w.St);
                            SetPos(w, v, one.At); w.Join(v); Settle(w, v, tris);
                        }
                        w.Open.Remove(v); h.Copied++; again = true;
                    }
            }
        }

        // ---------------------------------------------------------------- holes
        /// <summary>A missing point sits where the surface around it has open edges with the right neighbours.</summary>
        void FitPoints(Work w, Damage h, List<int> part)
        {
            var of = new Dictionary<int, List<int>>();
            foreach (int t in part) for (int k = 0; k < 3; k++) { int v = (int)w.Ix[3 * t + k]; if (!w.Open.Contains(v)) continue; List<int> l; if (!of.TryGetValue(v, out l)) of[v] = l = new List<int>(); l.Add(t); }
            var far = new Dictionary<int, float>(); var inner = new HashSet<long>(Mix.It); foreach (int t in part) for (int k = 0; k < 3; k++) inner.Add(Pair((int)w.Ix[3 * t + k], (int)w.Ix[3 * t + (k + 1) % 3]));
            while (w.Open.Count > 0)
            {
                int pick = -1, place = -1; float best = 0;
                foreach (var kv in of)
                {
                    int v = kv.Key; if (!w.Open.Contains(v)) continue; var votes = new Dictionary<int, float>(); var taken = new HashSet<int>(); int sides = 0;
                    foreach (int t in kv.Value)
                    {
                        int k = 0; while ((int)w.Ix[3 * t + k] != v) k++; int x = w.Weld[w.Ix[3 * t + (k + 1) % 3]], y = w.Weld[w.Ix[3 * t + (k + 2) % 3]]; HashSet<int> set;
                        bool in1 = inner.Contains(Pair((int)w.Ix[3 * t + (k + 1) % 3], v)), in2 = inner.Contains(Pair(v, (int)w.Ix[3 * t + (k + 2) % 3]));      // the diagonal of a quad is no outer edge
                        if (x >= 0) { taken.Add(x); if (!in1) sides++; if (!in1 && w.Out.TryGetValue(x, out set)) foreach (int p in set) if (w.IsOpen(x, p)) Vote(votes, p, 1); }
                        if (y >= 0) { taken.Add(y); if (!in2) sides++; if (!in2 && w.In.TryGetValue(y, out set)) foreach (int p in set) if (w.IsOpen(p, y)) Vote(votes, p, 1); }
                    }
                    // a twin may be split along the other diagonal, so it counts a little less than an open edge
                    foreach (int t in kv.Value)
                    {
                        int k = 0; while ((int)w.Ix[3 * t + k] != v) k++; int i = (int)w.Ix[3 * t + (k + 1) % 3], x = w.Weld[i], y = w.Weld[w.Ix[3 * t + (k + 2) % 3]]; List<Twin> tw; if (x < 0 || y < 0 || !w.Twins.TryGetValue(Pair(x, y), out tw)) continue;
                        foreach (var o in tw) { int q = w.Find(o.At, w.Norm(i)); if (q >= 0) Vote(votes, q, 0.9f); }
                    }
                    List<Vec> hint; if (h.Hints.TryGetValue(v, out hint)) foreach (var p in hint) { int q = w.Find(p); if (q >= 0) Vote(votes, q, 5); if (q >= 0 && w.Alt[q] >= 0) Vote(votes, w.Alt[q], 5); }
                    Vec stored; if (w.Back.TryGetValue(v, out stored)) foreach (int q in votes.Keys.ToList()) { if (Math.Abs(w.At[q].Z - stored.Z) > 5e-5f) votes[q] -= 1.5f; else votes[q] += Math.Abs(w.At[q].Y - stored.Y) < 5e-5f ? 2 : 1; }
                    if (votes.Count == 0) continue; float reach; if (!far.TryGetValue(v, out reach)) far[v] = reach = w.Reach(kv.Value[0]);
                    foreach (int q in votes.Keys.ToList())
                    {
                        if (votes[q] < 5 && taken.Any(o => (w.At[o] - w.At[q]).Length > reach)) { votes[q] = -1; continue; }
                        if (taken.Contains(q)) { votes[q] = -1; continue; }
                        // the triangles must face the same way as their neighbours
                        float turn = 0; int faces = 0;
                        foreach (int t in kv.Value)
                        {
                            int k = 0; while ((int)w.Ix[3 * t + k] != v) k++; int i = (int)w.Ix[3 * t + (k + 1) % 3], j = (int)w.Ix[3 * t + (k + 2) % 3]; if (w.Weld[i] < 0 || w.Weld[j] < 0) continue;
                            var c = Vec.Cross(w.At[w.Weld[i]] - w.At[q], w.At[w.Weld[j]] - w.At[q]); float l = c.Length; if (l < 1e-12f || w.M.NormalAt < 0) continue; turn += w.Side * Vec.Dot(c, w.Norm(i)) / l; faces++;
                        }
                        if (faces > 0) { turn /= faces; votes[q] += turn < 0.2f ? -2 : turn * 0.5f; }
                    }
                    var order = votes.OrderByDescending(q => q.Value).Take(2).ToList(); float top = order[0].Value, lead = top - (order.Count > 1 ? Math.Max(0, order[1].Value) : 0);
                    float sure = top >= 5 ? 20 + top : top < 1 ? 0 : top / Math.Max(1, sides) + Math.Min(lead, 2) + top * 0.2f;
                    if (top >= 1 && sure > best) { best = sure; pick = v; place = order[0].Key; }
                }
                if (pick < 0) break; Put(w, pick, place, of[pick]); w.Open.Remove(pick); h.Fitted++;
            }
        }
        /// <summary>
        /// Small faces (bevels) can lose all their corners at once. They leave a closed ring of open edges with as
        /// many corners as the face had, and nothing else in the neighbourhood looks like that.
        /// </summary>
        static void RingPoints(Work w, Damage h, List<int> part)
        {
            var lost = part.Where(t => w.Open.Contains((int)w.Ix[3 * t]) && w.Open.Contains((int)w.Ix[3 * t + 1]) && w.Open.Contains((int)w.Ix[3 * t + 2])).ToList(); if (lost.Count == 0) return;
            var rims = new Dictionary<int, List<int>>(); foreach (var e in w.Edges) { int a = (int)(e.Key >> 32), b = (int)e.Key; if (!w.IsOpen(a, b)) continue; List<int> l; if (!rims.TryGetValue(b, out l)) rims[b] = l = new List<int>(2); l.Add(a); }
            var done = new HashSet<int>(); uint* ix = w.Ix;
            foreach (int first in lost)
            {
                if (!done.Add(first)) continue; var group = new List<int> { first }; var pts = new HashSet<int> { (int)ix[3 * first], (int)ix[3 * first + 1], (int)ix[3 * first + 2] };
                for (bool more = true; more;) { more = false; foreach (int t in lost) if (!done.Contains(t) && (pts.Contains((int)ix[3 * t]) || pts.Contains((int)ix[3 * t + 1]) || pts.Contains((int)ix[3 * t + 2]))) { done.Add(t); group.Add(t); for (int k = 0; k < 3; k++) pts.Add((int)ix[3 * t + k]); more = true; } }
                if (part.Any(q => !group.Contains(q) && (pts.Contains((int)ix[3 * q]) || pts.Contains((int)ix[3 * q + 1]) || pts.Contains((int)ix[3 * q + 2])))) continue;     // joined to known points: not a hole of its own
                // the outline of the group, corner by corner
                var sides = new HashSet<long>(); foreach (int t in group) for (int k = 0; k < 3; k++) { int a = (int)ix[3 * t + k], b = (int)ix[3 * t + (k + 1) % 3]; if (!sides.Remove(Pair(b, a))) sides.Add(Pair(a, b)); }
                var next = new Dictionary<int, int>(); bool simple = true; foreach (long s in sides) { int a = (int)(s >> 32); if (next.ContainsKey(a)) simple = false; next[a] = (int)s; }
                if (!simple || next.Count != pts.Count || next.Count < 3 || next.Count > 8) continue; var ring = new List<int>(); int at = next.Keys.Min(); for (int k = 0; k < next.Count; k++) { ring.Add(at); if (!next.TryGetValue(at, out at)) break; } if (ring.Count != next.Count || at != ring[0] || ring.Distinct().Count() != ring.Count) continue;
                // where the list is working at the moment
                var mid = new Vec(); int cnt = 0; float scale = 0; int T = w.M.IndexCount / 3; for (int t = Math.Max(0, first - 14); t < Math.Min(T, first + 15); t++) { int a = w.Weld[ix[3 * t]], b = w.Weld[ix[3 * t + 1]]; if (a < 0 || b < 0) continue; mid += w.At[a]; scale += (w.At[a] - w.At[b]).Length; cnt++; }
                if (cnt == 0) continue; mid = new Vec(mid.X / cnt, mid.Y / cnt, mid.Z / cnt); scale = Math.Max(scale / cnt, 1e-4f);
                int n = ring.Count; float best = float.MinValue, second = float.MinValue; int[] place = null; var path = new int[n]; var seen = new HashSet<string>();
                Action<int> walk = null;
                Action close = () =>
                {
                    float s = 0; var c = new Vec(); foreach (int a in path) c += w.At[a]; c = new Vec(c.X / n, c.Y / n, c.Z / n); s -= (c - mid).Length / scale * 0.3f; var order = path.ToArray();
                    // best turn of the ring: half stored positions first, then a short diagonal
                    float turnBest = float.MinValue; int[] chosen = null;
                    for (int r = 0; r < n; r++)
                    {
                        var map = new Dictionary<int, int>(); for (int k = 0; k < n; k++) map[ring[k]] = order[(k + r) % n]; float v = 0; List<Vec> hint;
                        foreach (int q in ring) if (h.Hints.TryGetValue(q, out hint)) foreach (var o in hint) if (w.At[map[q]].Near(o, 0.0003f)) v += 6;
                        foreach (int t in group) { int a = map[(int)ix[3 * t]], b = map[(int)ix[3 * t + 1]], d = map[(int)ix[3 * t + 2]]; if (w.HasTwin(a, b, d) || w.HasTwin(b, d, a)) v += 3; v -= 0.1f * ((w.At[a] - w.At[b]).Length + (w.At[b] - w.At[d]).Length + (w.At[d] - w.At[a]).Length) / scale; }
                        if (v > turnBest) { turnBest = v; chosen = ring.Select(q => map[q]).ToArray(); }
                    }
                    s += turnBest; if (!seen.Add(string.Join(",", path.OrderBy(q => q)))) return; if (s > best) { second = best; best = s; place = chosen; } else if (s > second) second = s;
                };
                int depth = 0; float far = w.Reach(first); walk = a =>
                {   // the neighbours run the other way round, so the ring is followed against their direction
                    List<int> from; if (!rims.TryGetValue(a, out from)) return;
                    foreach (int b in from)
                    {
                        if (b < path[0] || !w.IsOpen(b, a)) continue; if (b == path[0] && depth == n) { close(); continue; } if (depth >= n || (w.At[b] - w.At[path[0]]).Length > far * (n - depth)) continue; bool again = false; for (int k = 0; k < depth; k++) if (path[k] == b) again = true; if (again) continue;
                        path[depth++] = b; walk(b); depth--;
                    }
                };
                foreach (int a in rims.Keys) { if ((w.At[a] - mid).Length > scale * 40) continue; path[0] = a; depth = 1; walk(a); }
                if (place == null) continue;
                for (int k = 0; k < n; k++) Put(w, ring[k], place[k], new List<int>(), group, ring, place); foreach (int t in group) w.Tri(ix[3 * t], ix[3 * t + 1], ix[3 * t + 2], true); foreach (int q in ring) w.Open.Remove(q); h.Fitted += n;
            }
        }

        static void Vote(Dictionary<int, float> d, int k, float v) { float o; d.TryGetValue(k, out o); d[k] = o + v; }

        /// <summary>Gives a point the place of a joined position, with the surface data of the best matching point there.</summary>
        static void Put(Work w, int v, int place, List<int> tris, List<int> group = null, List<int> ring = null, int[] places = null)
        {
            var face = new Vec(); int mate = -1;
            if (group != null) foreach (int t in group) { Vec a = w.At[places[ring.IndexOf((int)w.Ix[3 * t])]], b = w.At[places[ring.IndexOf((int)w.Ix[3 * t + 1])]], c = w.At[places[ring.IndexOf((int)w.Ix[3 * t + 2])]]; face += Vec.Cross(b - a, c - a); }
            foreach (int t in tris)
            {
                int k = 0; while ((int)w.Ix[3 * t + k] != v) k++; int i = (int)w.Ix[3 * t + (k + 1) % 3], j = (int)w.Ix[3 * t + (k + 2) % 3]; if (w.Weld[i] >= 0) mate = i; else if (w.Weld[j] >= 0) mate = j; if (w.Weld[i] < 0 || w.Weld[j] < 0) continue;
                face += Vec.Cross(w.At[w.Weld[i]] - w.At[place], w.At[w.Weld[j]] - w.At[place]);
            }
            float len = face.Length; if (w.Side < 0) face = new Vec(-face.X, -face.Y, -face.Z); int src = -1; float best = float.MinValue; Vec n = len > 1e-12f ? new Vec(face.X / len, face.Y / len, face.Z / len) : mate >= 0 ? w.Norm(mate) : new Vec();
            foreach (int c in w.Of[place])
            {
                float s = w.M.NormalAt < 0 ? 0 : Vec.Dot(w.Norm(c), n);
                if (mate >= 0 && w.M.UvAt >= 0) { float u0, v0, u1, v1; w.M.Uv(w.V + (long)c * w.St, out u0, out v0); w.M.Uv(w.V + (long)mate * w.St, out u1, out v1); s -= Math.Min(1.5f, (Math.Abs(u0 - u1) + Math.Abs(v0 - v1)) * 3); }
                if (s > best) { best = s; src = c; }
            }
            if (src < 0) src = mate; if (src >= 0) NativeBuffer.Copy(w.V + (long)src * w.St, w.V + (long)v * w.St, w.St); SetPos(w, v, w.At[place]);
            if (w.M.NormalAt >= 0 && len > 1e-12f && Vec.Dot(w.Norm(v), n) < 0.6f) foreach (int o in w.NormCopies) { float* f = (float*)(w.V + (long)v * w.St + o); f[0] = n.X; f[1] = n.Y; f[2] = n.Z; }
            w.Weld[v] = place; w.Of[place].Add(v); Settle(w, v, tris);
        }
        static void Settle(Work w, int v, List<int> tris)
        {
            foreach (int t in tris)
                for (int k = 0; k < 3; k++) { int i = (int)w.Ix[3 * t + k], j = (int)w.Ix[3 * t + (k + 1) % 3]; if ((i == v || j == v) && i != j) w.Edge(w.Weld[i], w.Weld[j]); }
        }

        /// <summary>Points at the rim of a surface: only a half stored position, or the shape of the neighbours, can tell.</summary>
        static void GuessPoints(Work w, Damage h, List<int> part)
        {
            var of = new Dictionary<int, List<int>>(); foreach (int t in part) for (int k = 0; k < 3; k++) { int v = (int)w.Ix[3 * t + k]; if (!w.Open.Contains(v)) continue; List<int> l; if (!of.TryGetValue(v, out l)) of[v] = l = new List<int>(); l.Add(t); }
            foreach (var kv in of)
            {
                int v = kv.Key; var tris = kv.Value; var near = new List<int>();
                foreach (int t in tris) for (int k = 0; k < 3; k++) { int i = (int)w.Ix[3 * t + k]; if (i != v && !w.Open.Contains(i)) near.Add(i); }
                if (near.Count == 0) continue; near = near.Distinct().ToList(); Vec at = new Vec(); bool found = false;
                List<Vec> hint; float reach = 0; foreach (int i in near) foreach (int j in near) reach = Math.Max(reach, (w.Pos(i) - w.Pos(j)).Length);
                if (h.Hints.TryGetValue(v, out hint)) foreach (var p in hint) if (near.All(i => (w.Pos(i) - p).Length < Math.Max(reach * 3, 0.02f))) { at = p; found = true; break; }
                if (!found)
                    foreach (int t in tris)
                    {   // the other triangle of the same quad gives a parallelogram
                        int k = 0; while ((int)w.Ix[3 * t + k] != v) k++; int i = (int)w.Ix[3 * t + (k + 1) % 3], j = (int)w.Ix[3 * t + (k + 2) % 3]; if (w.Open.Contains(i) || w.Open.Contains(j)) continue;
                        for (int q = Math.Max(0, t - 1); q <= t + 1 && q < w.M.IndexCount / 3 && !found; q++)
                        {
                            if (q == t) continue; int o = -1, hit = 0; for (int e = 0; e < 3; e++) { int x = (int)w.Ix[3 * q + e]; if (x == i || x == j) hit++; else o = x; }
                            if (hit == 2 && o >= 0 && o != v && !w.Open.Contains(o)) { at = w.Pos(i) + w.Pos(j) - w.Pos(o); found = true; }
                        }
                        if (found) break;
                    }
                if (!found && near.Count >= 4) { foreach (int i in near) at += w.Pos(i); at = new Vec(at.X / near.Count, at.Y / near.Count, at.Z / near.Count); found = true; }
                if (!found) continue; float limit = w.Reach(tris[0]); if (near.Any(i => (w.Pos(i) - at).Length > limit)) continue;
                NativeBuffer.Copy(w.V + (long)near[0] * w.St, w.V + (long)v * w.St, w.St); SetPos(w, v, at);
                w.Open.Remove(v); w.Join(v); Settle(w, v, tris); h.Guessed++;
            }
        }

        // ---------------------------------------------------------------- triangles
        /// <summary>
        /// The triangle list repeats patterns: the numbers around a gap, seen relative to each other, occur elsewhere.
        /// A pattern is only taken when its triangles lie in the surface and close the hole better than FillHoles does.
        /// </summary>
        void CopyTriangles(Work w, Damage h, bool[] missing, List<Mesh> all)
        {
            if (h.Ranges.Count == 0) return; int T = w.M.IndexCount / 3; uint* ix = w.Ix; const int C = 9; var used = new bool[w.N];
            for (int t = 0; t < T; t++) if (!missing[t]) for (int k = 0; k < 3; k++) used[ix[3 * t + k]] = true;
            for (int t0 = 0; t0 < T; t0++)
            {
                if (!missing[t0]) continue; int t1 = t0; while (t1 < T && missing[t1]) t1++; int n = 3 * (t1 - t0), a = 3 * t0;
                int start = w.Rims, bestRims = int.MaxValue; uint[] best = null; var own0 = Free(w, t0, t1, missing, used);
                bool clean = a >= C && a + n + C <= 3 * T && n < 1200; for (int k = 1; k <= C / 3 && clean; k++) clean = !missing[t0 - k] && !missing[t1 + k - 1];
                if (clean)
                {
                    long b0 = ix[a - 1]; var tried = new HashSet<string>(); int tests = 0;
                    foreach (var s in all.OrderBy(q => q == w.M ? 0 : 1))
                    {
                        if (!s.Intact || tests > 200) continue; var sh = s == w.M ? null : s.Harm; if (sh != null && sh.Ranges.Count > 0) continue;        // may be changing right now
                        uint* sx = s == w.M ? ix : IndexData(s); int S = s.IndexCount;
                        for (int e = C; e + n + C <= S && tests <= 200; e += 3)
                        {
                            if (s == w.M && e < a + n + C && e + n + C > a) continue; long c0 = sx[e - 1]; bool ok = true;
                            for (int k = 1; k <= C && ok; k++) ok = sx[e - k] - c0 == ix[a - k] - b0 && sx[e + n + k - 1] - c0 == ix[a + n + k - 1] - b0;
                            if (ok && s == w.M) for (int k = 0; k < n / 3 && ok; k++) ok = !missing[e / 3 + k]; if (!ok) continue;
                            var list = new uint[n]; for (int k = 0; k < n && ok; k++) { long v = sx[e + k] - c0 + b0; ok = v >= 0 && v < w.N; if (ok) list[k] = (uint)v; }
                            if (!ok || !tried.Add(string.Join(",", list))) continue; tests++; int rims = Test(w, list); if (rims != int.MaxValue) { var left = new HashSet<int>(own0); foreach (uint v in list) left.Remove((int)v); rims += 2 * left.Count; } if (rims < bestRims) { bestRims = rims; best = list; }
                        }
                    }
                }
                if (best != null)
                {
                    var fill = Fill(w, t0, t1, missing, used); int own = Test(w, fill.ToArray()); if (own != int.MaxValue) { foreach (uint v in fill) own0.Remove((int)v); own += 2 * own0.Count + (n - fill.Count); }
                    if (bestRims <= own && bestRims < start + n)
                    {
                        for (int k = 0; k < n; k++) { ix[a + k] = best[k]; used[best[k]] = true; } for (int k = 0; k < n; k += 3) w.Tri(best[k], best[k + 1], best[k + 2], true);
                        for (int t = t0; t < t1; t++) missing[t] = false; h.TriBack += n / 3;
                    }
                }
                t0 = t1;
            }
        }

        /// <summary>Surfaces that are seen from both sides list every triangle a second time, turned around, in the same order.</summary>
        static void BackSides(Work w, Damage h, bool[] missing)
        {
            if (h.Ranges.Count == 0) return; int T = w.M.IndexCount / 3; uint* ix = w.Ix; Dictionary<string, List<int>> where = null;
            Func<uint, uint, uint, string> key = (a, b, c) => a < b && a < c ? a + "," + b + "," + c : b < a && b < c ? b + "," + c + "," + a : c + "," + a + "," + b;
            for (int t0 = 0; t0 < T; t0++)
            {
                if (!missing[t0]) continue; int t1 = t0; while (t1 < T && missing[t1]) t1++; int n = t1 - t0; if (t0 < 3 || t1 + 3 > T) { t0 = t1; continue; }
                if (where == null) { where = new Dictionary<string, List<int>>(); for (int t = 0; t < T; t++) if (!missing[t]) { string k = key(ix[3 * t], ix[3 * t + 1], ix[3 * t + 2]); List<int> l; if (!where.TryGetValue(k, out l)) where[k] = l = new List<int>(1); l.Add(t); } }
                Func<int, List<int>> turned = t => { List<int> l; return where.TryGetValue(key(ix[3 * t], ix[3 * t + 2], ix[3 * t + 1]), out l) ? l : new List<int>(); };
                bool done = false;
                foreach (int j in turned(t0 - 1))
                    foreach (int d in new[] { 1, -1 })
                    {
                        if (done) break; bool ok = true; for (int k = 1; k <= 3 && ok; k++) ok = !missing[t0 - k] && turned(t0 - k).Contains(j - d * (k - 1)) && !missing[t1 + k - 1] && turned(t1 + k - 1).Contains(j + d * (n + k));
                        for (int k = 1; k <= n && ok; k++) { int q = j + d * k; ok = q >= 0 && q < T && !missing[q]; } if (!ok) continue;
                        for (int k = 1; k <= n; k++) { int q = j + d * k, o = t0 + k - 1; ix[3 * o] = ix[3 * q]; ix[3 * o + 1] = ix[3 * q + 2]; ix[3 * o + 2] = ix[3 * q + 1]; missing[o] = false; }
                        h.TriBack += n; done = true;
                    }
                t0 = t1;
            }
        }
        /// <summary>Open edges that remain with these triangles; a very large number when they do not lie in the surface.</summary>
        static int Test(Work w, uint[] list)
        {
            int bad = 0; for (int k = 0; k < list.Length; k += 3) { if (Facing(w, list[k], list[k + 1], list[k + 2]) < 0.2f) bad++; w.Tri(list[k], list[k + 1], list[k + 2], true); }
            int r = w.Rims; for (int k = list.Length - 3; k >= 0; k -= 3) w.Tri(list[k], list[k + 1], list[k + 2], false);
            return bad > list.Length / 30 ? int.MaxValue : r + 2 * bad;
        }
        /// <summary>1 when a triangle faces the way its points say, below 0 when it is turned around.</summary>
        static float Facing(Work w, uint a, uint b, uint c)
        {
            int x = w.Weld[a], y = w.Weld[b], z = w.Weld[c]; if (x < 0 || y < 0 || z < 0) return 1; if (x == y || y == z || x == z) return 0;
            var n = Vec.Cross(w.At[y] - w.At[x], w.At[z] - w.At[x]); float l = n.Length; if (l < 1e-12f) return 0; if (w.M.NormalAt < 0) return 1;
            return w.Side * (Vec.Dot(n, w.Norm((int)a)) + Vec.Dot(n, w.Norm((int)b)) + Vec.Dot(n, w.Norm((int)c))) / (3 * l);
        }

        /// <summary>Closes the holes that lost triangles leave, using only points that belong to the damaged area.</summary>
        static void FillHoles(Work w, Damage h, bool[] missing)
        {
            int T = w.M.IndexCount / 3; uint* ix = w.Ix; var used = new bool[w.N]; for (int t = 0; t < T; t++) if (!missing[t]) for (int k = 0; k < 3; k++) used[ix[3 * t + k]] = true;
            w.Forget(); Func<int, bool> bad = t => missing[t] || w.Open.Contains((int)ix[3 * t]) || w.Open.Contains((int)ix[3 * t + 1]) || w.Open.Contains((int)ix[3 * t + 2]);
            for (int t0 = 0; t0 < T; t0++)
            {
                if (!bad(t0)) continue; int t1 = t0; while (t1 < T && bad(t1)) t1++;
                var pool = new Stack<int>(); for (int k = 3 * t0; k < 3 * t1; k++) if (!missing[k / 3] && w.Open.Contains((int)ix[k]) && !pool.Contains((int)ix[k])) pool.Push((int)ix[k]);
                var made = new List<int>(); var list = Fill(w, t0, t1, missing, used); int t = t0;
                for (int k = 0; k < list.Count; k += 3, t++)
                {
                    if (pool.Count > 0 && w.M.NormalAt >= 0 && Facing(w, list[k], list[k + 1], list[k + 2]) < 0.85f)
                    {   // a bevel between two faces: its own points are lost, so they are made again with the right direction
                        Vec a = w.At[w.Weld[list[k]]], face = Vec.Cross(w.At[w.Weld[list[k + 1]]] - a, w.At[w.Weld[list[k + 2]]] - a); float l = face.Length * w.Side; face = new Vec(face.X / l, face.Y / l, face.Z / l);
                        for (int q = 0; q < 3; q++)
                        {
                            int old = (int)list[k + q], v = made.Where(o => w.Weld[o] == w.Weld[old] && Vec.Dot(w.Norm(o), face) > 0.9f).DefaultIfEmpty(-1).First();
                            if (v < 0 && pool.Count > 0 && Vec.Dot(w.Norm(old), face) < 0.85f)
                            {
                                v = pool.Pop(); NativeBuffer.Copy(w.V + (long)old * w.St, w.V + (long)v * w.St, w.St); foreach (int o in w.NormCopies) { float* f = (float*)(w.V + (long)v * w.St + o); f[0] = face.X; f[1] = face.Y; f[2] = face.Z; }
                                w.Open.Remove(v); w.Weld[v] = w.Weld[old]; w.Of[w.Weld[old]].Add(v); made.Add(v); h.Fitted++;
                            }
                            if (v >= 0) list[k + q] = (uint)v;
                        }
                    }
                    for (int q = 0; q < 3; q++) { ix[3 * t + q] = list[k + q]; used[list[k + q]] = true; }
                    w.Tri(list[k], list[k + 1], list[k + 2], true); missing[t] = false; h.TriBack++;
                }
                for (; t < t1; t++) missing[t] = true; t0 = t1;
            }
        }

        /// <summary>Unused points numbered between what the triangles before and after the gap use.</summary>
        static HashSet<int> Free(Work w, int t0, int t1, bool[] missing, bool[] used)
        {
            var free = new HashSet<int>(); int a0 = -1; uint* ix = w.Ix; for (int t = t0 - 1; t >= 0 && t > t0 - 400; t--) if (!missing[t]) for (int k = 0; k < 3; k++) a0 = Math.Max(a0, (int)ix[3 * t + k]);
            for (int v = Math.Max(0, a0 - 60); v < w.N && v < a0 + 3 * (t1 - t0) + 60; v++) if (!used[v] && !w.Open.Contains(v)) free.Add(v); return free;
        }

        /// <summary>
        /// Triangles for the places t0..t1 of the list. The game numbers points in the order of their first use, so
        /// points that no other triangle uses belong here, and neighbours in number are neighbours in the surface.
        /// </summary>
        static List<uint> Fill(Work w, int t0, int t1, bool[] missing, bool[] usedBefore)
        {
            var list = new List<uint>(); if (t1 - t0 > 300) return list;      // too much is gone to know the shape
            int T = w.M.IndexCount / 3; uint* ix = w.Ix; var area = new HashSet<int>(); int reach = t1 - t0 > 200 ? 400 : 150;
            for (int t = Math.Max(0, t0 - reach); t < Math.Min(T, t1 + reach); t++) if (!missing[t]) for (int k = 0; k < 3; k++) { int v = (int)ix[3 * t + k]; if (!w.Open.Contains(v)) area.Add(v); }
            if (area.Count == 0) return list; var free = Free(w, t0, t1, missing, usedBefore); area.UnionWith(free); var mid = new Vec(); int nm = 0; float wide = 0; for (int t = Math.Max(0, t0 - 15); t < Math.Min(T, t1 + 15); t++) { int x = missing[t] ? -1 : w.Weld[ix[3 * t]]; if (x >= 0) { mid += w.At[x]; nm++; } } if (nm > 0) mid = new Vec(mid.X / nm, mid.Y / nm, mid.Z / nm); float limit = w.Reach(t0) * 1.2f; wide = limit * 5;
            foreach (int q in w.SmallHoles()) if (w.At[q].Near(mid, wide)) foreach (int v in w.Of[q]) area.Add(v); var fresh0 = new HashSet<int>(free);
            var at = new Dictionary<int, List<int>>(); foreach (int v in area) { List<int> l; if (!at.TryGetValue(w.Weld[v], out l)) at[w.Weld[v]] = l = new List<int>(); l.Add(v); }
            float scale = 0; int ns = 0; for (int t = Math.Max(0, t0 - 40); t < Math.Min(T, t1 + 40); t++) if (!missing[t]) { int x = w.Weld[ix[3 * t]], y = w.Weld[ix[3 * t + 1]]; if (x >= 0 && y >= 0) { scale += (w.At[x] - w.At[y]).Length; ns++; } } scale = ns > 0 ? Math.Max(scale / ns, 1e-5f) : 1;
            var cache = new Dictionary<long, uint[]>(Mix.It); var rim = new HashSet<long>(Mix.It);
            foreach (int a in at.Keys) { HashSet<int> to; if (w.Out.TryGetValue(a, out to)) foreach (int b in to) if (at.ContainsKey(b) && w.IsOpen(a, b)) rim.Add((long)a << 32 | (uint)b); }
            for (int n = t0; n < t1; n++)
            {
                float best = 0; uint[] pick = null; Func<uint, uint, uint, float, float> rate = (a, b, c, bonus) =>
                {
                    int x = w.Weld[a], y = w.Weld[b], z = w.Weld[c]; if (x < 0 || y < 0 || z < 0 || x == y || y == z || x == z) return 0; float f = Facing(w, a, b, c); if (f < 0.05f) return 0;
                    int m1 = w.IsOpen(y, x) ? 1 : w.Count(x, y) > 0 ? -2 : 0, m2 = w.IsOpen(z, y) ? 1 : w.Count(y, z) > 0 ? -2 : 0, m3 = w.IsOpen(x, z) ? 1 : w.Count(z, x) > 0 ? -2 : 0, hit = m1 + m2 + m3;
                    int fresh = (free.Contains((int)a) ? 1 : 0) + (free.Contains((int)b) ? 1 : 0) + (free.Contains((int)c) ? 1 : 0); float longest = Math.Max((w.At[x] - w.At[y]).Length, Math.Max((w.At[y] - w.At[z]).Length, (w.At[z] - w.At[x]).Length)) / scale;
                    if (hit < 2 && (fresh == 0 || f < 0.5f) || hit < 0) return 0; if (fresh == 0 && hit == 2 && bonus < 2) bonus -= 1.2f; return f * 1.5f + hit * 1.2f + fresh * 0.35f + bonus - Math.Min(1.5f, longest * 0.12f);
                };
                // three or four points that follow each other in number, the usual start of a new quad
                foreach (int v in free)
                {
                    uint a = (uint)v; if (v + 2 >= w.N) continue; if (w.Weld[v + 1] < 0 || w.Weld[v + 2] < 0) continue;
                    float s = free.Contains(v + 1) && free.Contains(v + 2) ? rate(a, a + 1, a + 2, 1f) : 0; if (s > best) { best = s; pick = new[] { a, a + 1, a + 2 }; }
                    if (v >= 2 && w.Weld[v - 1] >= 0 && w.Weld[v - 2] >= 0) { s = rate(a - 1, a - 2, a, 1f); if (s > best) { best = s; pick = new[] { a - 1, a - 2, a }; } }
                }
                foreach (long e in rim)
                {   // edge a-b is open: a triangle b-a-c is missing
                    int a = (int)(e >> 32), b = (int)e; if (!w.IsOpen(a, b) || !at.ContainsKey(a) || !at.ContainsKey(b)) continue; var third = new HashSet<int>(); HashSet<int> nb;
                    if (w.Out.TryGetValue(b, out nb)) foreach (int c in nb) if (c != a && at.ContainsKey(c) && w.IsOpen(b, c)) third.Add(c);
                    if (w.In.TryGetValue(a, out nb)) foreach (int c in nb) if (c != b && at.ContainsKey(c) && w.IsOpen(c, a)) third.Add(c);
                    foreach (int v in free) if (w.At[w.Weld[v]].Near(w.At[a], scale * 6)) third.Add(w.Weld[v]);
                    List<Twin> tw; if (w.Twins.TryGetValue(Pair(b, a), out tw)) foreach (var o in tw) { int c = w.Find(o.At); if (c >= 0 && at.ContainsKey(c)) third.Add(c); if (c >= 0 && w.Alt[c] >= 0 && at.ContainsKey(w.Alt[c])) third.Add(w.Alt[c]); }
                    foreach (int c in third)
                    {
                        if (c == a || c == b || c < 0 || (w.At[c] - w.At[a]).Length > limit || (w.At[c] - w.At[b]).Length > limit) continue; long key = ((long)a * 73856093 ^ (long)b * 19349663 ^ (long)c * 83492791) * 31 + a; uint[] ids;
                        if (!cache.TryGetValue(key, out ids)) cache[key] = ids = Choose(w, at[b], at[a], at[c], free); if (ids == null) continue;
                        float s = rate(ids[0], ids[1], ids[2], Close(ids) + (w.HasTwin(b, a, c) ? 2 : 0)); if (s > best) { best = s; pick = ids; }
                    }
                }
                if (pick == null || best < 0.8f) break; foreach (uint v in pick) if (free.Remove((int)v)) cache.Clear(); list.AddRange(pick); w.Tri(pick[0], pick[1], pick[2], true);
                for (int k = 0; k < 3; k++) { int x = w.Weld[pick[k]], y = w.Weld[pick[(k + 1) % 3]]; rim.Add((long)x << 32 | (uint)y); if (!w.IsOpen(y, x)) rim.Remove((long)y << 32 | (uint)x); }
            }
            // a guess that still has an open side leads into a real opening of the surface: take it back
            for (bool again = true; again;)
            {
                again = false;
                for (int k = list.Count - 3; k >= 0; k -= 3)
                {
                    uint a = list[k], b = list[k + 1], c = list[k + 2]; int x = w.Weld[a], y = w.Weld[b], z = w.Weld[c]; if (!w.IsOpen(x, y) && !w.IsOpen(y, z) && !w.IsOpen(z, x)) continue;
                    if (fresh0.Contains((int)a) || fresh0.Contains((int)b) || fresh0.Contains((int)c) || w.HasTwin(x, y, z)) continue; w.Tri(a, b, c, false); list.RemoveRange(k, 3); again = true;
                }
            }
            for (int k = list.Count - 3; k >= 0; k -= 3) w.Tri(list[k], list[k + 1], list[k + 2], false); return list;
        }
        static float Close(uint[] i) { int c = 0; for (int k = 0; k < 3; k++) if (Math.Abs((long)i[k] - i[(k + 1) % 3]) <= 3) c++; return c == 3 ? 0.6f : c * 0.2f; }

        /// <summary>Several points can share a place; takes those whose surface data fits together.</summary>
        static uint[] Choose(Work w, List<int> A, List<int> B, List<int> C, HashSet<int> free)
        {
            uint[] r = null; float best = float.MinValue;
            foreach (int a in A.Take(8)) foreach (int b in B.Take(8)) foreach (int c in C.Take(8))
                    {
                        float f = Facing(w, (uint)a, (uint)b, (uint)c); if (f < 0.05f) continue; float s = f * 2 + ((free.Contains(a) ? 1 : 0) + (free.Contains(b) ? 1 : 0) + (free.Contains(c) ? 1 : 0)) * 0.25f + Close(new[] { (uint)a, (uint)b, (uint)c });
                        if (w.M.UvAt >= 0) { float u0, v0, u1, v1, u2, v2; w.M.Uv(w.V + (long)a * w.St, out u0, out v0); w.M.Uv(w.V + (long)b * w.St, out u1, out v1); w.M.Uv(w.V + (long)c * w.St, out u2, out v2); s -= Math.Min(1.5f, 2 * (Math.Abs(u0 - u1) + Math.Abs(v0 - v1) + Math.Abs(u1 - u2) + Math.Abs(v1 - v2))); }
                        if (s > best) { best = s; r = new[] { (uint)a, (uint)b, (uint)c }; }
                    }
            return r;
        }
    }
}