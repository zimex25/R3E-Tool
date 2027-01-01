// The same shape is often stored with its triangles in the same order but with other point numbers (points are split differently where the
// texture has seams). The driver is one: nearly every car holds the same one. An undamaged one tells which points every triangle joins.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        static Dictionary<string, List<Donor>> orders;
        static Dictionary<string, List<Donor>> OrderList()
        {
            lock (donorGate)
            {
                if (orders != null) return orders; orders = new Dictionary<string, List<Donor>>(StringComparer.OrdinalIgnoreCase);
                using (var s = typeof(Archive).Assembly.GetManifestResourceStream("orders.txt")) if (s != null) using (var r = new StreamReader(s)) for (string l = r.ReadLine(); l != null; l = r.ReadLine())
                            {
                                var c = l.Split('\t'); if (c.Length < 7) continue; List<Donor> q; string k = c[0] + "|" + c[1]; if (!orders.TryGetValue(k, out q)) orders[k] = q = new List<Donor>(); q.Add(new Donor { File = c[2], At = long.Parse(c[3]), Verts = int.Parse(c[4]), Count = int.Parse(c[5]), Stride = int.Parse(c[6]) });
                            }
                return orders;
            }
        }

        void UseOrders(List<Mesh> todo)
        {
            if (NoDonors || Environment.GetEnvironmentVariable("NOORDER") != null) return; string full = System.IO.Path.GetFullPath(Path), low = full.ToLowerInvariant(); int cut = low.LastIndexOf("\\car_models\\", StringComparison.Ordinal); if (cut < 0) return; string root = full.Substring(0, cut + 12), here = full.Substring(cut + 12); var list = OrderList();
            foreach (var m in todo)
            {
                List<Donor> l; if (m.Harm == null || m.Own == null || !list.TryGetValue(here + "|" + m.VertexOffset, out l)) continue;
                foreach (var d in l)
                {
                    byte[] b; Fetch(root, new List<Donor> { d }); lock (donorGate) if (!donorData.TryGetValue(d.File + "|" + d.At, out b)) continue; if (b.Length == 0) continue;
                    if (!FromOrder(m, b, d)) continue; string from = d.File.Substring(0, d.File.IndexOf('.')); m.Note = m.Gaps + (m.Gaps == 1 ? " gap" : " gaps") + " rebuilt with the undamaged one in " + from.Substring(from.IndexOf('\\') + 1).Replace('\\', ' '); m.Harm = null; m.Exact = true; m.LostTriangles = m.Guessed = 0; break;
                }
            }
        }

        /// <summary>Which point of the damaged shape stands for a point of the whole one, by the triangles that both have. Null when they are not the same shape.</summary>
        static Dictionary<int, int>[] Pairing(uint* ix, bool[] gone, int N, uint* jx, int N2, int T, bool[] lost)
        {
            var votes = new Dictionary<int, int>[N2]; for (int t = 0; t < T; t++) if (!gone[t]) for (int k = 0; k < 3; k++) { uint v = ix[3 * t + k], w = jx[3 * t + k]; if (v >= N || w >= N2) continue; if (votes[w] == null) votes[w] = new Dictionary<int, int>(2); int c; votes[w].TryGetValue((int)v, out c); votes[w][(int)v] = c + 1; }
            double all = 0, one = 0; var back = new Dictionary<int, int>(); foreach (var d in votes) if (d != null) { int s = d.Values.Sum(); if (s < 2) continue; all += s; one += d.Values.Max(); } return all < 12 || one < all * 0.9 ? null : votes;
        }

        bool FromOrder(Mesh m, byte[] copy, Donor d)
        {
            int N = m.VertexCount, T = m.IndexCount / 3, st = m.Stride, N2 = d.Verts, s2 = d.Stride; if (d.Count != m.IndexCount) return false; byte* V = m.Own.Ptr; uint* ix = (uint*)(V + (long)N * st); var h = m.Harm;
            var gone = new bool[T + 1]; foreach (var r in h.Ranges) for (int t = r[0] / 3; t <= (r[1] - 1) / 3 && t < T; t++) gone[t] = true; var lost = new bool[N]; foreach (int v in h.Points) if (v >= 0 && v < N) lost[v] = true;
            fixed (byte* U0 = copy)
            {
                byte* U = U0; uint* jx = (uint*)(U + (long)N2 * s2); for (int i = 0; i < 3 * T; i++) if (jx[i] >= N2) return false; var pair = Pairing(ix, gone, N, jx, N2, T, lost); if (pair == null) return false;
                // point numbers for the lost triangles; numbers run on in the same order in both
                var to = new int[N2]; for (int w = 0; w < N2; w++) to[w] = pair[w] == null ? -1 : pair[w].OrderByDescending(q => q.Value).First().Key;
                var used = new bool[N]; foreach (int v in to) if (v >= 0) used[v] = true; for (int t = 0; t < T; t++) if (!gone[t]) for (int k = 0; k < 3; k++) if (ix[3 * t + k] < N) used[ix[3 * t + k]] = true;
                var left = new int[N2]; var right = new int[N2]; for (int w = 0, l = -1; w < N2; w++) { if (to[w] >= 0) l = w; left[w] = l; } for (int w = N2 - 1, l = -1; w >= 0; w--) { if (to[w] >= 0) l = w; right[w] = l; }
                Func<int, int> guess = w =>
                {
                    if (to[w] >= 0) return to[w]; int a = left[w], b = right[w]; int x = a < 0 ? -1 : to[a] + w - a, y = b < 0 ? -1 : to[b] - (b - w); if (x == y) return x >= 0 && x < N ? x : -1;
                    if (x >= 0 && x < N && !used[x]) return x; if (y >= 0 && y < N && !used[y]) return y; return x >= 0 && x < N ? x : y >= 0 && y < N ? y : -1;
                };
                var fresh = new int[N2]; for (int w = 0; w < N2; w++) fresh[w] = guess(w); int open = 0; var o = new uint[3 * T]; var none = new bool[T];
                for (int t = 0; t < T; t++) for (int k = 0; k < 3; k++) if (!gone[t]) o[3 * t + k] = ix[3 * t + k]; else { int v = fresh[jx[3 * t + k]]; if (v < 0) { none[t] = true; open++; v = 0; } o[3 * t + k] = (uint)v; }
                if (open > T * 0.02 + 3) return false;
                // every triangle has the size it has in the whole shape; a corner that breaks this is wrong, and so is a point most of whose triangles break it
                Func<int, int, float> far = (a, b) => (PosOf(V, m, a) - PosOf(V, m, b)).Length; Func<int, int, float> far2 = (a, b) => { float* f = (float*)(U + (long)a * s2 + m.PosAt), g = (float*)(U + (long)b * s2 + m.PosAt); return new Vec(f[0] - g[0], f[1] - g[1], f[2] - g[2]).Length; };
                var rate = new List<float>(); var size = new List<float>(); for (int t = 0; t < T; t++) if (!gone[t] && !none[t]) for (int k = 0; k < 3; k++) { int a = (int)o[3 * t + k], b = (int)o[3 * t + (k + 1) % 3]; if (a >= N || b >= N || lost[a] || lost[b]) continue; float e = far2((int)jx[3 * t + k], (int)jx[3 * t + (k + 1) % 3]); if (e > 1e-6f) { rate.Add(far(a, b) / e); size.Add(e); } }
                if (rate.Count < 36) return false; rate.Sort(); size.Sort(); float scale = rate[rate.Count / 2], tiny = size[size.Count / 2] * 0.35f; if (!(scale > 0.2f && scale < 5) || rate[rate.Count / 5] < scale * 0.8f || rate[rate.Count * 4 / 5] > scale * 1.25f) return false;
                Func<int, uint[], bool> off = (t, q) => { for (int k = 0; k < 3; k++) if (q[k] >= N) return true; for (int k = 0; k < 3; k++) { int a = (int)q[k], b = (int)q[(k + 1) % 3]; if (lost[a] || lost[b]) continue; float e = far2((int)jx[3 * t + k], (int)jx[3 * t + (k + 1) % 3]), g = far(a, b) / scale; if (!(Math.Abs(g - e) <= tiny + e * 0.35f)) return true; } return false; };
                // the other shape can really differ in places (the vents in the hood of the 911 GT3 R 2022). A point the file still has only counts as
                // broken when the surface here contradicts itself: most of its triangles lie across its own direction
                var torn = new bool[N]; var unsure = Doubtful(m); int front = unsure.Count == 0 ? N : unsure.Min(); if (m.NormalAt >= 0)
                {
                    var across = new int[N]; var any = new int[N]; for (int t = 0; t < T; t++) { if (gone[t]) continue; int a = (int)ix[3 * t], b = (int)ix[3 * t + 1], c = (int)ix[3 * t + 2]; if (a >= N || b >= N || c >= N || lost[a] || lost[b] || lost[c]) continue; Vec p = PosOf(V, m, a), n = Vec.Cross(PosOf(V, m, b) - p, PosOf(V, m, c) - p); float l = n.Length; if (!(l > 1e-12f)) continue; foreach (int v in new[] { a, b, c }) { float* z = (float*)(V + (long)v * st + m.NormalAt); any[v]++; if (Math.Abs(n.X * z[0] + n.Y * z[1] + n.Z * z[2]) < 0.4f * l) across[v]++; } }
                    for (int v = 0; v < N; v++) torn[v] = v >= front && any[v] > 0 && across[v] * 2 > any[v];
                }
                foreach (int v in unsure) torn[v] = true;
                for (int turn = 0; turn < 3; turn++)
                {
                    var bad = new int[N]; var all = new int[N]; int count = 0;
                    for (int t = 0; t < T; t++)
                    {
                        if (none[t]) continue; var q = new[] { o[3 * t], o[3 * t + 1], o[3 * t + 2] }; bool w = off(t, q); if (w) { var z = new uint[3]; bool can = true; for (int k = 0; k < 3; k++) { int v = fresh[jx[3 * t + k]]; if (v < 0) can = false; z[k] = (uint)Math.Max(0, v); } if (can && !off(t, z)) { for (int k = 0; k < 3; k++) o[3 * t + k] = z[k]; q = z; w = false; } }
                        if (w) count++; for (int k = 0; k < 3; k++) if (q[k] < N) { all[q[k]]++; if (w) bad[q[k]]++; }
                    }
                    if (count == 0) break; int more = 0; for (int v = 0; v < N; v++) if (!lost[v] && torn[v] && bad[v] > 0 && bad[v] * 3 >= all[v] * 2) { lost[v] = true; more++; } if (more == 0) break;
                }
                // points that are lost: from the whole shape, laid over with the points around them
                var twin = new int[N]; for (int i = 0; i < N; i++) twin[i] = -1; for (int t = 0; t < T; t++) if (!none[t]) for (int k = 0; k < 3; k++) if (o[3 * t + k] < N) twin[o[3 * t + k]] = (int)jx[3 * t + k];
                int bones = -1; if (m.BoneAt >= 0) bones = m.BoneAt; var todo = Enumerable.Range(0, N).Where(i => lost[i] && twin[i] >= 0).ToList(); if (todo.Count > N * 0.3) return false; var know = Enumerable.Range(0, N).Where(i => !lost[i] && twin[i] >= 0 && !h.Maybe.Contains(i)).ToArray(); if (know.Length < 24) return false;
                Func<int, Vec> P2 = w => { float* f = (float*)(U + (long)w * s2 + m.PosAt); return new Vec(f[0], f[1], f[2]); }; var put = new List<KeyValuePair<int, byte[]>>();
                foreach (int v in todo)
                {
                    var c = P2(twin[v]); var close = know.OrderBy(i => (P2(twin[i]) - c).Length).Take(24).ToList(); double[,] a = new double[4, 7]; foreach (int i in close) { var q = P2(twin[i]) - c; var z = PosOf(V, m, i); double w = 1 / (q.Length + 1e-3); double[] x = { q.X, q.Y, q.Z, 1 }, y = { z.X, z.Y, z.Z }; for (int r = 0; r < 4; r++) { for (int e = 0; e < 4; e++) a[r, e] += w * x[r] * x[e]; for (int e = 0; e < 3; e++) a[r, 4 + e] += w * x[r] * y[e]; } }
                    for (int r = 0; r < 3; r++) { double e = 1e-4 * (a[0, 0] + a[1, 1] + a[2, 2]) + 1e-12; a[r, r] += e; a[r, 4 + r] += e; } var M = Solve(a, 4, 3); if (M == null) return false;
                    var b = new byte[st]; fixed (byte* B = b)
                    {
                        NativeBuffer.Copy(V + (long)close[0] * st, B, st); float* f = (float*)(B + m.PosAt); f[0] = (float)M[3]; f[1] = (float)M[7]; f[2] = (float)M[11];
                        // directions and texture places from the nearest point that has the same ones in the whole shape
                        int src = close.OrderBy(i => { float* n1 = (float*)(U + (long)twin[i] * s2 + 12), n2 = (float*)(U + (long)twin[v] * s2 + 12); return m.NormalAt == 12 ? Math.Abs(n1[0] - n2[0]) + Math.Abs(n1[1] - n2[1]) + Math.Abs(n1[2] - n2[2]) : 0; }).First(); foreach (int u in m.Units) NativeBuffer.Copy(V + (long)src * st + u, B + u, 12);
                        if (s2 == st) { if (m.UvAt >= 0) NativeBuffer.Copy(U + (long)twin[v] * s2 + m.UvAt, B + m.UvAt, m.UvHalf ? 4 : 8); if (bones >= 0) NativeBuffer.Copy(U + (long)twin[v] * s2 + bones, B + bones, 8); }
                    }
                    put.Add(new KeyValuePair<int, byte[]>(v, b));
                }
                var place = new Dictionary<int, Vec>(); foreach (var q in put) fixed (byte* B = q.Value) { float* f = (float*)(B + m.PosAt); place[q.Key] = new Vec(f[0], f[1], f[2]); }
                Func<uint, Vec> at = v => { Vec z; return place.TryGetValue((int)v, out z) ? z : PosOf(V, m, (int)v); }; int left3 = 0;
                for (int t = 0; t < T; t++) { if (none[t]) { left3++; continue; } for (int k = 0; k < 3; k++) { uint a = o[3 * t + k], b = o[3 * t + (k + 1) % 3]; if (a >= N || b >= N) { left3++; none[t] = true; break; } float e = far2((int)jx[3 * t + k], (int)jx[3 * t + (k + 1) % 3]), g = (at(a) - at(b)).Length / scale; if (!(Math.Abs(g - e) <= 1.5f * tiny + e * 0.5f)) { left3++; break; } } }
                if (Environment.GetEnvironmentVariable("R3E_TRACE") != null) Console.Error.WriteLine("order " + m.Name + " from " + d.File + ": scale " + scale + ", points made " + put.Count + ", triangles off " + left3 + " of " + T);
                if (left3 > T * 0.01 + 2) return false;
                foreach (var q in put) fixed (byte* B = q.Value) NativeBuffer.Copy(B, V + (long)q.Key * st, st);
                int k2 = 0; for (int t = 0; t < T; t++) { if (none[t] || lost[o[3 * t]] && twin[o[3 * t]] < 0) continue; for (int k = 0; k < 3; k++) ix[3 * k2 + k] = o[3 * t + k]; k2++; } m.IndexCount = 3 * k2; return true;
            }
        }

        /// <summary>One byte per triangle: which corners it shares with the one before. Does not depend on the point numbers. 255: the triangle is lost.</summary>
        static byte[] Pattern(uint* ix, int T, bool[] gone)
        {
            var s = new byte[T]; for (int t = 0; t < T; t++)
            {
                if (gone != null && (gone[t] || t > 0 && gone[t - 1])) { s[t] = 255; continue; } if (t == 0) continue; int h = 0; for (int a = 0; a < 3; a++) for (int b = 0; b < 3; b++) if (ix[3 * t + a] == ix[3 * t - 3 + b]) h |= 1 << (a * 3 + b); s[t] = (byte)(h % 251);
            }
            return s;
        }

        /// <summary>First step of the search for shapes with the same order of triangles: the patterns of every n-th car file.</summary>
        public static void OrderPatterns(string carModels, int part, int parts, string output, Action<string> say)
        {
            carModels = carModels.TrimEnd('\\'); var files = Directory.GetFiles(carModels, "*_template.kluns.public", SearchOption.AllDirectories).Where(f => !f.Contains("simulation")).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList(); rawOpen = true;
            using (var o = new BinaryWriter(File.Create(output))) for (int i = part; i < files.Count; i += parts) try
                    {
                        using (var x = Open(files[i])) foreach (var m in x.Meshes)
                            {
                                int v, c; x.Stored(m, out v, out c); if (!m.Intact || c < 60 || m.NormalAt != 12 || m.PosAt != 0 || m.Gaps > 0 && m.Harm == null) continue; int T = m.IndexCount / 3; bool[] gone = null;
                                if (m.Gaps > 0) { gone = new bool[T + 1]; foreach (var r in m.Harm.Ranges) for (int t = r[0] / 3; t <= (r[1] - 1) / 3 && t < T; t++) gone[t] = true; }
                                var s = Pattern(x.IndexData(m), T, gone); o.Write(files[i].Substring(carModels.Length + 1)); o.Write(m.VertexOffset); o.Write(m.VertexCount); o.Write(m.IndexCount); o.Write(m.Stride); o.Write(m.Gaps > 0); o.Write(s);
                            }
                    }
                    catch (Exception e) { say(files[i] + " " + e.Message); }
            rawOpen = false;
        }

        /// <summary>Second step: finds the undamaged shapes for the damaged ones and writes the list.</summary>
        public static void FindOrders(string[] patterns, string output, Action<string> say)
        {
            var whole = new Dictionary<int, List<KeyValuePair<Donor, byte[]>>>(); var hurt = new List<KeyValuePair<Donor, byte[]>>();
            foreach (string f in patterns) using (var r = new BinaryReader(File.OpenRead(f))) while (r.BaseStream.Position < r.BaseStream.Length)
                    {
                        var d = new Donor { File = r.ReadString(), At = r.ReadInt64(), Verts = r.ReadInt32(), Count = r.ReadInt32(), Stride = r.ReadInt32() }; bool bad = r.ReadBoolean(); var s = r.ReadBytes(d.Count / 3); var q = new KeyValuePair<Donor, byte[]>(d, s); if (bad) { hurt.Add(q); continue; }
                        List<KeyValuePair<Donor, byte[]>> l; if (!whole.TryGetValue(d.Count, out l)) whole[d.Count] = l = new List<KeyValuePair<Donor, byte[]>>(); l.Add(q);
                    }
            var sb = new List<string>(); int hits = 0;
            foreach (var h in hurt)
            {
                List<KeyValuePair<Donor, byte[]>> l; if (!whole.TryGetValue(h.Key.Count, out l)) continue; int n = 0; var s = h.Value;
                foreach (var q in l.Where(z => Math.Abs(z.Key.Verts - h.Key.Verts) <= h.Key.Verts * 0.25).OrderBy(z => z.Key.Stride == h.Key.Stride ? 0 : 1).ThenBy(z => Math.Abs(z.Key.Verts - h.Key.Verts)).ThenBy(z => z.Key.File, StringComparer.Ordinal))
                {
                    int same = 0, all = 0, kinds = 0; var seen = new bool[256]; for (int t = 0; t < s.Length; t++) { if (s[t] == 255) continue; all++; if (s[t] == q.Value[t]) same++; if (!seen[s[t]]) { seen[s[t]] = true; kinds++; } }
                    if (all < 12 || all < s.Length * 0.3 || kinds < 4 || same < all * 0.93) continue; var d = q.Key; sb.Add(h.Key.File + "\t" + h.Key.At + "\t" + d.File + "\t" + d.At + "\t" + d.Verts + "\t" + d.Count + "\t" + d.Stride); if (++n == 2) break;
                }
                if (n > 0) hits++;
            }
            sb.Sort(StringComparer.Ordinal); File.WriteAllLines(output, sb); say(hurt.Count + " damaged, " + hits + " have an undamaged one with the same order");
        }
    }
}