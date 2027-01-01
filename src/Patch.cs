// Holes closed with the same piece of surface from another place: the other half of a seat, the other mirror, another detail level,
// a sister car. The pieces need not belong to equal parts. Which part fits where is looked up in patches.txt; the piece itself always
// comes from the files of the game.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace R3E
{
    /// <summary>A surface as points and sound triangles, points at one place joined.</summary>
    sealed class Cloth
    {
        public Vec[] P, D; public float[] Uv;       // per stored point: place, direction (may be null), picture place (may be null)
        public int[] Tri;                            // sound triangles, three stored points each
        public int[] Id; public Vec[] At;            // joined place of every stored point (-1: not used)
        public int Count { get { return Tri.Length / 3; } } public float[] Ball; public int Lost = int.MaxValue; public Vec[] Loose = new Vec[0];      // stored size, how many points are gone, points that are there but whose triangles are gone

        sealed class Net
        {
            readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>(Mix.It); readonly float size; public readonly List<Vec> At = new List<Vec>();
            public Net(float s) { size = s; }
            static long Key(long x, long y, long z) { return (x & 0x1FFFFF) << 42 | (y & 0x1FFFFF) << 21 | z & 0x1FFFFF; }
            public int Find(Vec p, float tol)
            {
                long x0 = (long)Math.Floor((p.X - tol) / size), x1 = (long)Math.Floor((p.X + tol) / size), y0 = (long)Math.Floor((p.Y - tol) / size), y1 = (long)Math.Floor((p.Y + tol) / size), z0 = (long)Math.Floor((p.Z - tol) / size), z1 = (long)Math.Floor((p.Z + tol) / size); int best = -1; float off = tol;
                for (long a = x0; a <= x1; a++) for (long b = y0; b <= y1; b++) for (long c = z0; c <= z1; c++) { List<int> l; if (!cells.TryGetValue(Key(a, b, c), out l)) continue; foreach (int i in l) { float d = (At[i] - p).Length; if (d <= off) { off = d; best = i; } } }
                return best;
            }
            public int Add(Vec p, float tol) { int i = Find(p, tol); if (i >= 0) return i; At.Add(p); long k = Key((long)Math.Floor(p.X / size), (long)Math.Floor(p.Y / size), (long)Math.Floor(p.Z / size)); List<int> l; if (!cells.TryGetValue(k, out l)) cells[k] = l = new List<int>(2); l.Add(At.Count - 1); return At.Count - 1; }
        }
        Net net, free;
        public const float Join = 1e-4f;
        public void Weld()
        {
            net = new Net(0.002f); Id = new int[P.Length]; for (int i = 0; i < Id.Length; i++) Id[i] = -1;
            foreach (int v in Tri) if (Id[v] < 0) Id[v] = net.Add(P[v], Join); At = net.At.ToArray();
        }
        public int Find(Vec p, float tol) { return net.Find(p, tol); }
        public bool Has(Vec p, float tol) { if (free == null) { free = new Net(0.002f); foreach (var v in Loose) free.Add(v, Join); } return free.Find(p, tol) >= 0; }
        public static long Edge(int a, int b) { return (long)a << 32 | (uint)b; }
    }

    /// <summary>How a point of the other surface comes to its place here.</summary>
    static class Shift
    {
        public static Vec Move(double[] M, Vec p) { return new Vec((float)(M[0] * p.X + M[1] * p.Y + M[2] * p.Z + M[3]), (float)(M[4] * p.X + M[5] * p.Y + M[6] * p.Z + M[7]), (float)(M[8] * p.X + M[9] * p.Y + M[10] * p.Z + M[11])); }
        public static Vec Turn(double[] M, Vec p) { return new Vec((float)(M[0] * p.X + M[1] * p.Y + M[2] * p.Z), (float)(M[4] * p.X + M[5] * p.Y + M[6] * p.Z), (float)(M[8] * p.X + M[9] * p.Y + M[10] * p.Z)); }
        public static bool Flips(double[] M) { return M[0] * (M[5] * M[10] - M[6] * M[9]) - M[1] * (M[4] * M[10] - M[6] * M[8]) + M[2] * (M[4] * M[9] - M[5] * M[8]) < 0; }
    }

    /// <summary>Sews pieces of other surfaces into the holes of one surface.</summary>
    sealed class Sewing
    {
        public readonly Cloth Me; public int Budget;                       // how many triangles are missing
        public readonly List<Vec> At; readonly HashSet<long> edges = new HashSet<long>(Mix.It); readonly Dictionary<long, int> places = new Dictionary<long, int>(Mix.It); readonly HashSet<string> have = new HashSet<string>();
        public sealed class Piece { public Cloth From; public double[] M; public List<int> Tris = new List<int>(); public int Shared; public bool Flip; }
        public readonly List<Piece> Pieces = new List<Piece>(); public readonly List<int> Sewn = new List<int>();      // joined places, three per new triangle
        // round tubes fit at many angles: a turned piece has to stay within the space the part takes up, left and right alike
        Vec lo, hi; bool boxed;
        void Box() { if (boxed) return; boxed = true; float x = 0, y0 = 1e9f, y1 = -1e9f, z0 = 1e9f, z1 = -1e9f; foreach (var v in Me.At) { x = Math.Max(x, Math.Abs(v.X)); y0 = Math.Min(y0, v.Y); y1 = Math.Max(y1, v.Y); z0 = Math.Min(z0, v.Z); z1 = Math.Max(z1, v.Z); } foreach (var v in Me.Loose) { x = Math.Max(x, Math.Abs(v.X)); y0 = Math.Min(y0, v.Y); y1 = Math.Max(y1, v.Y); z0 = Math.Min(z0, v.Z); z1 = Math.Max(z1, v.Z); } float more = 0.01f + 0.15f * Math.Max(2 * x, Math.Max(y1 - y0, z1 - z0)); lo = new Vec(-x - more, y0 - more, z0 - more); hi = new Vec(x + more, y1 + more, z1 + more); }
        bool Beyond(Vec p) { return p.X < lo.X || p.Y < lo.Y || p.Z < lo.Z || p.X > hi.X || p.Y > hi.Y || p.Z > hi.Z; }
        static bool Turned(double[] M) { return Math.Abs(Math.Abs(M[0]) - 1) > 1e-3 || Math.Abs(M[5] - 1) > 1e-3 || Math.Abs(M[10] - 1) > 1e-3; }

        int room; public Sewing(Cloth me, int budget)
        {
            Me = me; Budget = budget; room = me.Lost == int.MaxValue ? int.MaxValue : me.Lost + 2; if (me.Id == null) me.Weld(); At = me.At.ToList();
            for (int t = 0; t < me.Tri.Length; t += 3) Enter(me.Id[me.Tri[t]], me.Id[me.Tri[t + 1]], me.Id[me.Tri[t + 2]]);
        }
        static string Name(int a, int b, int c) { int k; if (b < a && b < c) { k = a; a = b; b = c; c = k; } else if (c < a && c < b) { k = c; c = b; b = a; a = k; } return a + "," + b + "," + c; }
        void Enter(int a, int b, int c) { edges.Add(Cloth.Edge(a, b)); edges.Add(Cloth.Edge(b, c)); edges.Add(Cloth.Edge(c, a)); have.Add(Name(a, b, c)); }
        public bool Used(int a, int b) { return edges.Contains(Cloth.Edge(a, b)); } public void Take(int a, int b, int c) { Enter(a, b, c); }
        /// <summary>True when one triangle ends at this edge and no other goes on.</summary>
        public bool Open(int a, int b) { return edges.Contains(Cloth.Edge(a, b)) && !edges.Contains(Cloth.Edge(b, a)); }
        public bool AnyOpen(int a, IEnumerable<int> next) { return next.Any(b => Open(a, b) || Open(b, a)); }

        /// <summary>Tries the surface o moved by M. Pieces grow from the open edges of the hole; one that does not end by itself is not taken.</summary>
        public int Try(Cloth o, double[] M, float tol, bool take, Func<int, bool> start)
        {
            if (o.Id == null) o.Weld(); bool flip = Shift.Flips(M), turned = Turned(M); if (turned) Box(); int n = o.At.Length; var to = new int[n]; for (int i = 0; i < n; i++) { to[i] = Me.Find(Shift.Move(M, o.At[i]), tol); }
            // places sewn in before
            var later = new Dictionary<int, int>(); if (At.Count > Me.At.Length) { var g = new Dictionary<long, List<int>>(Mix.It); Func<Vec, int, int, int, long> key = (p, x, y, z) => ((long)Math.Floor(p.X / 0.002f) + x & 0x1FFFFF) << 42 | ((long)Math.Floor(p.Y / 0.002f) + y & 0x1FFFFF) << 21 | (long)Math.Floor(p.Z / 0.002f) + z & 0x1FFFFF; for (int i = Me.At.Length; i < At.Count; i++) { long k = key(At[i], 0, 0, 0); List<int> l; if (!g.TryGetValue(k, out l)) g[k] = l = new List<int>(); l.Add(i); }
                for (int i = 0; i < n; i++) { if (to[i] >= 0) continue; var p = Shift.Move(M, o.At[i]); float off = tol; for (int x = -1; x < 2; x++) for (int y = -1; y < 2; y++) for (int z = -1; z < 2; z++) { List<int> l; if (g.TryGetValue(key(p, x, y, z), out l)) foreach (int q in l) { float d = (At[q] - p).Length; if (d <= off) { off = d; to[i] = q; } } } } }
            var by = new Dictionary<long, int>(Mix.It); int T = o.Tri.Length / 3; Func<int, int, int> at = (t, k) => o.Id[o.Tri[3 * t + (flip ? (3 - k) % 3 : k)]];
            for (int t = 0; t < T; t++) for (int k = 0; k < 3; k++) by[Cloth.Edge(at(t, k), at(t, (k + 1) % 3))] = t;
            Func<int, bool> known = t => { int a = to[at(t, 0)], b = to[at(t, 1)], c = to[at(t, 2)]; return a >= 0 && b >= 0 && c >= 0 && have.Contains(Name(a, b, c)); };
            Func<int, bool> blocked = t => { for (int k = 0; k < 3; k++) { int a = to[at(t, k)], b = to[at(t, (k + 1) % 3)]; if (a == b && a >= 0) return true; if (a >= 0 && b >= 0 && edges.Contains(Cloth.Edge(a, b))) return true; } return false; };
            var seen = new HashSet<int>(); int got = 0;
            for (int s = 0; s < T; s++)
            {
                if (seen.Contains(s)) continue; bool begin = false; for (int k = 0; k < 3 && !begin; k++) { int a = to[at(s, k)], b = to[at(s, (k + 1) % 3)]; begin = a >= 0 && b >= 0 && Open(b, a) && (start == null || start(a) && start(b)); } if (!begin || known(s) || blocked(s)) continue;
                var piece = new List<int> { s }; seen.Add(s); int shared = 0, clash = 0;
                for (int g = 0; g < piece.Count && piece.Count <= Budget + 2; g++)
                {
                    int t = piece[g]; for (int k = 0; k < 3; k++)
                    {
                        int x = at(t, k), y = at(t, (k + 1) % 3), a = to[x], b = to[y]; if (a >= 0 && b >= 0 && edges.Contains(Cloth.Edge(b, a))) { shared++; continue; }
                        int q; if (!by.TryGetValue(Cloth.Edge(y, x), out q) || seen.Contains(q)) continue; if (known(q)) continue; if (blocked(q)) { clash++; continue; } seen.Add(q); piece.Add(q);
                    }
                }
                if (piece.Count > Budget + 1 || clash > shared / 3 || shared < 2 && piece.Count > 1 || shared < 2) continue;
                // what the file itself says about it: the size of the part, how many points are gone, and points still there without triangles
                var newAt = new HashSet<int>(); int hit = 0, made = 0; bool wide = false; foreach (int t in piece) for (int k = 0; k < 3; k++) { int x = at(t, k); if (to[x] >= 0 || !newAt.Add(x)) continue; var p = Shift.Move(M, o.At[x]); if (Me.Ball != null && (p - new Vec(Me.Ball[0], Me.Ball[1], Me.Ball[2])).Length > Me.Ball[3] * 1.01f + 0.002f) wide = true; if (turned && Beyond(p)) wide = true; if (Me.Has(p, tol)) hit++; else made++; }
                if (wide || made > room || (double)(shared + hit) * (shared + hit) < piece.Count * 0.7) continue;
                got += piece.Count; if (!take) continue; if (room != int.MaxValue) room -= made; Budget -= piece.Count; var p2 = new Piece { From = o, M = M, Tris = piece, Shared = shared, Flip = flip }; Pieces.Add(p2);
                foreach (int t in piece) { var w = new int[3]; for (int k = 0; k < 3; k++) { int x = at(t, k); if (to[x] < 0) { to[x] = At.Count; At.Add(Shift.Move(M, o.At[x])); } w[k] = to[x]; Sewn.Add(w[k]); } Enter(w[0], w[1], w[2]); }
            }
            return got;
        }
    }

    public unsafe sealed partial class Archive
    {
        sealed class PatchLine { public string File; public long At; public int Rate; public double[] M; }
        static Dictionary<string, List<PatchLine>> patchList;
        static Dictionary<string, List<PatchLine>> PatchList()
        {
            lock (donorGate)
            {
                if (patchList != null) return patchList; patchList = new Dictionary<string, List<PatchLine>>(StringComparer.OrdinalIgnoreCase); string file = Environment.GetEnvironmentVariable("R3E_PATCHES");
                using (var s = file != null ? (file == "none" ? null : File.OpenRead(file)) : typeof(Archive).Assembly.GetManifestResourceStream("patches.txt")) if (s != null) using (var r = new StreamReader(s)) for (string l = r.ReadLine(); l != null; l = r.ReadLine())
                            {
                                var c = l.Split('\t'); if (c.Length < 6) continue; string k = c[0] + "|" + c[1]; List<PatchLine> q; if (!patchList.TryGetValue(k, out q)) patchList[k] = q = new List<PatchLine>();
                                q.Add(new PatchLine { File = c[2], At = long.Parse(c[3]), Rate = int.Parse(c[4]), M = c[5].Split(' ').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray() });
                            }
                return patchList;
            }
        }

        /// <summary>The triangles of a part that stand for sure as the game stores them.</summary>
        internal Cloth Firm(Mesh m)
        {
            int N = m.VertexCount, T = m.IndexCount / 3, st = m.Stride; byte* V = VertexData(m); uint* ix = IndexData(m); var c = new Cloth { P = new Vec[N], D = m.NormalAt >= 0 ? new Vec[N] : null, Uv = m.UvAt >= 0 ? new float[2 * N] : null }; var bad = new bool[N];
            if (m.Harm != null) foreach (int v in Doubtful(m)) bad[v] = true; if (m.Shaky != null) foreach (int v in m.Shaky) if (v >= 0 && v < N) bad[v] = true; var gone = new bool[T + 1]; if (m.Harm != null) foreach (var r in m.Harm.Ranges) for (int t = r[0] / 3; t <= (r[1] - 1) / 3 && t < T; t++) gone[t] = true;
            for (int i = 0; i < N; i++) { float* f = (float*)(V + (long)i * st + m.PosAt); c.P[i] = new Vec(f[0], f[1], f[2]); if (!(Math.Abs(f[0]) + Math.Abs(f[1]) + Math.Abs(f[2]) < 1e5f)) bad[i] = true; if (c.D != null) { f = (float*)(V + (long)i * st + m.NormalAt); c.D[i] = new Vec(f[0], f[1], f[2]); } if (c.Uv != null) m.Uv(V + (long)i * st, out c.Uv[2 * i], out c.Uv[2 * i + 1]); }
            var l = new List<int>(3 * T); for (int t = 0; t < T; t++)
            {
                uint a = ix[3 * t], b = ix[3 * t + 1], d = ix[3 * t + 2]; if (gone[t] || a >= N || b >= N || d >= N || bad[a] || bad[b] || bad[d] || a == b || b == d || a == d) continue; if (m.Gaps > 0 && m.Listed != null && !m.Listed.Contains(Triple(a, b, d))) continue;
                var n = Vec.Cross(c.P[b] - c.P[a], c.P[d] - c.P[a]); float s = n.Length; if (!(s > 1e-13f)) continue; if (c.D != null && m.Gaps > 0) { float e = 0; foreach (uint q in new[] { a, b, d }) { float z = c.D[q].Length; e += z > 1e-6f ? Math.Abs(Vec.Dot(n, c.D[q])) / (s * z) : 0; } if (e < 1.5f) continue; } l.Add((int)a); l.Add((int)b); l.Add((int)d);
            }
            c.Tri = l.ToArray(); c.Ball = m.Sphere; if (m.Gaps > 0) { var lost = new HashSet<int>(); if (m.LostSet != null) lost.UnionWith(m.LostSet); if (m.Shaky != null) lost.UnionWith(m.Shaky); c.Lost = lost.Count; var on = new HashSet<int>(c.Tri); var free = new List<Vec>(); for (int i = 0; i < N; i++) if (!bad[i] && !lost.Contains(i) && !on.Contains(i) && (c.P[i].X != 0 || c.P[i].Y != 0 || c.P[i].Z != 0)) free.Add(c.P[i]); c.Loose = free.ToArray(); } return c;
        }
        /// <summary>Points of a part that lie beside something lost.</summary>
        HashSet<int> Beside(Mesh m, Cloth c) { var r = new HashSet<int>(); if (m.Rim != null) foreach (int v in m.Rim) if (v < c.Id.Length && c.Id[v] >= 0) r.Add(c.Id[v]); return r; }
        internal bool CanSew(Mesh m) { return m != null && m.Intact && !m.Helper && !m.Exact && m.Gaps > 0 && m.NormalAt >= 0 && m.PosAt >= 0 && m.BoneAt < 0 && m.IndexCount >= 36 && !Bare(m).Contains("shadow"); }

        static readonly Dictionary<string, Cloth> clothData = new Dictionary<string, Cloth>(StringComparer.OrdinalIgnoreCase); static readonly List<string> clothAge = new List<string>();
        internal static Action<Archive> PatchHook;

        void Patches()
        {
            if (PatchHook != null) PatchHook(this); if (NoDonors || rawOpen || oldWay) return; string full = System.IO.Path.GetFullPath(Path); int cut = full.ToLowerInvariant().LastIndexOf("\\car_models\\", StringComparison.Ordinal); if (cut < 0) return; string root = full.Substring(0, cut + 12), here = full.Substring(cut + 12); var list = PatchList();
            var jobs = new List<KeyValuePair<Mesh, List<PatchLine>>>(); foreach (var m in Meshes) { List<PatchLine> l; if (CanSew(m) && list.TryGetValue(here + "|" + m.VertexOffset, out l)) jobs.Add(new KeyValuePair<Mesh, List<PatchLine>>(m, l)); } if (Environment.GetEnvironmentVariable("NORUIN") == null) foreach (var m in Meshes) if (CanSew(m)) try { Ruin(m); } catch (InvalidOperationException) { } if (jobs.Count == 0) return;
            var got = new Dictionary<string, Cloth>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in jobs.SelectMany(j => j.Value).GroupBy(l => l.File, StringComparer.OrdinalIgnoreCase))
            {
                var want = g.Select(l => l.At).Distinct().ToList(); lock (donorGate) foreach (long at in want.ToList()) { Cloth c; if (clothData.TryGetValue(g.Key + "|" + at, out c)) { got[g.Key + "|" + at] = c; want.Remove(at); } } if (want.Count == 0) continue; string path = System.IO.Path.Combine(root, g.Key); if (!File.Exists(path)) continue;
                bool was = rawOpen; rawOpen = true; try { using (var x = OpenShapes(path, want, g.First().Rate)) foreach (var m in x.Meshes) { if (!m.Intact) continue; var c = x.Firm(m); string k = g.Key + "|" + m.VertexOffset; got[k] = c; lock (donorGate) { clothData[k] = c; clothAge.Add(k); while (clothAge.Count > 80) { clothData.Remove(clothAge[0]); clothAge.RemoveAt(0); } } } } catch (Exception) { } finally { rawOpen = was; }
            }
            foreach (var j in jobs) try
                {
                    int v, c; Stored(j.Key, out v, out c); var me = Firm(j.Key); var sew = new Sewing(me, c / 3 - me.Count);
                    foreach (var l in j.Value) { Cloth o; if (!got.TryGetValue(l.File + "|" + l.At, out o)) continue; lock (o) sew.Try(o, l.M, SewTol, true, null); }
                    if (sew.Sewn.Count > 0) UseSewn(j.Key, me, sew, c / 3);
                }
                catch (InvalidOperationException) { }
        }
        /// <summary>Parts that lost most of their points: long guessed triangles on estimated points stand out like blades, a small gap looks better.</summary>
        void Ruin(Mesh m)
        {
            if (m.Shaky == null || m.Shaky.Count == 0 || m.LostSet == null || m.LostSet.Length * 5 < m.VertexCount * 2) return; int v, c; Stored(m, out v, out c); var me = Firm(m); if (me.Count * 5 > c / 3 * 2 || me.Count < 12) return;
            var len = new List<float>(); for (int t = 0; t < me.Tri.Length; t += 3) for (int k = 0; k < 3; k++) len.Add((me.P[me.Tri[t + k]] - me.P[me.Tri[t + (k + 1) % 3]]).Length); len.Sort(); float far = Math.Max(0.02f, 2.5f * len[len.Count / 2]);
            byte* V = VertexData(m); uint* ix = IndexData(m); int T = m.IndexCount / 3; var keep = new List<uint>(); for (int t = 0; t < T; t++)
            {
                uint a = ix[3 * t], b = ix[3 * t + 1], d = ix[3 * t + 2]; bool weak = m.Shaky.Contains((int)a) || m.Shaky.Contains((int)b) || m.Shaky.Contains((int)d); Vec p = PosOf(V, m, (int)a), q = PosOf(V, m, (int)b), r = PosOf(V, m, (int)d);
                if (weak && Math.Max((p - q).Length, Math.Max((q - r).Length, (r - p).Length)) > far) continue; keep.Add(a); keep.Add(b); keep.Add(d);
            }
            int gone = T - keep.Count / 3; if (gone == 0) return; if (Environment.GetEnvironmentVariable("R3E_SWAP") != null) Console.WriteLine("RUIN " + Bare(m) + " " + gone + " of " + T + " firm " + me.Count + " of " + c / 3); long vb = (long)m.VertexCount * m.Stride; var own = new NativeBuffer(vb + 4L * keep.Count + 4); NativeBuffer.Copy(V, own.Ptr, vb); uint* o = (uint*)(own.Ptr + vb); foreach (uint x in keep) *o++ = x;
            if (m.Own != null) m.Own.Dispose(); m.Own = own; m.IndexCount = keep.Count; m.LostTriangles += gone; m.Note = (string.IsNullOrEmpty(m.Note) ? "" : m.Note + ", ") + gone + " long guessed triangles left out";
        }
        /// <summary>
        /// One point at a wrong place leaves a triangle as long and thin as a needle. The long triangles of rods and straps always share a
        /// long side with their neighbour, a needle shares none; it is left out.
        /// </summary>
        void Needles(Mesh m)
        {
            if (m == null || !m.Intact || m.Helper || m.Exact || m.Gaps <= 0 || m.PosAt < 0 || m.IndexCount < 60) return; int T = m.IndexCount / 3, N = m.VertexCount; byte* V = VertexData(m); uint* ix = IndexData(m);
            var len = new List<float>(); var maybe = new List<int>(); for (int t = 0; t < T; t++) { uint a = ix[3 * t], b = ix[3 * t + 1], c = ix[3 * t + 2]; if (a >= N || b >= N || c >= N) return; Vec A = PosOf(V, m, (int)a), B = PosOf(V, m, (int)b), C = PosOf(V, m, (int)c); float l = Math.Max((A - B).Length, Math.Max((B - C).Length, (C - A).Length)); len.Add(l); if (l > 0.08f && Vec.Cross(B - A, C - A).Length < 0.03f * l * l) maybe.Add(t); }
            if (maybe.Count == 0) return; var s = len.ToArray(); Array.Sort(s); float far = 4 * s[(int)(s.Length * 0.9)]; maybe.RemoveAll(t => len[t] < far); if (maybe.Count == 0) return;
            var spot = new Grid(); var id = new int[N]; for (int i = 0; i < N; i++) id[i] = -1; Func<uint, int> at = v => id[v] >= 0 ? id[v] : id[v] = spot.Add(PosOf(V, m, (int)v), 1e-4f); var sides = new Dictionary<long, int>(Mix.It); for (int t = 0; t < T; t++) for (int k = 0; k < 3; k++) { int a = at(ix[3 * t + k]), b = at(ix[3 * t + (k + 1) % 3]); long e = Cloth.Edge(Math.Min(a, b), Math.Max(a, b)); int c; sides.TryGetValue(e, out c); sides[e] = c + 1; }
            var drop = new HashSet<int>(); foreach (int t in maybe) { bool alone = true; for (int k = 0; k < 3; k++) { uint x = ix[3 * t + k], y = ix[3 * t + (k + 1) % 3]; if ((PosOf(V, m, (int)x) - PosOf(V, m, (int)y)).Length < 0.3f * len[t]) continue; int a = at(x), b = at(y); if (sides[Cloth.Edge(Math.Min(a, b), Math.Max(a, b))] > 1) alone = false; } if (alone) drop.Add(t); }
            if (drop.Count == 0) return; int w = 0; for (int t = 0; t < T; t++) { if (drop.Contains(t)) continue; for (int k = 0; k < 3; k++) ix[w++] = ix[3 * t + k]; } m.IndexCount = w; m.LostTriangles += drop.Count; m.Note = (string.IsNullOrEmpty(m.Note) ? "" : m.Note + ", ") + drop.Count + " stray needles left out";
            if (Environment.GetEnvironmentVariable("R3E_TRACE") != null) Console.Error.WriteLine("needle " + Bare(m) + " " + drop.Count + " longest " + drop.Max(t => len[t]));
        }
        /// <summary>Two ends of a strap that have the same width and point at each other, with nothing between them: the lost piece was straight.</summary>
        void Bridge(Mesh m)
        {
            if (m == null || !m.Intact || m.Helper || m.Exact || m.Gaps <= 0 || m.LostTriangles <= 0 || m.PosAt < 0 || m.BoneAt >= 0 || m.IndexCount < 24) return; int T = m.IndexCount / 3, N = m.VertexCount; byte* V = VertexData(m); uint* ix = IndexData(m);
            var spot = new Grid(); var id = new int[N]; for (int i = 0; i < N; i++) id[i] = -1; Func<uint, int> at = v => id[v] >= 0 ? id[v] : id[v] = spot.Add(PosOf(V, m, (int)v), 1e-4f); var sides = new Dictionary<long, int>(Mix.It); var open = new Dictionary<int, int>();
            for (int t = 0; t < 3 * T; t++) if (ix[t] >= N) return; for (int t = 0; t < T; t++) for (int k = 0; k < 3; k++) { long e = Cloth.Edge(at(ix[3 * t + k]), at(ix[3 * t + (k + 1) % 3])); int c; sides.TryGetValue(e, out c); sides[e] = c + 1; }
            var ends = new List<object[]>(); for (int t = 0; t < T; t++) for (int k = 0; k < 3; k++)
                {
                    uint a = ix[3 * t + k], b = ix[3 * t + (k + 1) % 3], c = ix[3 * t + (k + 2) % 3]; int ia = at(a), ib = at(b); if (ia == ib || sides.ContainsKey(Cloth.Edge(ib, ia))) continue; Vec A = PosOf(V, m, (int)a), B = PosOf(V, m, (int)b), C = PosOf(V, m, (int)c); float w = (B - A).Length; if (w < 0.008f || w > 0.08f) continue;
                    var n = Unit(Vec.Cross(B - A, C - A)); var go = Unit(Vec.Cross(B - A, n)); if (Vec.Dot(go, C - A) > 0) go = Times(go, -1); float deep = -Vec.Dot(go, C - A); if (deep < 0.5f * w) continue; ends.Add(new object[] { a, b, A, B, n, go, w, t });
                }
            if (ends.Count < 2 || ends.Count > 400) return; var add = new List<uint>(); var used = new HashSet<int>();
            for (int i = 0; i < ends.Count; i++)
            {
                if (used.Contains(i)) continue; var e = ends[i]; Vec A = (Vec)e[2], B = (Vec)e[3], mid = Times(A + B, 0.5f); float w = (float)e[6]; int best = -1; float near = Math.Min(0.16f, 6 * w);
                for (int j = 0; j < ends.Count; j++)
                {
                    if (j == i || used.Contains(j)) continue; var f = ends[j]; Vec C = (Vec)f[2], D = (Vec)f[3], to = Times(C + D, 0.5f) - mid; float d = to.Length, w2 = (float)f[6]; if (d < 0.004f || d >= near || Math.Max(w, w2) > 1.35f * Math.Min(w, w2)) continue;
                    if (Vec.Dot(to, (Vec)e[5]) < 0.85f * d || Vec.Dot(to, (Vec)f[5]) > -0.85f * d || Vec.Dot((Vec)e[4], (Vec)f[4]) < 0.6f || (A - D).Length + (B - C).Length > 0.8f * ((A - C).Length + (B - D).Length)) continue; near = d; best = j;
                }
                if (best < 0) continue; used.Add(i); used.Add(best); uint a = (uint)e[0], b = (uint)e[1], c = (uint)ends[best][0], g = (uint)ends[best][1]; add.AddRange(new[] { b, a, g, b, g, c });
            }
            if (add.Count == 0 || add.Count / 3 > m.LostTriangles + 2) return; long vb = (long)N * m.Stride; var own = new NativeBuffer(vb + 4L * (3 * T + add.Count) + 4); NativeBuffer.Copy(V, own.Ptr, vb); uint* o = (uint*)(own.Ptr + vb); for (int t = 0; t < 3 * T; t++) *o++ = ix[t]; foreach (uint v in add) *o++ = v;
            if (m.Own != null) m.Own.Dispose(); m.Own = own; m.IndexCount = 3 * T + add.Count; m.LostTriangles = Math.Max(0, m.LostTriangles - add.Count / 3); m.Note = (string.IsNullOrEmpty(m.Note) ? "" : m.Note + ", ") + add.Count / 6 + " gaps in straps closed";
            if (Environment.GetEnvironmentVariable("R3E_TRACE") != null) Console.Error.WriteLine("bridge " + Bare(m) + " " + add.Count / 6);
        }
        internal int Rate() { return gapRate < 0 ? 256 : gapRate; }
        internal const float SewTol = 0.0006f;

        /// <summary>Writes the sewn pieces into the part. Guessed triangles that filled the same hole before are taken out.</summary>
        void UseSewn(Mesh m, Cloth me, Sewing sew, int all)
        {
            int N = m.VertexCount, T = m.IndexCount / 3, st = m.Stride; byte* V = VertexData(m); uint* ix = IndexData(m);
            var of = new Dictionary<int, List<int>>(); for (int i = 0; i < N; i++) if (me.Id[i] >= 0) { List<int> l; if (!of.TryGetValue(me.Id[i], out l)) of[me.Id[i]] = l = new List<int>(); l.Add(i); }
            var fresh = new List<int>(); var place = new List<Vec>(); var dirs = new List<Vec>(); var uvs = new List<float>(); var list = new List<uint>(); int next = 0; var done = new Dictionary<string, uint>();
            foreach (var p in sew.Pieces)
            {
                var o = p.From; int n = p.Tris.Count;
                // where the picture lies: compared at the points both surfaces have near the hole
                var used = new HashSet<int>(); foreach (int t in p.Tris) for (int k = 0; k < 3; k++) used.Add(o.Id[o.Tri[3 * t + k]]); var ring = new HashSet<int>(used); for (int go = 0; go < 2; go++) { var more = new List<int>(); for (int t = 0; t < o.Tri.Length; t += 3) { int a = o.Id[o.Tri[t]], b = o.Id[o.Tri[t + 1]], c = o.Id[o.Tri[t + 2]]; if (ring.Contains(a) || ring.Contains(b) || ring.Contains(c)) { more.Add(a); more.Add(b); more.Add(c); } } ring.UnionWith(more); }
                var src = new List<double[]>(); var dst = new List<double[]>(); var seenPair = new HashSet<long>(Mix.It); if (me.Uv != null && o.Uv != null) for (int t = 0; t < o.Tri.Length; t++) { int v = o.Tri[t]; if (!ring.Contains(o.Id[v]) || !seenPair.Add(v)) continue; int id = me.Find(Shift.Move(p.M, o.P[v]), SewTol); if (id < 0) continue; Vec d = o.D == null ? new Vec(0, 0, 0) : Shift.Turn(p.M, o.D[v]); foreach (int q in of[id].GroupBy(z => Math.Round(me.Uv[2 * z], 4) + "/" + Math.Round(me.Uv[2 * z + 1], 4)).Select(z => z.First())) { if (o.D != null && Vec.Dot(d, me.D[q]) < 0.9f) continue; src.Add(new double[] { o.Uv[2 * v], o.Uv[2 * v + 1] }); dst.Add(new double[] { me.Uv[2 * q], me.Uv[2 * q + 1] }); } }
                double[] uv = UvMove(src, dst); double[] flat = null; if (uv == null && me.Uv != null) flat = UvFlat(me, of, p, o);
                for (int t = 0; t < n; t++) for (int k = 0; k < 3; k++)
                    {
                        int v = o.Tri[3 * p.Tris[t] + (p.Flip ? (3 - k) % 3 : k)], id = sew.Sewn[next++]; Vec at = sew.At[id], d; if (o.D != null) d = Unit(Shift.Turn(p.M, o.D[v])); else { Vec a = sew.At[sew.Sewn[next - 1 - k]], b = sew.At[sew.Sewn[next - k]], c = sew.At[sew.Sewn[next + 1 - k]]; d = Unit(Vec.Cross(b - a, c - a)); }
                        float tu = 0, tv = 0; if (uv != null) { tu = (float)(uv[0] * o.Uv[2 * v] + uv[1] * o.Uv[2 * v + 1] + uv[2]); tv = (float)(uv[3] * o.Uv[2 * v] + uv[4] * o.Uv[2 * v + 1] + uv[5]); } else if (flat != null) { tu = (float)(flat[0] * at.X + flat[1] * at.Y + flat[2] * at.Z + flat[3]); tv = (float)(flat[4] * at.X + flat[5] * at.Y + flat[6] * at.Z + flat[7]); }
                        int best = -1; float good = o.D != null ? 0.95f : 0.5f; List<int> l; if (of.TryGetValue(id, out l)) foreach (int q in l) { float s = Vec.Dot(d, me.D[q]) / Math.Max(1e-6f, me.D[q].Length); if (me.Uv != null && (uv != null)) { float off = Math.Abs(me.Uv[2 * q] - tu) + Math.Abs(me.Uv[2 * q + 1] - tv); if (off > 0.01f) continue; s -= off; } if (s > good) { good = s; best = q; } }
                        if (best >= 0) { list.Add((uint)best); continue; }
                        string key = id + "/" + Math.Round(d.X, 2) + "/" + Math.Round(d.Y, 2) + "/" + Math.Round(d.Z, 2) + "/" + Math.Round(tu, 3) + "/" + Math.Round(tv, 3); uint w; if (!done.TryGetValue(key, out w)) { done[key] = w = (uint)(N + fresh.Count); int like = -1; float near = float.MaxValue; if (l != null) like = l[0]; else foreach (var q in of) { float z = (me.At[q.Key] - at).Length; if (z < near) { near = z; like = q.Value[0]; } } fresh.Add(like); place.Add(at); dirs.Add(d); uvs.Add(tu); uvs.Add(tv); } list.Add(w);
                    }
            }
            // what was there before: the sound triangles, and guesses only where the surface is still open
            var sound = new HashSet<long>(Mix.It); for (int t = 0; t < me.Tri.Length; t += 3) sound.Add(Triple((uint)me.Tri[t], (uint)me.Tri[t + 1], (uint)me.Tri[t + 2]));
            // guesses stay where they close an open edge and lie on no surface that is known; those that fit best come first
            var keep = new List<uint>(); int kept = 0, out1 = 0; var spot = new Grid(); foreach (var p in sew.At) spot.Add(p, 1e-4f); var at2 = new int[N]; for (int i = 0; i < N; i++) at2[i] = -1; var guess = new List<int>();
            var wall = new List<Vec[]>(); for (int t = 0; t < sew.Sewn.Count; t += 3) wall.Add(new[] { sew.At[sew.Sewn[t]], sew.At[sew.Sewn[t + 1]], sew.At[sew.Sewn[t + 2]] });
            for (int t = 0; t < T; t++)
            {
                uint a = ix[3 * t], b = ix[3 * t + 1], c = ix[3 * t + 2]; if (sound.Contains(Triple(a, b, c))) { keep.Add(a); keep.Add(b); keep.Add(c); continue; }
                foreach (uint q in new[] { a, b, c }) if (at2[q] < 0) at2[q] = me.Id[q] >= 0 ? me.Id[q] : spot.Add(me.P[q], 1e-4f); if (at2[a] == at2[b] || at2[b] == at2[c] || at2[a] == at2[c]) { out1++; continue; }
                Vec pa = me.P[a], pb = me.P[b], pc = me.P[c], mid = Times(pa + pb + pc, 1 / 3f); float two = Vec.Cross(pb - pa, pc - pa).Length, longest = Math.Max((pa - pb).Length, Math.Max((pb - pc).Length, (pc - pa).Length)), near = Math.Min(0.006f, 0.25f * two / Math.Max(1e-9f, longest)); bool drop = false; foreach (var w in wall) if (PointTri(mid, w[0], w[1], w[2]) < near) { drop = true; break; } if (drop) { out1++; continue; } guess.Add(t);
            }
            for (int level = 3; level >= 0; level--)
            {
                bool more = true; while (more)
                {
                    more = false; var left = new List<int>(); foreach (int t in guess)
                    {
                        int a = at2[ix[3 * t]], b = at2[ix[3 * t + 1]], c = at2[ix[3 * t + 2]]; if (sew.Used(a, b) || sew.Used(b, c) || sew.Used(c, a)) { out1++; continue; }
                        int fits = (sew.Used(b, a) ? 1 : 0) + (sew.Used(c, b) ? 1 : 0) + (sew.Used(a, c) ? 1 : 0); if (fits < level) { left.Add(t); continue; }
                        sew.Take(a, b, c); kept++; keep.Add(ix[3 * t]); keep.Add(ix[3 * t + 1]); keep.Add(ix[3 * t + 2]); more = true;
                    }
                    guess = left; if (level == 0) break; if (more && level < 3) level = 3;
                }
            }
            keep.AddRange(list); int count = N + fresh.Count; long size = (long)count * st; var own = new NativeBuffer(size + 4L * keep.Count); NativeBuffer.Copy(V, own.Ptr, (long)N * st);
            for (int i = 0; i < fresh.Count; i++)
            {
                byte* to = own.Ptr + (long)(N + i) * st; NativeBuffer.Copy(V + (long)fresh[i] * st, to, st); float* f = (float*)(to + m.PosAt); f[0] = place[i].X; f[1] = place[i].Y; f[2] = place[i].Z; f = (float*)(to + m.NormalAt); f[0] = dirs[i].X; f[1] = dirs[i].Y; f[2] = dirs[i].Z;
                if (m.UvAt >= 0 && !m.UvHalf) { f = (float*)(to + m.UvAt); f[0] = uvs[2 * i]; f[1] = 1 - uvs[2 * i + 1]; }
                else if (m.UvAt >= 0) { var h = (ushort*)(to + m.UvAt); h[0] = ToHalf(uvs[2 * i]); h[1] = ToHalf(1 - uvs[2 * i + 1]); }
            }
            uint* w2 = (uint*)(own.Ptr + size); for (int i = 0; i < keep.Count; i++) w2[i] = keep[i]; if (m.Own != null) m.Own.Dispose(); m.Own = own; m.VertexCount = count; m.IndexCount = keep.Count; m.LostTriangles = Math.Max(0, all - keep.Count / 3);
            m.Listed = null; if (m.Shaky != null) { var on = new HashSet<int>(); for (int t = 0; t < keep.Count; t++) on.Add((int)keep[t]); m.Shaky.RemoveWhere(x => !on.Contains(x)); } if (m.Rebuilt != null) { var r = new bool[count]; for (int i = 0; i < count; i++) r[i] = i >= m.Rebuilt.Length || m.Rebuilt[i]; m.Rebuilt = r; }
            if (sew.Sewn.Count > 0 || out1 > 0) m.Note = (string.IsNullOrEmpty(m.Note) ? "" : m.Note + ", ") + sew.Sewn.Count / 3 + " triangles sewn in from the same surface at another place" + (out1 > 0 ? ", " + out1 + " guessed ones taken out" : "");
            if (Environment.GetEnvironmentVariable("R3E_TRACE") != null) Console.Error.WriteLine("sewn " + Bare(m) + " " + sew.Sewn.Count / 3 + " guesses out " + out1 + " kept " + kept + " of " + all + " now " + keep.Count / 3);
        }
        static double[] UvMove(List<double[]> src, List<double[]> dst)
        {
            if (src.Count < 3) return null; int same = 0; for (int i = 0; i < src.Count; i++) if (Math.Abs(src[i][0] - dst[i][0]) + Math.Abs(src[i][1] - dst[i][1]) < 3e-3) same++; if (same * 2 > src.Count && same >= 3) return new double[] { 1, 0, 0, 0, 1, 0 }; if (src.Count < 5) return null;
            var use = Enumerable.Range(0, src.Count).ToList(); for (int go = 0; go < 8; go++)
            {
                var a = new double[3, 5]; foreach (int i in use) { double[] p = { src[i][0], src[i][1], 1 }; for (int r = 0; r < 3; r++) { for (int c = 0; c < 3; c++) a[r, c] += p[r] * p[c]; a[r, 3] += p[r] * dst[i][0]; a[r, 4] += p[r] * dst[i][1]; } } var x = Solve(a, 3, 2); if (x == null) return null;
                var off = use.Select(i => new KeyValuePair<int, double>(i, Math.Abs(x[0] * src[i][0] + x[1] * src[i][1] + x[2] - dst[i][0]) + Math.Abs(x[3] * src[i][0] + x[4] * src[i][1] + x[5] - dst[i][1]))).OrderBy(q => q.Value).ToList(); if (off[off.Count - 1].Value < 4e-3) return use.Count * 2 >= src.Count ? x : null; use = off.Take(off.Count * 4 / 5).Select(q => q.Key).ToList(); if (use.Count < 5) return null;
            }
            return null;
        }
        /// <summary>Picture places carried on from the triangles around the hole, as on a flat sheet.</summary>
        static double[] UvFlat(Cloth me, Dictionary<int, List<int>> of, Sewing.Piece p, Cloth o)
        {
            var near = new HashSet<int>(); foreach (int t in p.Tris) for (int k = 0; k < 3; k++) { int id = me.Find(Shift.Move(p.M, o.P[o.Tri[3 * t + k]]), SewTol); if (id >= 0) near.Add(id); } if (near.Count == 0) return null; var pts = new HashSet<int>();
            for (int t = 0; t < me.Tri.Length; t += 3) if (near.Contains(me.Id[me.Tri[t]]) || near.Contains(me.Id[me.Tri[t + 1]]) || near.Contains(me.Id[me.Tri[t + 2]])) for (int k = 0; k < 3; k++) pts.Add(me.Tri[t + k]); if (pts.Count < 3) return null;
            double cx = 0, cy = 0, cz = 0; foreach (int v in pts) { cx += me.P[v].X; cy += me.P[v].Y; cz += me.P[v].Z; } cx /= pts.Count; cy /= pts.Count; cz /= pts.Count; var a = new double[4, 6]; double size = 0; foreach (int v in pts) { double[] q = { me.P[v].X - cx, me.P[v].Y - cy, me.P[v].Z - cz, 1 }; size += q[0] * q[0] + q[1] * q[1] + q[2] * q[2]; for (int r = 0; r < 4; r++) { for (int c = 0; c < 4; c++) a[r, c] += q[r] * q[c]; a[r, 4] += q[r] * me.Uv[2 * v]; a[r, 5] += q[r] * me.Uv[2 * v + 1]; } } for (int k = 0; k < 3; k++) a[k, k] += size * 1e-4; a[3, 3] += 1e-9;
            var x = Solve(a, 4, 2); if (x == null) return null; return new[] { x[0], x[1], x[2], x[3] - x[0] * cx - x[1] * cy - x[2] * cz, x[4], x[5], x[6], x[7] - x[4] * cx - x[5] * cy - x[6] * cz };
        }
    }
}
