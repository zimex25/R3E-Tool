// Some lost blocks are 256 bytes instead of 255. When that is a whole number of points (4 of 64 bytes, 8 of 32) or of corner numbers,
// the data behind the hole still looks sound, only every point or triangle behind it stands at a wrong number. The triangles show where:
// they fit the directions stored in their points again when they are read a few places further on.
using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        sealed class Planned { public long At; public int Size; }      // place in the finished data where a hole must be, though nothing looks wrong there
        [ThreadStatic] static List<Planned> plan;

        /// <summary>A usual hole: blocks of 255 bytes, of which some can be 256.</summary>
        static bool Blocks(long size) { return size > 0 && size % 255 <= Math.Min(size / 255, 60); }

        static double Fit(Mesh m, byte* V, int N, long a, long b, long c, bool[] lost, float mid)
        {
            if (a < 0 || b < 0 || c < 0 || a >= N || b >= N || c >= N) return 1; if (lost[a] || lost[b] || lost[c]) return 0.35; if (a == b || b == c || a == c) return 1; int st = m.Stride;
            float* p = (float*)(V + a * st + m.PosAt), q = (float*)(V + b * st + m.PosAt), r = (float*)(V + c * st + m.PosAt); var n = Vec.Cross(new Vec(q[0] - p[0], q[1] - p[1], q[2] - p[2]), new Vec(r[0] - p[0], r[1] - p[1], r[2] - p[2]));
            float l = n.Length; if (!(l > 1e-12f)) return 0.5; if (l > 1e12f) return 1; double sum = 0; float dx = r[0] - q[0], dy = r[1] - q[1], dz = r[2] - q[2], ex = q[0] - p[0], ey = q[1] - p[1], ez = q[2] - p[2], fx = r[0] - p[0], fy = r[1] - p[1], fz = r[2] - p[2], big = Math.Max(dx * dx + dy * dy + dz * dz, Math.Max(ex * ex + ey * ey + ez * ez, fx * fx + fy * fy + fz * fz)); if (big > 25 * mid * mid) sum = big > 150 * mid * mid ? 0.6 : 0.3; for (int k = 0; k < 3; k++) { float* o = (float*)(V + (k == 0 ? a : k == 1 ? b : c) * st + m.NormalAt); sum += (1 - Math.Min(1, Math.Abs(n.X * o[0] + n.Y * o[1] + n.Z * o[2]) / l)) / 3; }
            return sum <= 1 ? sum : 1;
        }
        /// <summary>The usual size of a triangle that fits its points.</summary>
        static float Usual(Mesh m)
        {
            byte* V = m.Own.Ptr; uint* ix = (uint*)(V + (long)m.VertexCount * m.Stride); var l = new List<float>(); int T = m.IndexCount / 3; for (int t = 0; t < T; t++) { double e = Misfit(m, ix, t, 0, m.VertexCount, 0); if (e < 0 || e > 0.1) continue; Vec p = PosOf(V, m, (int)ix[3 * t]), q = PosOf(V, m, (int)ix[3 * t + 1]), r = PosOf(V, m, (int)ix[3 * t + 2]); l.Add(Math.Max((p - q).Length, Math.Max((q - r).Length, (r - p).Length))); }
            if (l.Count < 8) return 1e9f; l.Sort(); return Math.Max(1e-5f, l[l.Count * 6 / 10]);
        }
        static bool[] LostOf(Mesh m) { var lost = new bool[m.VertexCount]; if (m.Harm != null) foreach (int v in m.Harm.Points) if (v >= 0 && v < lost.Length) lost[v] = true; return lost; }
        static double Total(Mesh m, float mid)
        {
            byte* V = m.Own.Ptr; uint* ix = (uint*)(V + (long)m.VertexCount * m.Stride); int T = m.IndexCount / 3; var lost = LostOf(m); var gone = new bool[T + 1]; if (m.Harm != null) foreach (var r in m.Harm.Ranges) for (int t = r[0] / 3; t <= (r[1] - 1) / 3 && t < T; t++) gone[t] = true;
            double sum = 0; for (int t = 0; t < T; t++) sum += gone[t] ? 0.45 : Math.Max(lost[Math.Min(ix[3 * t], (uint)m.VertexCount - 1)] ? 0.45 : 0, Fit(m, V, m.VertexCount, ix[3 * t], ix[3 * t + 1], ix[3 * t + 2], lost, mid)); if (sizes != null) foreach (var h in sizes) if (!Blocks(h.Size)) sum += 5; return double.IsNaN(sum) ? 1e29 : sum;
        }

        /// <summary>Looks for holes nobody sees and repairs the shape again with them. True when it became clearly better.</summary>
        bool Hidden(Mesh m, bool corners)
        {
            if (m.Own == null || m.NormalAt < 0 || Gap(1) != 255 || lastMiss <= 0) return false; int st = m.Stride, unit = corners ? 4 : st, N = m.VertexCount, T = m.IndexCount / 3; long miss = lastMiss, vb = (long)N * st;
            // how many blocks can be hidden: what the holes that were seen do not explain
            int more = (int)(miss % 255); if (more > 60) return false; long rest = 0; foreach (var h in sizes) if (h.Size <= 2040 && Blocks(h.Size)) more -= h.Size % 255; else rest += Math.Max(0, h.Size); more = Math.Max(0, more);
            var step = new List<int>(); if (more > 0 && 256 % unit == 0) step.Add(256); if (rest >= 1020 && 1020 % unit == 0) step.Add(1020); if (step.Count == 0) return false;
            var states = new List<int[]>(); for (int x = 0; x <= (step.Contains(256) ? Math.Min(more, 48) : 0); x++) for (int y = 0; y <= (step.Contains(1020) ? Math.Min(rest / 1020, 6) : 0); y++) states.Add(new[] { x, y, (x * 256 + y * 1020) / unit }); int D = states.Count; if (D < 2 || (long)D * T > 60000000) return false;
            byte* V = m.Own.Ptr; uint* ix = (uint*)(V + vb); var lost = new bool[N]; if (m.Harm != null) foreach (int v in m.Harm.Points) if (v >= 0 && v < N) lost[v] = true; var gone = new bool[T + 1]; if (m.Harm != null) foreach (var r in m.Harm.Ranges) for (int t = r[0] / 3; t <= (r[1] - 1) / 3 && t < T; t++) gone[t] = true;
            float usual = Usual(m); double load = 0.35 * (corners ? 1 / 3.0 : (double)T / N); Func<int, int, double> cost;
            if (corners) cost = (t, d) => { long at = 3L * t - d; if (at < 0) return 1; if (gone[at / 3] || gone[(at + 2) / 3]) return 0.35; return Fit(m, V, N, ix[at], ix[at + 1], ix[at + 2], lost, usual); };
            else cost = (t, d) => gone[t] ? 0.35 : Fit(m, V, N, (long)ix[3 * t] - d, (long)ix[3 * t + 1] - d, (long)ix[3 * t + 2] - d, lost, usual);
            var order = Enumerable.Range(0, T).ToArray(); if (!corners) { var mid = new long[T]; for (int t = 0; t < T; t++) { long a = ix[3 * t], b = ix[3 * t + 1], c = ix[3 * t + 2]; mid[t] = a + b + c - Math.Min(a, Math.Min(b, c)) - Math.Max(a, Math.Max(b, c)); } Array.Sort(mid, order); }
            // cheapest way through all triangles; the number of hidden bytes only grows
            double flat = 0; var best = new double[D]; for (int d = 1; d < D; d++) best[d] = 1e9;      /* a hole repeats earlier data, so none can stand at the very start */ var from = new short[T][];
            for (int i = 0; i < T; i++)
            {
                from[i] = new short[D]; var now = new double[D];
                for (int d = D - 1; d >= 0; d--)
                {
                    double low = best[d]; int w = d; for (int e = 0; e < D; e++) { int dx = states[d][0] - states[e][0], dy = states[d][1] - states[e][1]; if (dx < 0 || dy < 0 || dx + dy == 0 || dx + dy > 3) continue; double v = best[e] + 0.3 + 0.6 * dx + 3 * dy + load * (states[d][2] - states[e][2]); if (v < low) { low = v; w = e; } }
                    now[d] = low; from[i][d] = (short)w;
                }
                for (int d = 0; d < D; d++) now[d] += cost(order[i], states[d][2]); best = now; flat += cost(order[i], 0);
            }
            int end = 0; for (int d = 1; d < D; d++) if (best[d] < best[end]) end = d; if (end == 0 || flat - best[end] < 1 + states[end][0] + states[end][1]) return false;
            var at0 = new int[T]; for (int i = T - 1, d = end; i >= 0; i--) { at0[i] = d; d = from[i][d]; }
            // the exact place of every step
            long* z = stackalloc long[3]; var found = new List<Planned>(); int before = 0; var pos = new int[T]; for (int i = 0; i < T; i++) pos[i] = corners ? order[i] * 3 : (int)Mid(ix, order[i]);
            for (int i = 0; i < T; i++)
            {
                if (at0[i] == before) continue; int d1 = states[before][2], d2 = states[at0[i]][2], add = d2 - d1; int p1 = i == 0 ? 0 : pos[i - 1], p2 = pos[i], reach = corners ? 9 : 14, lo = Math.Max(d1, p1 - reach - (corners ? add : add)), hi = p2 + reach;
                var near = new List<int>(); int span = corners ? 60 : 90; for (int k = i - 1; k >= 0 && near.Count < 400 && pos[k] >= lo - span; k--) near.Add(order[k]); for (int k = i; k < T && near.Count < 800 && pos[k] <= hi + add + span; k++) near.Add(order[k]);
                int cut = -1; double low = double.MaxValue; if (hi - lo > 700) lo = hi - 700;
                for (int c = lo; c <= hi; c++)
                {
                    double sum = 0; foreach (int t in near)
                    {
                        long a, b, e; if (corners)
                        {
                            int q = 3 * t; bool none = false; for (int k = 0; k < 3; k++) { long o = q + k; o = o < c ? o - d1 : o < c + add ? -1 : o - d2; if (o < 0 || gone[o / 3]) { none = true; break; } z[k] = ix[o]; } if (none) { sum += 0.35; continue; } a = z[0]; b = z[1]; e = z[2];
                        }
                        else
                        {
                            if (gone[t]) continue; bool none = false; for (int k = 0; k < 3; k++) { long o = ix[3 * t + k]; o = o < c ? o - d1 : o < c + add ? -1 : o - d2; if (o < 0) { none = true; break; } z[k] = o; } if (none) { sum += 0.35; continue; } a = z[0]; b = z[1]; e = z[2];
                        }
                        sum += Fit(m, V, N, a, b, e, lost, usual);
                    }
                    if (sum < low - 1e-9) { low = sum; cut = c; }
                }
                found.Add(new Planned { At = (corners ? vb : 0) + (long)cut * unit, Size = add * unit }); before = at0[i];
            }
            if (Environment.GetEnvironmentVariable("R3E_TRACE") != null) Console.Error.WriteLine("hidden " + m.Name + (corners ? " corners " : " points ") + flat.ToString("0.0") + " -> " + best[end].ToString("0.0") + ": " + string.Join(" ", found.Select(f => (f.At - (corners ? vb : 0)) / unit + "+" + f.Size)));
            var keep = new { m.Own, m.Harm, m.Gaps, m.Note, m.Sphere, sizes, plan, m.LostSet, lastMiss, usedNext, usedMore, usedFix, small }; double was = Total(m, usual); var all = new List<Planned>(found); if (plan != null) all.AddRange(plan); double bestSum = was - 1.5; object pick = null;
            NativeBuffer own = null; Damage harm = null; int gaps = 0; string note = null; float[] ball = null; List<Hole> hole = null; int[] set = null; long lm = 0, un = 0; plan = all.OrderBy(p => p.At).ToList(); var mine = plan;
            for (int way = 0; way < 4; way++)
            {
                m.Own = null; m.Harm = null; forced = null; small = way % 2 == 1; long next = keep.usedNext, left; budget = 60000000; effort = 800000000; bool ok = false; try { ok = TryRepair(m, ref next, 0, way > 1, keep.usedFix, out left); } catch (IndexOutOfRangeException) { }
                double sum = ok ? Total(m, usual) : 1e30; if (Environment.GetEnvironmentVariable("R3E_TRACE") != null) Console.Error.WriteLine("   way " + way + " ok " + ok + " misfit " + was.ToString("0.0") + " -> " + sum.ToString("0.0"));
                if (ok && sum < bestSum) { if (own != null) own.Dispose(); bestSum = sum; pick = this; own = m.Own; harm = m.Harm; gaps = m.Gaps; note = m.Note; ball = m.Sphere; hole = sizes; set = m.LostSet; lm = lastMiss; un = next; if (way < 2) break; } else if (m.Own != null) m.Own.Dispose();
            }
            m.Intact = true; m.Problem = null;
            if (pick == null) { m.Own = keep.Own; m.Harm = keep.Harm; m.Gaps = keep.Gaps; m.Note = keep.Note; m.Sphere = keep.Sphere; sizes = keep.sizes; plan = keep.plan; m.LostSet = keep.LostSet; lastMiss = keep.lastMiss; usedNext = keep.usedNext; usedMore = keep.usedMore; usedFix = keep.usedFix; small = keep.small; return false; }
            keep.Own.Dispose(); m.Own = own; m.Harm = harm; m.Gaps = gaps; m.Note = note; m.Sphere = ball; sizes = hole; m.LostSet = set; plan = mine; lastMiss = lm; usedMore = 0; usedNext = un; return true;
        }
        [ThreadStatic] static bool plainSizes, smallFirst;      // other ways to begin: only blocks of 255 bytes, or small losses from the start
        /// <summary>A part whose missing bytes are not whole blocks of 255 can be put together in more than one way: the way whose triangles fit their points best is used.</summary>
        bool BestWay(Mesh m, long next)
        {
            plainSizes = smallFirst = false; if (oldWay) { plainSizes = true; bool r = OneWay(m, next); plainSizes = false; return r; } bool any = OneWay(m, next); if (any && (Gap(1) != 255 || lastMiss % 255 != 0 || plan != null)) m.Unsure = true; if (Environment.GetEnvironmentVariable("NOWAYS") != null || m.NormalAt < 0 || lastMiss <= 0 || m.IndexCount > 400000) return any; bool blocks = Gap(1) == 255;
            float mid = any ? Usual(m) : 1e9f; double low = any ? Total(m, mid) : 1e30; int T = m.IndexCount / 3; if (any && (low < 2 + T * 0.02 || (!blocks || lastMiss % 255 == 0) && low < T * 0.12 || T > 60000) && Crossed(m) < Math.Max(12, Math.Min(60, T / 250))) return true;
            var own = m.Own; var harm = m.Harm; int gaps = m.Gaps; string note = m.Note; var ball = m.Sphere; var set = m.LostSet; long miss = lastMiss; string why = m.Problem;
            for (int way = 1; way < 4 && blocks; way++)
            {
                plainSizes = way == 1 || way == 3; smallFirst = way > 1; m.Own = null; m.Harm = null; m.Intact = false; bool ok = OneWay(m, next); double sum = ok ? Total(m, mid) : 1e30;
                if (Environment.GetEnvironmentVariable("R3E_TRACE") != null) Console.Error.WriteLine("begin " + way + " " + m.Name + " " + low.ToString("0.0") + " -> " + sum.ToString("0.0"));
                if (ok && sum < low * 0.98 - 1) { if (own != null) own.Dispose(); low = sum; own = m.Own; harm = m.Harm; gaps = m.Gaps; note = m.Note; ball = m.Sphere; set = m.LostSet; miss = lastMiss; if (!any) { any = true; mid = Usual(m); low = Total(m, mid); } } else if (m.Own != null) m.Own.Dispose();
            }
            if (Environment.GetEnvironmentVariable("NORELAY") == null)
            {   // one more way: the good runs first, then their places
                m.Own = null; m.Harm = null; m.Intact = false; askedNext = next; bool ok = Relayed(m); double sum = ok ? Total(m, mid) : 1e30; if (Environment.GetEnvironmentVariable("R3E_TRACE") != null) Console.Error.WriteLine("runs " + m.Name + " " + low.ToString("0.0") + " -> " + sum.ToString("0.0"));
                if (ok && sum < low * 0.97 - 1) { if (own != null) own.Dispose(); low = sum; own = m.Own; harm = m.Harm; gaps = m.Gaps; note = m.Note; ball = m.Sphere; set = m.LostSet; any = true; } else if (m.Own != null) m.Own.Dispose();
            }
            plainSizes = smallFirst = false; m.Own = own; m.Harm = harm; m.Gaps = gaps; m.Note = note; m.Sphere = ball; m.LostSet = set; lastMiss = miss; m.Intact = any; m.Problem = any ? null : why; return any;
        }
        /// <summary>Triangles that lie across the directions of their points.</summary>
        int Crossed(Mesh m)
        {
            byte* V = m.Own.Ptr; uint* ix = (uint*)(V + (long)m.VertexCount * m.Stride); int T = m.IndexCount / 3, n = 0; var lost = LostOf(m); var gone = new bool[T + 1]; if (m.Harm != null) foreach (var r in m.Harm.Ranges) for (int t = r[0] / 3; t <= (r[1] - 1) / 3 && t < T; t++) gone[t] = true;
            for (int t = 0; t < T; t++) if (!gone[t] && Fit(m, V, m.VertexCount, ix[3 * t], ix[3 * t + 1], ix[3 * t + 2], lost, 1e9f) > 0.51) n++; return n;
        }
        [ThreadStatic] static bool oldWay;
        static long Side(int a, int b) { return a < b ? (long)a << 32 | (uint)b : (long)b << 32 | (uint)a; }
        /// <summary>Edges that only one triangle has, with their length measured in usual edges of the part. A torn part has many long ones.</summary>
        Dictionary<long, float> OpenEdges(Mesh m) { int[] id; return OpenEdges(m, out id); }
        Dictionary<long, float> OpenEdges(Mesh m, out int[] id)
        {
            byte* V = VertexData(m); uint* ix = IndexData(m); int N = m.VertexCount, n = m.IndexCount / 3 * 3; var g = new Grid(); id = new int[N]; for (int i = 0; i < N; i++) id[i] = -1; var count = new Dictionary<long, int>(Mix.It);
            for (int i = 0; i < n; i++) { if (ix[i] >= N) return new Dictionary<long, float>(); int v = (int)ix[i]; if (id[v] < 0) id[v] = g.Add(PosOf(V, m, v), 1e-4f); }
            var len = new List<float>(); for (int i = 0; i < n; i++) { int a = id[ix[i]], b = id[ix[i % 3 == 2 ? i - 2 : i + 1]]; if (a == b) continue; long k = Side(a, b); int c; count.TryGetValue(k, out c); count[k] = c + 1; if (c == 0) len.Add((g.At[a] - g.At[b]).Length); }
            len.Sort(); float mid = len.Count == 0 ? 1 : Math.Max(1e-6f, len[len.Count / 2]); var r = new Dictionary<long, float>(Mix.It); foreach (var k in count) if (k.Value == 1) r[k.Key] = (g.At[(int)(k.Key >> 32)] - g.At[(int)(k.Key & 0xffffffff)]).Length / mid; return r;
        }

        /// <summary>Triangles that stand clearly across the directions of their points.</summary>
        int Crooked(Mesh m)
        {
            byte* V = VertexData(m); uint* ix = IndexData(m); int bad = 0; for (int t = 0; t < m.IndexCount / 3; t++) { Vec p = PosOf(V, m, (int)ix[3 * t]), f = Vec.Cross(PosOf(V, m, (int)ix[3 * t + 1]) - p, PosOf(V, m, (int)ix[3 * t + 2]) - p); float a = f.Length, sum = 0; if (!(a > 1e-14f)) continue; for (int k = 0; k < 3; k++) { float* d = (float*)(V + (long)ix[3 * t + k] * m.Stride + m.NormalAt); sum += Math.Abs(f.X * d[0] + f.Y * d[1] + f.Z * d[2]) / a; } if (sum < 1.5f) bad++; } return bad;
        }

        /// <summary>Up to four triangles that hang together only by very long sides and are open on both outer sides: a torn rest of a tube.</summary>
        void Needles(Mesh m, int[] id, Dictionary<long, float> open, HashSet<int> drop)
        {
            byte* V = VertexData(m); uint* ix = IndexData(m); int T = m.IndexCount / 3, st = m.Stride; var len = new List<float>(); var pts = new Vec[3 * T]; for (int i = 0; i < 3 * T; i++) pts[i] = PosOf(V, m, (int)ix[i]);
            for (int i = 0; i < 3 * T; i++) len.Add((pts[i] - pts[i % 3 == 2 ? i - 2 : i + 1]).Length); if (len.Count == 0) return; var order = new List<float>(len); order.Sort(); float far = 25 * Math.Max(1e-6f, order[order.Count / 2]);
            var by = new Dictionary<long, List<int>>(Mix.It); for (int i = 0; i < 3 * T; i++) if (len[i] > far) { long k = Side(id[ix[i]], id[ix[i % 3 == 2 ? i - 2 : i + 1]]); List<int> l; if (!by.TryGetValue(k, out l)) by[k] = l = new List<int>(); l.Add(i / 3); }
            Func<int, string> size = t => { var e = new[] { len[3 * t], len[3 * t + 1], len[3 * t + 2] }; Array.Sort(e); return (e[1] / far * 25).ToString("0.0") + "/" + (e[2] / far * 25).ToString("0.0"); }; var alike = new Dictionary<string, int>(); for (int t = 0; t < T; t++) if (Math.Max(len[3 * t], Math.Max(len[3 * t + 1], len[3 * t + 2])) > far) { string z = size(t); int o; alike.TryGetValue(z, out o); alike[z] = o + 1; }
            bool trace = Environment.GetEnvironmentVariable("R3E_TRACE") != null; var seen = new HashSet<int>(); foreach (var start in by.Values) foreach (int t0 in start)
            {
                if (!seen.Add(t0)) continue; var group = new List<int> { t0 }; int outer = 0; float worst = 1;
                for (int g = 0; g < group.Count; g++)
                {
                    int t = group[g]; for (int k = 0; k < 3; k++) { if (len[3 * t + k] <= far) continue; long e = Side(id[ix[3 * t + k]], id[ix[3 * t + (k + 1) % 3]]); if (open.ContainsKey(e)) outer++; foreach (int o in by[e]) if (seen.Add(o)) group.Add(o); }
                    Vec f = Vec.Cross(pts[3 * t + 1] - pts[3 * t], pts[3 * t + 2] - pts[3 * t]); float area = f.Length; if (!(area > 1e-14f)) continue;
                    for (int k = 0; k < 3; k++) { float* d = (float*)(V + (long)ix[3 * t + k] * st + m.NormalAt); float ld = (float)Math.Sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2]); worst = Math.Min(worst, ld > 1e-6f ? Math.Abs(f.X * d[0] + f.Y * d[1] + f.Z * d[2]) / (area * ld) : 0); }
                }
                // the same strip on the other side of the car or a row of equal strips is how the part is built
                if (group.Count <= 4 && outer >= 2 && worst < 0.9f && trace) Console.Error.WriteLine("needle " + Bare(m) + " " + string.Join(" ", group.Select(t => t + ":" + size(t) + "x" + alike[size(t)])) + " fit " + worst.ToString("0.00"));
                if (group.Count <= 4 && outer >= 2 && worst < 0.9f && !group.All(t => alike[size(t)] > group.Count(o => size(o) == size(t)))) foreach (int t in group) drop.Add(t);
            }
        }

        /// <summary>
        /// Leaves out lone long triangles in damaged parts: two sides far longer than usual that touch nothing, and a corner that was lost
        /// or directions that do not belong to the triangle. Goes on while leaving one out sets the next one free.
        /// </summary>
        void Spikes()
        {
            foreach (var m in Meshes)
            {
                if (m == null || !m.Intact || m.Exact || m.Helper || m.Gaps == 0 || m.NormalAt < 0 || m.PosAt < 0 || m.IndexCount < 60 || Bare(m).Contains("shadow") || Bare(m).Contains("net") || Bare(m).Contains("belt") || Bare(m).Contains("strap") || m.Note != null && m.Note.StartsWith("replaced", StringComparison.Ordinal)) continue; int gone = 0, st = m.Stride;
                for (int turn = 0; turn < 6; turn++)
                {
                    int[] id; var open = OpenEdges(m, out id); byte* V = VertexData(m); uint* ix = IndexData(m); int T = m.IndexCount / 3; var drop = new HashSet<int>();
                    for (int t = 0; t < T; t++)
                    {
                        int n = 0; float far = 0; for (int k = 0; k < 3; k++) { float l; if (open.TryGetValue(Side(id[ix[3 * t + k]], id[ix[3 * t + (k + 1) % 3]]), out l) && l > 8) { n++; far = Math.Max(far, l); } } if (n < 2) continue;
                        bool weak = m.Shaky != null && (m.Shaky.Contains((int)ix[3 * t]) || m.Shaky.Contains((int)ix[3 * t + 1]) || m.Shaky.Contains((int)ix[3 * t + 2])); Vec p = PosOf(V, m, (int)ix[3 * t]), q = PosOf(V, m, (int)ix[3 * t + 1]), r = PosOf(V, m, (int)ix[3 * t + 2]), f = Vec.Cross(q - p, r - p); float area = f.Length; if (!(area > 1e-14f)) continue; float fit = 1;
                        for (int k = 0; k < 3; k++) { float* d = (float*)(V + (long)ix[3 * t + k] * st + m.NormalAt); float ld = (float)Math.Sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2]); fit = Math.Min(fit, ld > 1e-6f ? Math.Abs(f.X * d[0] + f.Y * d[1] + f.Z * d[2]) / (area * ld) : 0); }
                        if ((weak || far > 25 && m.LostTriangles > T / 20) && fit < 0.97f || fit < 0.75f) drop.Add(t);
                    }
                    if (drop.Count == 0 && m.LostTriangles > T / 20) Needles(m, id, open, drop);
                    if (drop.Count == 0 || drop.Count > T / 20 + 2) break; long vb = (long)m.VertexCount * st; var own = new NativeBuffer(vb + 12L * (T - drop.Count)); NativeBuffer.Copy(V, own.Ptr, vb); uint* o = (uint*)(own.Ptr + vb); for (int t = 0; t < T; t++) if (!drop.Contains(t)) { *o++ = ix[3 * t]; *o++ = ix[3 * t + 1]; *o++ = ix[3 * t + 2]; }
                    if (m.Own != null) m.Own.Dispose(); m.Own = own; m.IndexCount = 3 * (T - drop.Count); m.LostTriangles += drop.Count; gone += drop.Count;
                }
                if (gone > 0) m.Note += ", " + gone + " lone long triangles left out"; int left = m.IndexCount / 3;
                if (m.LostTriangles > 4 * left && Crooked(m) * 20 > left) { m.Intact = false; m.Problem = "most of this part is lost in the game file (" + m.LostTriangles + " of " + (left + m.LostTriangles) + " triangles), the few loose ones left of it are not exported"; }
            }
        }

        /// <summary>Triangles that are missing in the finished part, and those that lie across the directions of their points.</summary>
        double Flaws(Mesh m)
        {
            int v, c; Stored(m, out v, out c); if (!m.Intact) return 3.0 * c; byte* V = VertexData(m); uint* ix = IndexData(m); int T = m.IndexCount / 3, N = m.VertexCount, st = m.Stride; double bad = 0;
            for (int t = 0; t < T; t++)
            {
                uint a = ix[3 * t], b = ix[3 * t + 1], e = ix[3 * t + 2]; if (a >= N || b >= N || e >= N) { bad++; continue; } if (m.NormalAt < 0) continue; Vec p = PosOf(V, m, (int)a); var n = Vec.Cross(PosOf(V, m, (int)b) - p, PosOf(V, m, (int)e) - p); float l = n.Length; if (!(l > 1e-14f)) continue; float s = 0;
                foreach (uint q in new[] { a, b, e }) { float* f = (float*)(V + (long)q * st + m.NormalAt); var d = new Vec(f[0], f[1], f[2]); float ld = d.Length; s += ld > 1e-6f ? Math.Abs(Vec.Dot(n, d)) / (l * ld) : 0; } if (!(s / 3 >= 0.5f)) bad++;
            }
            return Math.Max(Math.Max(0, c / 3 - T), m.LostTriangles) + 1.5 * bad + 0.12 * OpenEdges(m).Values.Sum(e => Math.Min(12.0, e));
        }
        /// <summary>
        /// Parts with two sensible beginnings are taken through all repair steps both ways (the file is read a second time for that);
        /// what counts is the finished part.
        /// </summary>
        void Compare()
        {
            if (oldWay || rawOpen || Environment.GetEnvironmentVariable("NOCOMPARE") != null) return; var open = Meshes.Where(m => m.Unsure && m.BoneAt < 0 && (m.Home == null || m.Home == this)).ToList(); var mine = open.ToDictionary(m => m, Flaws); open.RemoveAll(m => mine[m] < 3); if (open.Count == 0) return;
            Archive x = null; oldWay = true; try { x = Open(Path); } catch (Exception) { } finally { oldWay = false; } if (x == null) return;
            var taken = new HashSet<string>(); using (x) foreach (var m in open.OrderByDescending(q => mine[q]))
                {
                    var o = x.Meshes.FirstOrDefault(q => q.VertexOffset == m.VertexOffset); if (o == null || !o.Intact || o.Own == null || o.Stride != m.Stride || x.Flaws(o) >= mine[m] * 0.95 - 1) continue; bool worse = o.Across >= 0 && m.Across >= 0 && o.Across > m.Across * 1.2 + 3; string pair = Other(Bare(m)); if (pair != null && taken.Contains(pair) && LampGlass(m)) worse = false;      /* the glass of both lamps is closed with the points of both */
                    if (Environment.GetEnvironmentVariable("R3E_SWAP") != null) Console.WriteLine("SWAP " + (worse ? "refused " : "taken ") + Bare(m) + " flaws " + mine[m].ToString("0") + " -> " + x.Flaws(o).ToString("0") + " across " + m.Across + " -> " + o.Across + " of " + m.IndexCount / 3);
                    if (worse && Environment.GetEnvironmentVariable("OLDSWAP") == null) continue;      /* fewer flaws only because the wrong triangles were thrown out */
                    taken.Add(Bare(m)); if (m.Own != null) m.Own.Dispose(); m.Own = o.Own; o.Own = null; m.VertexCount = o.VertexCount; m.IndexCount = o.IndexCount; m.Gaps = o.Gaps; m.Guessed = o.Guessed; m.LostTriangles = o.LostTriangles; m.Note = o.Note; m.Intact = true; m.Problem = null; m.Rebuilt = o.Rebuilt; m.LostSet = o.LostSet; m.Shaky = o.Shaky; m.Rim = o.Rim; m.Listed = o.Listed; m.Exact = o.Exact; m.Sphere = o.Sphere; m.Units = o.Units;
                }
        }
        static long Mid(uint* ix, int t) { long a = ix[3 * t], b = ix[3 * t + 1], c = ix[3 * t + 2]; return a + b + c - Math.Min(a, Math.Min(b, c)) - Math.Max(a, Math.Max(b, c)); }
    }
}
