// Gives rebuilt points the surface direction and picture position that fit the surface around them.
using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        static ushort ToHalf(float f)
        {
            int b = *(int*)&f, s = b >> 16 & 0x8000, e = (b >> 23 & 255) - 112, m = b & 0x7FFFFF; if (e <= 0) { if (e < -10) return (ushort)s; m |= 0x800000; int sh = 14 - e; return (ushort)(s | (m + (1 << sh - 1)) >> sh); }
            if (e >= 31) return (ushort)(s | 0x7BFF); int r = s | e << 10 | m >> 13; if ((m & 0x1000) != 0) r++; return (ushort)r;
        }
        static void SetUv(Mesh m, byte* v, float u, float w) { w = 1 - w; if (m.UvHalf) { ((ushort*)(v + m.UvAt))[0] = ToHalf(u); ((ushort*)(v + m.UvAt))[1] = ToHalf(w); } else { ((float*)(v + m.UvAt))[0] = u; ((float*)(v + m.UvAt))[1] = w; } }

        /// <summary>Points of other parts (wheels, detail levels) at the same or the mirrored place: direction and picture position.</summary>
        static Dictionary<int, List<float[]>> Alike(Work w, IEnumerable<int> points, List<Mesh> all, Func<Mesh, long> vertices)
        {
            var r = new Dictionary<int, List<float[]>>(); var m = w.M; if (m.NormalAt < 0 || m.UvAt < 0) return r; var want = new Dictionary<int, List<float[]>>(); var sieve = new bool[1 << 16];
            foreach (int v in points) { int p = w.Weld[v]; List<float[]> l; if (!want.TryGetValue(p, out l)) want[p] = l = new List<float[]>(); r[v] = l; sieve[Spot(w.At[p])] = true; }
            foreach (var s in all)
            {
                if (!s.Intact || s == m || s.PosAt < 0 || s.NormalAt < 0 || s.UvAt < 0) continue; var gone = s.Harm == null ? null : s.Harm.Points; byte* V = (byte*)vertices(s);
                for (int i = 0; i < s.VertexCount; i++)
                {
                    float* f = (float*)(V + (long)i * s.Stride + s.PosAt); var at = new Vec(f[0], f[1], f[2]); if (!sieve[Spot(at)] || gone != null && gone.Contains(i)) continue;
                    for (int side = 0; side < 2; side++)
                    {
                        float x = side == 0 ? 1 : -1; int q = w.Find(new Vec(at.X * x, at.Y, at.Z)); for (int z = 0; z < 2 && q >= 0; z++, q = w.Alt[q])
                        {
                            List<float[]> l; if (!want.TryGetValue(q, out l) || l.Count >= 40) continue; float* n = (float*)(V + (long)i * s.Stride + s.NormalAt); float u, t; s.Uv(V + (long)i * s.Stride, out u, out t);
                            bool have = false; foreach (var o in l) if (Math.Abs(o[3] - u) + Math.Abs(o[4] - t) < 1e-4f && o[0] * n[0] * x + o[1] * n[1] + o[2] * n[2] > 0.999f) have = true; if (!have) l.Add(new[] { n[0] * x, n[1], n[2], u, t });
                        }
                    }
                }
            }
            return r;
        }

        static void Dress(Work w, Damage h, bool[] missing, List<Mesh> every, Func<Mesh, long> vertices)
        {
            var m = w.M; int T = m.IndexCount / 3; uint* ix = w.Ix; var todo = new HashSet<int>(); foreach (int v in h.Points) if (w.Weld[v] >= 0) todo.Add(v); foreach (int v in w.Back.Keys) if (w.Weld[v] >= 0) todo.Add(v); if (todo.Count == 0 || m.NormalAt < 0 && m.UvAt < 0) return;
            var own = new Dictionary<int, List<int>>(); var near = new HashSet<int>(); Func<int, bool> whole = t => !missing[t] && w.Weld[ix[3 * t]] >= 0 && w.Weld[ix[3 * t + 1]] >= 0 && w.Weld[ix[3 * t + 2]] >= 0;
            for (int t = 0; t < T; t++) if (whole(t)) for (int k = 0; k < 3; k++) { int v = (int)ix[3 * t + k]; if (!todo.Contains(v)) continue; List<int> l; if (!own.TryGetValue(v, out l)) own[v] = l = new List<int>(); l.Add(t); for (int q = 0; q < 3; q++) near.Add((int)ix[3 * t + q]); }
            var around = new Dictionary<int, List<int>>(); for (int t = 0; t < T; t++) if (whole(t)) for (int k = 0; k < 3; k++) { int v = (int)ix[3 * t + k]; if (!near.Contains(v)) continue; List<int> l; if (!around.TryGetValue(v, out l)) around[v] = l = new List<int>(); l.Add(t); }
            w.Like = Alike(w, own.Keys, every, vertices); var order = own.Keys.ToList(); var open = new HashSet<int>(order);
            while (open.Count > 0)
            {   // the point with the most finished neighbours comes first
                int pick = -1, most = -1; foreach (int v in open) { int c = 0, all = 0; foreach (int t in own[v]) for (int k = 0; k < 3; k++) { int o = (int)ix[3 * t + k]; if (o != v) { all++; if (!open.Contains(o)) c++; } } c = c * 100 + c * 99 / Math.Max(1, all); if (c > most) { most = c; pick = v; } }
                if (m.NormalAt >= 0) DressNormal(w, h, pick, own[pick], around, open); if (m.UvAt >= 0) DressUv(w, h, pick, own[pick], around, open); open.Remove(pick);
            }
            if (m.UvAt >= 0) foreach (int v in order) DressUv(w, h, v, own[v], around, new HashSet<int>());
        }

        public static float[] K = { 0.6f, 0.1f, 0.12f, 0.15f, 0.5f, 0.3f, 0.25f, -0.03f }; static Vec Unit(Vec a) { float l = a.Length; return l > 1e-12f ? new Vec(a.X / l, a.Y / l, a.Z / l) : new Vec(); }
        /// <summary>The data at this offset of a cut point, as far as it was left in the file.</summary>
        static IEnumerable<int[]> Left(Work w, Damage h, int v, int at, int size)
        {
            for (int i = 0; i < h.Cuts.Count; i++) { var c = h.Cuts[i]; if (c.First == v && at + size <= c.Left.Length) yield return new[] { i, at }; if (c.Last == v && c.Left.Length - (w.St - at) >= 0) yield return new[] { i, c.Left.Length - (w.St - at) }; }
        }
        static Vec FaceOf(Work w, int t) { Vec a = w.At[w.Weld[w.Ix[3 * t]]], b = w.At[w.Weld[w.Ix[3 * t + 1]]], c = w.At[w.Weld[w.Ix[3 * t + 2]]]; var n = Unit(Vec.Cross(b - a, c - a)); return w.Side < 0 ? new Vec(-n.X, -n.Y, -n.Z) : n; }

        /// <summary>
        /// Along an edge of a smooth surface the directions of both ends lean away equally: their sum is square to the
        /// edge. Directions stored at the same place, or at the mirrored place, are tried first.
        /// </summary>
        static void DressNormal(Work w, Damage h, int v, List<int> tris, Dictionary<int, List<int>> around, HashSet<int> open)
        {
            int p = w.Weld[v]; var at = w.At[p]; var mean = new Vec(); var ends = new List<int>(); float fits = 0;
            foreach (int t in tris)
            {
                int k = 0; while ((int)w.Ix[3 * t + k] != v) k++; int i = (int)w.Ix[3 * t + (k + 1) % 3], j = (int)w.Ix[3 * t + (k + 2) % 3]; Vec a = Unit(w.At[w.Weld[i]] - at), b = Unit(w.At[w.Weld[j]] - at), n = FaceOf(w, t);
                float ang = (float)Math.Acos(Math.Max(-1, Math.Min(1, Vec.Dot(a, b)))); if (n.Length < 0.5f) continue; mean += new Vec(n.X * ang, n.Y * ang, n.Z * ang); if (!open.Contains(i)) ends.Add(i); if (!open.Contains(j)) ends.Add(j); fits += ang;
            }
            if (fits <= 0) return; mean = Unit(mean); if (mean.Length < 0.5f) return;
            // some parts (glass, hair) store directions that do not follow the surface: there the neighbours tell more than the shape
            float trust = 0; var lean = new Vec(); int count = 0; foreach (int i in ends.Distinct()) { var f = new Vec(); foreach (int t in around[i]) f += FaceOf(w, t); f = Unit(f); if (f.Length < 0.5f) continue; trust += Math.Max(0, Vec.Dot(f, w.Norm(i))); lean += w.Norm(i); count++; }
            trust = count == 0 ? 1 : trust / count; trust = Math.Max(0, Math.Min(1, (trust - K[4]) / K[5])); lean = Unit(lean);
            Func<Vec, float> cost = n =>
            {
                float s = 0; int c = 0; foreach (int i in ends) { var e = Unit(w.At[w.Weld[i]] - at); var o = w.Norm(i); float d = Math.Abs(Vec.Dot(n + o, e)) * 0.5f; s += Math.Min(0.6f, d); c++; }
                float off = 1 - Vec.Dot(n, mean); return trust * ((c > 0 ? s / c : 0) + off * K[0]) + (1 - trust) * (1 - Vec.Dot(n, lean));
            };
            Vec best = trust > 0.5f ? mean : lean; float low = cost(best) + K[1]; Action<Vec, float> offer = (n, extra) => { if (!(n.Length > 0.9f && n.Length < 1.1f)) return; float c = cost(n) + extra; if (c < low) { low = c; best = n; } };
            offer(w.Norm(v), -K[2]); foreach (int o in w.Of[p]) if (o != v && !open.Contains(o)) offer(w.Norm(o), 0);
            if (Math.Abs(at.X) > 1e-4f) { int q = w.Find(new Vec(-at.X, at.Y, at.Z)); for (int z = 0; z < 2 && q >= 0; z++, q = w.Alt[q]) foreach (int o in w.Of[q]) if (!open.Contains(o)) { var n = w.Norm(o); offer(new Vec(-n.X, n.Y, n.Z), 0); } }
            foreach (int i in ends) offer(w.Norm(i), K[3]);
            List<float[]> like; if (w.Like.TryGetValue(v, out like)) foreach (var l in like) offer(new Vec(l[0], l[1], l[2]), K[7]);
            foreach (var l in Left(w, h, v, w.M.NormalAt, 12)) { var b = h.Cuts[l[0]].Left; var n = new Vec(BitConverter.ToSingle(b, l[1]), BitConverter.ToSingle(b, l[1] + 4), BitConverter.ToSingle(b, l[1] + 8)); if (Math.Abs(n.Length - 1) < 0.002f) offer(n, -K[6]); }
            var old = w.Norm(v); if (Vec.Dot(old, best) > 0.99995f) return;
            foreach (int o in w.NormCopies) { float* f = (float*)(w.V + (long)v * w.St + o); f[0] = best.X; f[1] = best.Y; f[2] = best.Z; }
        }

        /// <summary>Neighbouring triangles continue the picture evenly; the position they lead to decides between the stored ones.</summary>
        static void DressUv(Work w, Damage h, int v, List<int> tris, Dictionary<int, List<int>> around, HashSet<int> open)
        {
            var m = w.M; var at = w.At[w.Weld[v]]; double su = 0, sv = 0, sw = 0; float size = 0; var guess = new List<float[]>(); var seen = new HashSet<int>();
            foreach (int t in tris)
                for (int k = 0; k < 3; k++)
                {
                    int i = (int)w.Ix[3 * t + k]; if (i == v || open.Contains(i) || !seen.Add(i)) continue; float iu, iv; m.Uv(w.V + (long)i * w.St, out iu, out iv);
                    foreach (int o in around[i])
                    {
                        int a = (int)w.Ix[3 * o], b = (int)w.Ix[3 * o + 1], c = (int)w.Ix[3 * o + 2]; if (a == v || b == v || c == v || open.Contains(a) || open.Contains(b) || open.Contains(c)) continue;
                        // position in the plane of this triangle, carried over to its picture
                        Vec A = w.At[w.Weld[a]], e1 = w.At[w.Weld[b]] - A, e2 = w.At[w.Weld[c]] - A, d = at - A; double d11 = Vec.Dot(e1, e1), d12 = Vec.Dot(e1, e2), d22 = Vec.Dot(e2, e2), det = d11 * d22 - d12 * d12; if (!(det > 1e-6 * d11 * d22) || det <= 0) continue;
                        double p1 = Vec.Dot(d, e1), p2 = Vec.Dot(d, e2), x = (p1 * d22 - p2 * d12) / det, y = (p2 * d11 - p1 * d12) / det; float au, av, bu, bv, cu, cv; m.Uv(w.V + (long)a * w.St, out au, out av); m.Uv(w.V + (long)b * w.St, out bu, out bv); m.Uv(w.V + (long)c * w.St, out cu, out cv);
                        double pu = au + x * (bu - au) + y * (cu - au), pv = av + x * (bv - av) + y * (cv - av), far = Math.Abs(x) + Math.Abs(y) + Math.Abs(1 - x - y); double fold = 1 - Math.Min(0.95, 1 - Math.Max(0, (double)Vec.Dot(FaceOf(w, o), FaceOf(w, t)))); double g = fold / (far * far); int shared = 0; for (int q = 0; q < 3; q++) { int z = (int)w.Ix[3 * t + q]; if (z != v && (z == a || z == b || z == c)) shared++; } if (shared == 2) g *= 6;
                        guess.Add(new[] { (float)pu, (float)pv, (float)g }); size = Math.Max(size, (float)(Math.Abs(pu - iu) + Math.Abs(pv - iv)));
                    }
                }
            float ou, ov; m.Uv(w.V + (long)v * w.St, out ou, out ov); List<float[]> like; if (!w.Like.TryGetValue(v, out like)) like = new List<float[]>(); if (guess.Count == 0)
            {   // no surface to continue: at least stay near the neighbours
                if (seen.Count == 0) return; float bu0 = 0, bv0 = 0, low0 = float.MaxValue; foreach (int c in w.Of[w.Weld[v]]) { if (c != v && open.Contains(c)) continue; float cu, cv; m.Uv(w.V + (long)c * w.St, out cu, out cv); float s = 0; foreach (int i in seen) { float iu, iv; m.Uv(w.V + (long)i * w.St, out iu, out iv); s += Math.Abs(iu - cu) + Math.Abs(iv - cv); } if (s < low0 * 0.999f) { low0 = s; bu0 = cu; bv0 = cv; } }
                foreach (var c in like) { float s = 0; foreach (int i in seen) { float iu, iv; m.Uv(w.V + (long)i * w.St, out iu, out iv); s += Math.Abs(iu - c[3]) + Math.Abs(iv - c[4]); } if (s < low0 * 0.99f) { low0 = s; bu0 = c[3]; bv0 = c[4]; } }
                if (low0 < float.MaxValue) SetUv(m, w.V + (long)v * w.St, bu0, bv0); return;
            }
            // the middle one of the guesses, then the mean of those near it
            float mu = Middle(guess, 0), mv = Middle(guess, 1); size = Math.Max(size, 1e-5f); foreach (var g in guess) { double k = g[2] / (1 + 30 * (Math.Abs(g[0] - mu) + Math.Abs(g[1] - mv)) / size); su += g[0] * k; sv += g[1] * k; sw += k; }
            float wu = (float)(su / sw), wv = (float)(sv / sw), best = float.MaxValue, ru = wu, rv = wv;
            Action<float, float, float> offer = (u, q, extra) => { float e = Math.Abs(u - wu) + Math.Abs(q - wv) + extra * size; if (e < best) { best = e; ru = u; rv = q; } };
            offer(ou, ov, 0); foreach (int c in w.Of[w.Weld[v]]) if (c != v && !open.Contains(c)) { float cu, cv; m.Uv(w.V + (long)c * w.St, out cu, out cv); offer(cu, cv, 0.02f); }
            foreach (var l in Left(w, h, v, m.UvAt, m.UvHalf ? 4 : 8)) fixed (byte* b = h.Cuts[l[0]].Left) { float cu, cv; m.Uv(b + l[1] - m.UvAt, out cu, out cv); if (cu > -1000 && cu < 1000 && cv > -1000 && cv < 1000) offer(cu, cv, -0.05f); }
            foreach (var l in like) offer(l[3], l[4], 0.03f);
            if (best > size * 0.35f) { ru = wu; rv = wv; } if (ru != ou || rv != ov) SetUv(m, w.V + (long)v * w.St, ru, rv);
        }
        static float Middle(List<float[]> g, int k) { var o = g.OrderBy(x => x[k]).ToList(); double all = g.Sum(x => (double)x[2]), s = 0; foreach (var x in o) { s += x[2]; if (s >= all / 2) return x[k]; } return o[o.Count - 1][k]; }
    }
}
