// Large holes are filled from an equal part that sits somewhere else on the car (left and right wiper, the wheels).
using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        sealed class Grid
        {   // finds a point again although its numbers differ a little
            readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>(Mix.It); public readonly List<Vec> At = new List<Vec>(); const float Size = 0.002f;
            static long Key(long x, long y, long z) { return (x & 0x1FFFFF) << 42 | (y & 0x1FFFFF) << 21 | z & 0x1FFFFF; }
            public int Find(Vec p, float tol)
            {
                long x = (long)Math.Floor(p.X / Size), y = (long)Math.Floor(p.Y / Size), z = (long)Math.Floor(p.Z / Size); int best = -1; float off = tol;
                for (long a = x - 1; a <= x + 1; a++) for (long b = y - 1; b <= y + 1; b++) for (long c = z - 1; c <= z + 1; c++) { List<int> l; if (!cells.TryGetValue(Key(a, b, c), out l)) continue; foreach (int i in l) { float d = (At[i] - p).Length; if (d < off) { off = d; best = i; } } }
                return best;
            }
            public int Add(Vec p, float tol) { int i = Find(p, tol); if (i >= 0) return i; At.Add(p); long k = Key((long)Math.Floor(p.X / Size), (long)Math.Floor(p.Y / Size), (long)Math.Floor(p.Z / Size)); List<int> l; if (!cells.TryGetValue(k, out l)) cells[k] = l = new List<int>(); l.Add(At.Count - 1); return At.Count - 1; }
        }

        static Vec PosOf(byte* v, Mesh m, int i) { float* f = (float*)(v + (long)i * m.Stride + m.PosAt); return new Vec(f[0], f[1], f[2]); }
        static Vec Times(Vec a, float k) { return new Vec(a.X * k, a.Y * k, a.Z * k); }

        /// <summary>The three directions of the triangle a, b, c; null when it is too thin to tell.</summary>
        static Vec[] Frame(Vec a, Vec b, Vec c)
        {
            Vec x = b - a, n = Vec.Cross(x, c - a); if (x.Length < 0.005f || n.Length < 0.15f * x.Length * (c - a).Length || (c - a).Length < 0.005f) return null; x = Unit(x); n = Unit(n); return new[] { x, Vec.Cross(n, x), n };
        }

        static Vec[] Wide(Vec a, Vec b, Vec c) { Vec x = b - a, n = Vec.Cross(x, c - a); if (x.Length < 0.005f || n.Length < 0.002f * x.Length) return null; x = Unit(x); n = Unit(n); return new[] { x, Vec.Cross(n, x), n }; }
        sealed class Move
        {
            public Vec[] F, G; public Vec To, From; public float Turn;
            public Vec Dir(Vec v) { return Times(F[0], Vec.Dot(v, G[0])) + Times(F[1], Vec.Dot(v, G[1])) + Times(F[2], Turn * Vec.Dot(v, G[2])); }
            public Vec Place(Vec v) { return To + Dir(v - From); }
        }

        /// <summary>The upper arm of a wiper: it starts at its joint and carries the blade with its clip at the other end.</summary>
        sealed class Arm
        {
            public int Piece, Wiper; public float Long; public Move Joint, Blade; public Vec Start, Along; public float Far;
            public void Bend(Vec p, Vec n, out Vec at, out Vec normal) { float w = Math.Max(0, Math.Min(1, (Vec.Dot(p - Start, Along) / Far - 0.08f) / 0.78f)); w = w * w * (3 - 2 * w); at = Times(Joint.Place(p), 1 - w) + Times(Blade.Place(p), w); normal = Unit(Times(Joint.Dir(n), 1 - w) + Times(Blade.Dir(n), w)); }
        }
        /// <summary>When both end caps of the blade are known here, but of the arm only its joint: the arm is led from the joint to the blade.</summary>
        Arm ArmTo(Mesh s, byte* U, int[] piece, Dictionary<int, Move> moves, Dictionary<int, Move> known)
        {
            var all = Enumerable.Range(0, piece.Length).GroupBy(i => piece[i]).Select(g => g.ToList()).ToList(); Func<List<int>, int> sure = g => g.Count(i => known.ContainsKey(i)); Func<List<int>, Vec> mid = g => { var c = new Vec(); foreach (int i in g) c += PosOf(U, s, i); return Times(c, 1f / g.Count); };
            Func<List<int>, float> wide = g => { var c = mid(g); return g.Max(i => (PosOf(U, s, i) - c).Length); };
            var blade = all.Where(g => g.Count > 60 && sure(g) == 0 && !moves.ContainsKey(piece[g[0]])).OrderByDescending(wide).FirstOrDefault(); if (blade == null) return null; var c0 = mid(blade); float half = wide(blade); if (half < 0.1f) return null;
            var caps = all.Where(g => g != blade && g.Count > 12 && moves.ContainsKey(piece[g[0]]) && sure(g) * 2 > g.Count && wide(g) < 0.2f * half && Math.Abs((mid(g) - c0).Length - half) < 0.2f * half).ToList(); if (caps.Count != 2) return null; var k1 = moves[piece[caps[0][0]]]; var k2 = moves[piece[caps[1][0]]];
            var arm = all.Where(g => g != blade && !caps.Contains(g) && g.Count > 100 && sure(g) > 0 && sure(g) * 5 < g.Count && moves.ContainsKey(piece[g[0]]) && wide(g) > 0.5f * half && g.Min(i => (PosOf(U, s, i) - c0).Length) < 0.2f * half).ToList(); if (arm.Count != 1) return null;
            Vec a = mid(caps[0]), b = mid(caps[1]), a2 = k1.Place(a), b2 = k2.Place(b), start = new Vec(); var on = arm[0].Where(i => known.ContainsKey(i)).ToList(); foreach (int i in on) start += PosOf(U, s, i); start = Times(start, 1f / on.Count);
            var clip = arm[0].Where(i => (PosOf(U, s, i) - c0).Length < 0.2f * half).ToList(); Vec up = mid(clip) - c0, x = Unit(b - a), x2 = Unit(b2 - a2); up = Unit(up - Times(x, Vec.Dot(up, x))); Vec up2 = Unit(k1.Dir(up)) + Unit(k2.Dir(up)); up2 = Unit(up2 - Times(x2, Vec.Dot(up2, x2)));
            float turn = k1.Turn; var set = new Move { F = new[] { x2, Vec.Cross(up2, x2), up2 }, G = new[] { x, Vec.Cross(up, x), up }, To = Times(a2 + b2, 0.5f), From = Times(a + b, 0.5f), Turn = 1 }; if (turn < 0) set.F[1] = Times(set.F[1], -1);
            var way = mid(clip) - start; if (Cover.Log != null) Cover.Log("graft " + Bare(s) + ": arm led to the blade"); return new Arm { Piece = piece[arm[0][0]], Wiper = piece[blade[0]], Long = (b2 - a2).Length / (b - a).Length, Joint = moves[piece[arm[0][0]]], Blade = set, Start = start, Along = Unit(way), Far = way.Length };
        }

        /// <summary>Places the points of the equal part; a piece without a counterpart is fitted between the pieces around it.</summary>
        void PlaceAll(Mesh s, byte* U, int[] piece, Dictionary<int, Move> moves, Dictionary<int, Move> known, Vec[] at, Vec[] normal, bool[] blend)
        {
            var arm = Bare(s).Contains("wiper") ? ArmTo(s, U, piece, moves, known) : null;
            for (int i = 0; i < at.Length; i++)
            {
                var p = PosOf(U, s, i); float* f = (float*)(U + (long)i * s.Stride + Math.Max(0, s.NormalAt)); var n = new Vec(f[0], f[1], f[2]); Move mv; if (arm != null && arm.Piece == piece[i]) { arm.Bend(p, n, out at[i], out normal[i]); blend[i] = true; continue; } if (arm != null && arm.Wiper == piece[i]) { at[i] = arm.Blade.Place(p) + Times(arm.Blade.F[0], (arm.Long - 1) * Vec.Dot(p - arm.Blade.From, arm.Blade.G[0])); normal[i] = arm.Blade.Dir(n); blend[i] = true; continue; } if (moves.TryGetValue(piece[i], out mv)) { at[i] = mv.Place(p); normal[i] = mv.Dir(n); continue; }
                var near = new Dictionary<Move, float>(); foreach (var kj in known) { mv = kj.Value; float d = kj.Key < 0 ? p.Length : (PosOf(U, s, kj.Key) - p).Length, o; if (!near.TryGetValue(mv, out o) || d < o) near[mv] = d; }
                float sum = 0; var a = new Vec(); var b = new Vec(); foreach (var kv in near) { float k = 1 / (kv.Value * kv.Value + 1e-6f); sum += k; a += Times(kv.Key.Place(p), k); b += Times(kv.Key.Dir(n), k); } at[i] = Times(a, 1 / sum); normal[i] = Unit(b); blend[i] = true;
            }
        }

        /// <summary>Every connected piece: its number, how many triangles it has and how far it reaches from its middle.</summary>
        List<double[]> Shapes(Mesh s, byte* U, int[] piece)
        {
            uint* jx = IndexData(s); var n = new Dictionary<int, int>(); var on = new Dictionary<int, HashSet<int>>(); for (int t = 0; t + 2 < s.IndexCount; t += 3) { int g = piece[jx[t]], c; n.TryGetValue(g, out c); n[g] = c + 1; HashSet<int> l; if (!on.TryGetValue(g, out l)) on[g] = l = new HashSet<int>(); for (int k = 0; k < 3; k++) l.Add((int)jx[t + k]); }
            var all = new List<double[]>(); foreach (var g in on) { var mid = new Vec(); foreach (int i in g.Value) mid += PosOf(U, s, i); mid = Times(mid, 1f / g.Value.Count); double far = 0; foreach (int i in g.Value) far = Math.Max(far, (PosOf(U, s, i) - mid).Length); all.Add(new[] { g.Key, n[g.Key], far }); }
            return all;
        }

        /// <summary>Number of the connected piece every point belongs to.</summary>
        int[] Pieces(Mesh s, byte* U)
        {
            var grid = new Grid(); var at = new int[s.VertexCount]; for (int i = 0; i < at.Length; i++) at[i] = grid.Add(PosOf(U, s, i), 0.0002f); var up = Enumerable.Range(0, grid.At.Count).ToArray();
            Func<int, int> root = x => { while (up[x] != x) x = up[x] = up[up[x]]; return x; }; uint* jx = IndexData(s); for (int t = 0; t + 2 < s.IndexCount; t += 3) { int a = root(at[jx[t]]), b = root(at[jx[t + 1]]), c = root(at[jx[t + 2]]); up[b] = a; up[root(c)] = root(a); }
            for (int i = 0; i < at.Length; i++) at[i] = root(at[i]); return at;
        }

        bool Graft(Mesh m, HashSet<int> healed)
        {
            int all = m.IndexCount / 3 + m.LostTriangles; if (m.LostTriangles < 12 || m.LostTriangles < all * 0.02 || m.Own == null || !m.Intact) return false;
            byte* V = VertexData(m); int N = m.VertexCount; Func<Vec, Vec, Vec, long> sign = (a, b, c) => { double p = (b - a).Length, q = (c - b).Length; return p + q < 2e-3 ? -1 : (long)Math.Round(p * 20000) * 1000003 + (long)Math.Round(q * 20000); };
            var mine = new Dictionary<long, List<int>>(Mix.It); for (int i = 0; i + 2 < N; i++) { if (healed.Contains(i) || healed.Contains(i + 1) || healed.Contains(i + 2)) continue; long k = sign(PosOf(V, m, i), PosOf(V, m, i + 1), PosOf(V, m, i + 2)); if (k < 0) continue; List<int> l; if (!mine.TryGetValue(k, out l)) mine[k] = l = new List<int>(); l.Add(i); }
            foreach (var s in Meshes.Where(q => q != m && q.Intact && q.Stride == m.Stride && q.Decl == m.Decl && q.VertexCount > N / 2 && q.VertexCount < N * 2 && q.LostTriangles * 20 < m.LostTriangles).OrderBy(q => Math.Abs(q.VertexCount - N)))
            {
                byte* U = VertexData(s); var shift = new Dictionary<int, List<int>>(); for (int j = 0; j + 2 < s.VertexCount; j++) { long k = sign(PosOf(U, s, j), PosOf(U, s, j + 1), PosOf(U, s, j + 2)); List<int> l; if (k < 0 || !mine.TryGetValue(k, out l) || l.Count > 8) continue; foreach (int i in l) { List<int> g; if (!shift.TryGetValue(j - i, out g)) shift[j - i] = g = new List<int>(); g.Add(i); } }
                if (shift.Count == 0) continue; var top = shift.OrderByDescending(q => q.Value.Count).First(); if (top.Value.Count < 25) continue; var pairs = new List<int[]>(); foreach (var g in shift.OrderByDescending(q => q.Value.Count).Take(6)) if (g.Value.Count >= 12) foreach (int i in g.Value) pairs.Add(new[] { i, i + g.Key });
                // such a part can have joints: every piece of it gets its own turn and move
                var piece = Pieces(s, U); var moves = new Dictionary<int, Move>(); var known = new Dictionary<int, Move>(); var rest = pairs.ToList(); var rnd = new Random(1);
                for (int round = 0; round < 6 && rest.Count >= 12; round++)
                {
                    Move best = null; int most = 11;
                    for (int go = 0; go < 400; go++)
                    {
                        int x = rnd.Next(rest.Count), y = Math.Min(rest.Count - 1, x + 1 + rnd.Next(40)), c = Math.Max(0, x - 1 - rnd.Next(40)); var F = Frame(PosOf(V, m, rest[x][0]), PosOf(V, m, rest[y][0]), PosOf(V, m, rest[c][0])); if (F == null) continue; var G = Frame(PosOf(U, s, rest[x][1]), PosOf(U, s, rest[y][1]), PosOf(U, s, rest[c][1])); if (G == null) continue;
                        for (int side = 0; side < 2; side++) { var mv = new Move { F = F, G = G, To = PosOf(V, m, rest[x][0]), From = PosOf(U, s, rest[x][1]), Turn = side == 0 ? 1 : -1 }; int hit = rest.Count(i => (mv.Place(PosOf(U, s, i[1])) - PosOf(V, m, i[0])).Length < 0.0008f); if (hit > most) { most = hit; best = mv; } }
                    }
                    if (best == null) break;
                    for (int again = 0; again < 2; again++)
                    {   // once more from points that are far apart: that is far more exact
                        var on = rest.Where(i => (best.Place(PosOf(U, s, i[1])) - PosOf(V, m, i[0])).Length < 0.0012f).ToList(); if (on.Count < 4) break; Vec a = PosOf(V, m, on[0][0]); var pb = on.OrderByDescending(i => (PosOf(V, m, i[0]) - a).Length).First(); a = PosOf(V, m, pb[0]); var pa = on.OrderByDescending(i => (PosOf(V, m, i[0]) - a).Length).First(); Vec e = PosOf(V, m, pa[0]); var pc = on.OrderByDescending(i => Vec.Cross(PosOf(V, m, i[0]) - e, a - e).Length).First();
                        var F = Wide(e, a, PosOf(V, m, pc[0])); var G = Wide(PosOf(U, s, pa[1]), PosOf(U, s, pb[1]), PosOf(U, s, pc[1])); if (F == null || G == null) break; var mv = new Move { F = F, G = G, To = e, From = PosOf(U, s, pa[1]), Turn = best.Turn };
                        if (rest.Count(i => (mv.Place(PosOf(U, s, i[1])) - PosOf(V, m, i[0])).Length < 0.0008f) >= most) best = mv; else break;
                    }
                    var fit = rest.Where(i => (best.Place(PosOf(U, s, i[1])) - PosOf(V, m, i[0])).Length < 0.0008f).ToList();
                    foreach (var g in fit.GroupBy(i => piece[i[1]])) if (!moves.ContainsKey(g.Key) && g.Count() >= 3) moves[g.Key] = best; foreach (var i in fit) known[i[1]] = best; rest = rest.Except(fit).ToList();
                }
                if (moves.Count == 0 || moves.Values.Select(q => q.Turn).Distinct().Count() > 1) continue;
                // a lever turns around its own zero point: that end stays there
                var zero = new Vec(); if (known.Count > 0 && known.Keys.All(j => PosOf(U, s, j).Length > 0.05f) && Enumerable.Range(0, s.VertexCount).Any(j => PosOf(U, s, j).Length < 0.03f) && Enumerable.Range(0, N).Any(i => !healed.Contains(i) && PosOf(V, m, i).Length < 0.03f))
                {
                    int root = Enumerable.Range(0, s.VertexCount).OrderBy(j => PosOf(U, s, j).Length).First(), tip = known.Keys.Where(j => piece[j] == piece[root]).DefaultIfEmpty(-1).First(); if (tip < 0) tip = known.Keys.OrderBy(j => PosOf(U, s, j).Length).First();
                    Vec from = PosOf(U, s, tip), to = known[tip].Place(from); var F = Wide(zero, to, Times(new Vec(0, 1, 0), 0.1f)); var G = Wide(zero, from, Times(new Vec(0, 1, 0), 0.1f)); if (F != null && G != null) known[-1] = new Move { F = F, G = G, To = zero, From = zero, Turn = 1 };
                }
                if (s.LostTriangles == 0 && Whole(m, s, healed, piece, moves, known)) return true;
                // pieces that are complete here already
                var own = Pieces(m, V); var skip = new HashSet<int>(); Func<Mesh, int[], int, int> tris = (q, pc, id) => { uint* qx = IndexData(q); int n = 0; for (int t = 0; t + 2 < q.IndexCount; t += 3) if (pc[qx[t]] == id) n++; return n; };
                foreach (var g in pairs.GroupBy(i => piece[i[1]])) { int o = g.GroupBy(i => own[i[0]]).OrderByDescending(q => q.Count()).First().Key; if (own.Count(q => q == o) == piece.Count(q => q == g.Key) && tris(m, own, o) >= tris(s, piece, g.Key)) skip.Add(g.Key); }
                if (Join(m, s, healed, piece, moves, known, skip, false)) return true;
                // a second try with only the pieces that match exactly (the arms of two wipers can be bent differently)
                var skip2 = new HashSet<int>(skip); foreach (var g in pairs.GroupBy(i => piece[i[1]])) if (g.Count() < 5 || g.Count(i => known.ContainsKey(i[1])) < g.Count() * 0.9) skip2.Add(g.Key);
                if (skip2.Count > skip.Count && Join(m, s, healed, piece, moves, known, skip2, true)) return true;
            }
            return false;
        }

        /// <summary>
        /// When the equal part is undamaged and nearly every sound point of this part lies on it, this part is made again
        /// from it as a whole: far better than filling many holes one by one (wipers, lamp glass).
        /// </summary>
        bool Whole(Mesh m, Mesh s, HashSet<int> healed, int[] piece, Dictionary<int, Move> moves, Dictionary<int, Move> known)
        {
            int N = m.VertexCount, S = s.VertexCount, st = m.Stride; if (Math.Abs(S - N) > N / 10 + 2) return false; byte* V = VertexData(m), U = VertexData(s);
            var at = new Vec[S]; var normal = new Vec[S]; var blend = new bool[S]; PlaceAll(s, U, piece, moves, known, at, normal, blend); if (blend.Contains(true)) return false;
            var grid = new Grid(); var gi = new int[S]; for (int j = 0; j < S; j++) gi[j] = grid.Add(at[j], 1e-6f); var back = new Dictionary<int, int>(); for (int j = 0; j < S; j++) if (!back.ContainsKey(gi[j])) back[gi[j]] = j;
            int sound = 0, hit = 0, same = 0, uvs = 0; float du = 0, dv = 0; var shifts = new List<float[]>();
            for (int i = 0; i < N; i++)
            {
                if (healed.Contains(i)) continue; sound++; int g = grid.Find(PosOf(V, m, i), 0.0008f); if (g < 0) continue; hit++; int j = back[g];
                if (m.UvAt < 0) continue; float a, b, c, d; m.Uv(V + (long)i * st, out a, out b); s.Uv(U + (long)j * st, out c, out d); uvs++; if (Math.Abs(a - c) < 2e-3f && Math.Abs(b - d) < 2e-3f) same++; shifts.Add(new[] { a - c, b - d });
            }
            if (sound < 8 || hit < sound * 0.9) return false;
            if (uvs > 0 && same < uvs * 0.9)
            {   // the other side can use another place of the picture: one shift for all
                var mid = shifts.OrderBy(q => q[0]).ElementAt(shifts.Count / 2); du = mid[0]; dv = shifts.OrderBy(q => q[1]).ElementAt(shifts.Count / 2)[1]; if (shifts.Count(q => Math.Abs(q[0] - du) < 2e-3f && Math.Abs(q[1] - dv) < 2e-3f) < uvs * 0.9) return false;
            }
            bool mirrored = moves.Values.First().Turn < 0; long vb = (long)S * st; var own = new NativeBuffer(vb + 4L * s.IndexCount); NativeBuffer.Copy(U, own.Ptr, vb);
            for (int j = 0; j < S; j++)
            {
                byte* v = own.Ptr + (long)j * st; float* h = (float*)(v + m.PosAt); h[0] = at[j].X; h[1] = at[j].Y; h[2] = at[j].Z; Move mv = moves[piece[j]];
                foreach (int u in m.Units) { float* f = (float*)(v + u); var r = mv.Dir(new Vec(f[0], f[1], f[2])); f[0] = r.X; f[1] = r.Y; f[2] = r.Z; }
                if ((du != 0 || dv != 0) && m.UvAt >= 0) { float a, b; s.Uv(U + (long)j * st, out a, out b); SetUv(m, v, a + du, 1 - (b + dv)); }
            }
            uint* jx = IndexData(s); uint* o = (uint*)(own.Ptr + vb); for (int t = 0; t + 2 < s.IndexCount; t += 3) { o[t] = jx[t]; o[t + 1] = jx[t + (mirrored ? 2 : 1)]; o[t + 2] = jx[t + (mirrored ? 1 : 2)]; }
            m.Own.Dispose(); m.Own = own; m.VertexCount = S; m.IndexCount = s.IndexCount; m.LostTriangles = 0; m.Note += "; made again from the equal part " + (s.Name ?? "").Split((char)47).Last(); return true;
        }

        bool Join(Mesh m, Mesh s, HashSet<int> healed, int[] piece, Dictionary<int, Move> moves, Dictionary<int, Move> known, HashSet<int> skip, bool loose)
        {
            bool mirrored = moves.Values.First().Turn < 0;
            const float tol = 0.0008f; byte* V = VertexData(m), U = VertexData(s); uint* ix = IndexData(m), jx = IndexData(s); var grid = new Grid(); var w = new int[m.VertexCount]; for (int i = 0; i < w.Length; i++) w[i] = grid.Add(PosOf(V, m, i), tol);
            var z = new int[s.VertexCount]; var at2 = new Vec[z.Length]; var normal = new Vec[z.Length]; var blend = new bool[z.Length]; PlaceAll(s, U, piece, moves, known, at2, normal, blend); for (int i = 0; i < z.Length; i++) z[i] = grid.Add(at2[i], tol);
            bool fitted = blend.Contains(true); var own2 = Pieces(m, V); var hurt = new HashSet<int>(); if (fitted) foreach (var g in Enumerable.Range(0, m.VertexCount).GroupBy(i => own2[i])) if (g.Count(i => healed.Contains(i)) > g.Count() * 0.4) hurt.Add(g.Key);      // what is left of such a piece goes
            if (fitted)
            {   // a loose piece that is whole here already, only turned another way, is not put in a second time
                var here = Shapes(m, V, own2); skip = new HashSet<int>(skip); foreach (var q in Shapes(s, U, piece)) { if (moves.ContainsKey((int)q[0])) continue; int k = here.FindIndex(h => h[1] == q[1] && Math.Abs(h[2] - q[2]) < 0.01 * q[2] && !hurt.Contains((int)h[0])); if (k < 0) continue; here.RemoveAt(k); skip.Add((int)q[0]); }
            }
            Func<int, int, int, string> name = (a, b, c) => { var k = new[] { a, b, c }; Array.Sort(k); return k[0] + "," + k[1] + "," + k[2]; }; int M = m.IndexCount / 3, S = s.IndexCount / 3;
            var theirs = new HashSet<string>(); for (int t = 0; t < S; t++) { int a = z[jx[3 * t]], b = z[jx[3 * t + 1]], c = z[jx[3 * t + 2]]; theirs.Add(name(a, b, c)); }
            // repaired triangles that the equal part does not have are replaced
            var keep = new List<int>(); int removed = 0; for (int t = 0; t < M; t++) { uint a = ix[3 * t], b = ix[3 * t + 1], c = ix[3 * t + 2]; bool weak = healed.Contains((int)a) || healed.Contains((int)b) || healed.Contains((int)c); if (hurt.Contains(own2[a])) { removed++; continue; } if (weak && !theirs.Contains(name(w[a], w[b], w[c]))) { removed++; continue; } keep.Add(t); }
            var have = new HashSet<string>(); var edges = new HashSet<long>(Mix.It); foreach (int t in keep) { int a = w[ix[3 * t]], b = w[ix[3 * t + 1]], c = w[ix[3 * t + 2]]; have.Add(name(a, b, c)); edges.Add(Pair(a, b)); edges.Add(Pair(b, c)); edges.Add(Pair(c, a)); }
            var add = new List<int>(); for (int t = 0; t < S; t++)
            {
                int a = z[jx[3 * t]], b = z[jx[3 * t + (mirrored ? 2 : 1)]], c = z[jx[3 * t + (mirrored ? 1 : 2)]]; if (skip.Contains(piece[jx[3 * t]]) || a == b || b == c || a == c || have.Contains(name(a, b, c)) || edges.Contains(Pair(a, b)) || edges.Contains(Pair(b, c)) || edges.Contains(Pair(c, a))) continue; add.Add(t);
            }
            if (fitted && keep.Count + add.Count > (M + m.LostTriangles) * 1.02 + 2) return false;      // more than the part has: something is there twice
            int lost = m.LostTriangles + removed; if (add.Count < m.LostTriangles * (fitted ? 0.6 : 0.2) || add.Count > lost * 1.4 + 10) return false;
            Func<HashSet<long>, int> open = e => e.Count(q => !e.Contains(q << 32 | (long)((ulong)q >> 32))); int was = open(edges); foreach (int t in add) { int a = z[jx[3 * t]], b = z[jx[3 * t + (mirrored ? 2 : 1)]], c = z[jx[3 * t + (mirrored ? 1 : 2)]]; edges.Add(Pair(a, b)); edges.Add(Pair(b, c)); edges.Add(Pair(c, a)); } int now2 = open(edges); if (!fitted && now2 >= was && !(loose && lost >= 40 && add.Count >= lost * 0.5 && now2 - was <= add.Count / 3)) return false;      /* a large lost piece may meet the rest less exactly */
            var number = new Dictionary<uint, int>(); foreach (int t in add) for (int k = 0; k < 3; k++) if (!number.ContainsKey(jx[3 * t + k])) number[jx[3 * t + k]] = m.VertexCount + number.Count;
            int st = m.Stride, n2 = m.VertexCount + number.Count, i2 = 3 * (keep.Count + add.Count); var own = new NativeBuffer((long)n2 * st + 4L * i2); NativeBuffer.Copy(V, own.Ptr, (long)m.VertexCount * st);
            foreach (var kv in number)
            {
                byte* v = own.Ptr + (long)kv.Value * st; NativeBuffer.Copy(U + (long)kv.Key * st, v, st); if (m.NormalAt >= 0) foreach (int u in m.Units) { float* f = (float*)(v + u); float* f0 = (float*)(U + (long)kv.Key * st + m.NormalAt); if (Math.Abs(f[0] - f0[0]) + Math.Abs(f[1] - f0[1]) + Math.Abs(f[2] - f0[2]) > 1e-3f) continue; f[0] = normal[kv.Key].X; f[1] = normal[kv.Key].Y; f[2] = normal[kv.Key].Z; }
                float* h = (float*)(v + m.PosAt); var p = at2[kv.Key]; h[0] = p.X; h[1] = p.Y; h[2] = p.Z;
            }
            uint* o = (uint*)(own.Ptr + (long)n2 * st); int at = 0; foreach (int t in keep) for (int k = 0; k < 3; k++) o[at++] = ix[3 * t + k]; foreach (int t in add) { o[at++] = (uint)number[jx[3 * t]]; o[at++] = (uint)number[jx[3 * t + (mirrored ? 2 : 1)]]; o[at++] = (uint)number[jx[3 * t + (mirrored ? 1 : 2)]]; }
            m.Own.Dispose(); m.Own = own; m.VertexCount = n2; m.IndexCount = i2; m.Note += "; " + add.Count + " triangles " + (fitted ? "fitted in" : "taken") + " from the equal part " + (s.Name ?? "").Split('/').Last(); m.LostTriangles = Math.Max(0, lost - add.Count); return true;
        }
    }
}
