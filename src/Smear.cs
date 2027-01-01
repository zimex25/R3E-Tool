using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
    /// <summary>
    /// Triangles the tool adds to close a hole can join two surfaces that lie far apart in the picture (a painted door and the black panel behind it).
    /// The whole picture between the two places would be squeezed into that small triangle. The odd corner gets a point of its own there,
    /// with the picture going on from the surface beside it.
    /// </summary>
    public sealed unsafe partial class Archive
    {
        static long Key3(uint a, uint b, uint c) { uint t; if (a > b) { t = a; a = b; b = t; } if (b > c) { t = b; b = c; c = t; } if (a > b) { t = a; a = b; b = t; } return ((long)a << 42) | ((long)b << 21) | c; }

        Dictionary<Mesh, HashSet<long>> Before()
        {
            var r = new Dictionary<Mesh, HashSet<long>>(); if (Environment.GetEnvironmentVariable("NOSMEAR") != null) return r;
            foreach (var m in Meshes) { if (m == null || !m.Intact || m.Own == null || m.UvAt < 0 || m.Home != null && m.Home != this || m.VertexCount > 2000000) continue; uint* ix = IndexData(m); var h = new HashSet<long>(); for (int t = 0; t < m.IndexCount / 3; t++) h.Add(Key3(ix[3 * t], ix[3 * t + 1], ix[3 * t + 2])); r[m] = h; }
            return r;
        }

        void Smears(Dictionary<Mesh, HashSet<long>> was)
        {
            // an added triangle that lies on the surface of a neighbour part is not a closed hole: both would fight for the same place
            var seen = new HashSet<Mesh>();
            foreach (var mo in Models)
            {
                var flat = new List<Mesh>(); foreach (var p in mo.Parts) { var m = mo.Meshes[p.Shape]; if (m == null || !m.Intact || m.Helper) continue; var w = mo.World(p.Node); if (Math.Abs(w[0] - 1) + Math.Abs(w[5] - 1) + Math.Abs(w[10] - 1) + Math.Abs(w[3]) + Math.Abs(w[7]) + Math.Abs(w[11]) < 1e-3 && !flat.Contains(m)) flat.Add(m); }
                foreach (var m in flat) { HashSet<long> old; if (was.TryGetValue(m, out old) && m.Own != null && seen.Add(m)) try { Doubled(m, old, flat); } catch (Exception) { } }
            }
            foreach (var kv in was) if (kv.Key.Intact && kv.Key.Own != null) try { Smear(kv.Key, kv.Value); } catch (Exception) { }
        }

        void Doubled(Mesh m, HashSet<long> old, List<Mesh> flat)
        {
            byte* V = VertexData(m); uint* ix = IndexData(m); int T = m.IndexCount / 3, st = m.Stride; if (m.Whole && T <= m.Stored + 2) return; var gone = new HashSet<int>(); Func<uint, Vec> P = v => { float* f = (float*)(V + (long)v * st + m.PosAt); return new Vec(f[0], f[1], f[2]); };
            for (int t = 0; t < T; t++)
            {
                uint a = ix[3 * t], b = ix[3 * t + 1], c = ix[3 * t + 2]; if (old.Contains(Key3(a, b, c))) continue; Vec A = P(a), B = P(b), C = P(c), mid = Times(A + B + C, 1 / 3f); var at = new[] { mid, Times(mid + A, 0.5f), Times(mid + B, 0.5f), Times(mid + C, 0.5f) };
                bool pane = Bare(m).Contains("glass"); foreach (var o in flat) if (o != m && !(pane && Bare(o).Contains("glass")) && at.Count(q => Covered(o, q, 0.0012f)) >= 3) { gone.Add(t); break; }
            }
            if (gone.Count == 0) return; int w = 0; for (int t = 0; t < T; t++) { if (gone.Contains(t)) continue; if (w != t) { ix[3 * w] = ix[3 * t]; ix[3 * w + 1] = ix[3 * t + 1]; ix[3 * w + 2] = ix[3 * t + 2]; } w++; }
            m.IndexCount = 3 * w; m.Note = (string.IsNullOrEmpty(m.Note) ? "" : m.Note + ", ") + gone.Count + " added triangles left out where a neighbour part already closes the place";
        }

        void Smear(Mesh m, HashSet<long> old)
        {
            if (m.Whole && m.Exact) return; byte* V = VertexData(m); uint* ix = IndexData(m); int T = m.IndexCount / 3, N = m.VertexCount, st = m.Stride; if (N > 2000000) return;
            var news = new List<int>(); for (int t = 0; t < T; t++) if (!old.Contains(Key3(ix[3 * t], ix[3 * t + 1], ix[3 * t + 2]))) news.Add(t); if (news.Count == 0) return;
            Func<uint, Vec> P = v => { float* f = (float*)(V + (long)v * st + m.PosAt); return new Vec(f[0], f[1], f[2]); };
            Func<uint, float[]> U = v => { float a, b; m.Uv(V + (long)v * st, out a, out b); return new[] { a, b }; };
            Func<uint, uint, double> rate = (a, b) => { float d = (P(a) - P(b)).Length; if (!(d > 1e-6f)) return 0; var x = U(a); var y = U(b); double p = x[0] - y[0], q = x[1] - y[1]; return Math.Sqrt(p * p + q * q) / d; };
            var fresh = new HashSet<int>(news); var usual = new List<double>(); for (int t = 0; t < T; t += Math.Max(1, T / 2000)) if (!fresh.Contains(t)) { double r = Math.Max(rate(ix[3 * t], ix[3 * t + 1]), Math.Max(rate(ix[3 * t + 1], ix[3 * t + 2]), rate(ix[3 * t + 2], ix[3 * t]))); if (r > 0) usual.Add(r); }
            if (usual.Count < 20) return; usual.Sort(); double mid = usual[usual.Count / 2], lim = Math.Max(usual[(int)(usual.Count * 0.97)] * 1.5, 6 * mid);
            Func<uint, uint, bool> apart = (a, b) => { var x = U(a); var y = U(b); return rate(a, b) > lim && Math.Abs(x[0] - y[0]) + Math.Abs(x[1] - y[1]) > 0.02; };
            var todo = news.Where(t => apart(ix[3 * t], ix[3 * t + 1]) || apart(ix[3 * t + 1], ix[3 * t + 2]) || apart(ix[3 * t + 2], ix[3 * t])).ToList(); if (todo.Count == 0) return;
            var need = new HashSet<uint>(); foreach (int t in todo) for (int k = 0; k < 3; k++) need.Add(ix[3 * t + k]); var round = new Dictionary<uint, List<int>>();
            for (int t = 0; t < T; t++) if (!fresh.Contains(t)) for (int k = 0; k < 3; k++) if (need.Contains(ix[3 * t + k])) { List<int> l; if (!round.TryGetValue(ix[3 * t + k], out l)) round[ix[3 * t + k]] = l = new List<int>(); l.Add(t); }
            var made = new List<KeyValuePair<uint, float[]>>(); var known = new Dictionary<string, uint>();
            Func<uint, uint, uint, float[]> carry = (a, b, x) =>
            {   // the picture of the surface beside the edge a-b, carried on to the point x
                var q = P(x); float[] best = null; double low = double.MaxValue; var ua = U(a);
                foreach (uint c in new[] { a, b }) { List<int> l; if (!round.TryGetValue(c, out l)) continue; foreach (int t in l)
                {
                    uint i = ix[3 * t], j = ix[3 * t + 1], k = ix[3 * t + 2]; Vec A = P(i), e1 = P(j) - A, e2 = P(k) - A, d = q - A; double d11 = Vec.Dot(e1, e1), d12 = Vec.Dot(e1, e2), d22 = Vec.Dot(e2, e2), g = d11 * d22 - d12 * d12; if (!(g > 1e-6 * d11 * d22) || apart(i, j) || apart(j, k) || apart(k, i) || apart(c, a)) continue;
                    double r1 = Vec.Dot(d, e1), r2 = Vec.Dot(d, e2), s = (d22 * r1 - d12 * r2) / g, w = (d11 * r2 - d12 * r1) / g; var ui = U(i); var uj = U(j); var uk = U(k);
                    bool both = (i == a || j == a || k == a) && (i == b || j == b || k == b); double score = (both ? 0 : 10) + Math.Abs(s) + Math.Abs(w); if (score >= low) continue;
                    var r = new[] { (float)(ui[0] + s * (uj[0] - ui[0]) + w * (uk[0] - ui[0])), (float)(ui[1] + s * (uj[1] - ui[1]) + w * (uk[1] - ui[1])) };
                    double far = Math.Sqrt((r[0] - ua[0]) * (r[0] - ua[0]) + (r[1] - ua[1]) * (r[1] - ua[1])); if (far > Math.Min(lim, 4 * mid) * (q - P(a)).Length) continue; low = score; best = r;
                } }
                return best ?? ua;
            };
            Func<uint, float[], uint> point = (v, uv) => { string key = v + "|" + Math.Round(uv[0] * 2000) + "|" + Math.Round(uv[1] * 2000); uint n; if (known.TryGetValue(key, out n)) return n; n = (uint)(N + made.Count); made.Add(new KeyValuePair<uint, float[]>(v, uv)); known[key] = n; return n; };
            var change = new Dictionary<int, uint[]>();
            foreach (int t in todo)
            {
                var c = new[] { ix[3 * t], ix[3 * t + 1], ix[3 * t + 2] }; int keep = -1; double low = double.MaxValue; for (int k = 0; k < 3; k++) if (!apart(c[k], c[(k + 1) % 3])) { double r = -(P(c[k]) - P(c[(k + 1) % 3])).Length; if (r < low) { low = r; keep = k; } }
                if (keep >= 0) { int a = keep, b = (keep + 1) % 3, o = (keep + 2) % 3; c[o] = point(c[o], carry(c[a], c[b], c[o])); }
                else { var u0 = U(c[0]); uint c0 = c[0]; for (int k = 1; k < 3; k++) c[k] = point(c[k], carry(c0, c0, c[k])); }
                change[t] = c;
            }
            long vb = (long)N * st, nb = (long)made.Count * st; var own = new NativeBuffer(vb + nb + 4L * m.IndexCount); NativeBuffer.Copy(V, own.Ptr, vb);
            for (int k = 0; k < made.Count; k++) { byte* to = own.Ptr + vb + (long)k * st; NativeBuffer.Copy(V + (long)made[k].Key * st, to, st); SetUv(m, to, made[k].Value[0], made[k].Value[1]); }
            NativeBuffer.Copy((byte*)ix, own.Ptr + vb + nb, 4L * m.IndexCount); uint* o2 = (uint*)(own.Ptr + vb + nb); foreach (var kv in change) for (int k = 0; k < 3; k++) o2[3 * kv.Key + k] = kv.Value[k];
            m.Own.Dispose(); m.Own = own; m.VertexCount = N + made.Count; m.Note = (string.IsNullOrEmpty(m.Note) ? "" : m.Note + ", ") + todo.Count + " added triangles painted like the surface beside them";
        }
    }
}