// The same shape is often stored in several files of the game. When one of them is damaged, an undamaged one can complete it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        sealed class Donor { public string File; public long At; public int Verts, Count, Stride; }
        static Dictionary<string, List<Donor>> donors; static readonly object donorGate = new object();
        static readonly Dictionary<string, byte[]> donorData = new Dictionary<string, byte[]>(); static readonly List<string> donorAge = new List<string>();
        internal static bool NoDonors;

        /// <summary>Where undamaged copies are, by number of points, number of corners and size of a point. Made by "r3e twins".</summary>
        static Dictionary<string, List<Donor>> Donors()
        {
            lock (donorGate)
            {
                if (donors != null) return donors; donors = new Dictionary<string, List<Donor>>();
                using (var s = typeof(Archive).Assembly.GetManifestResourceStream("twins.txt"))
                    if (s != null) using (var r = new StreamReader(s))
                            for (string l = r.ReadLine(); l != null; l = r.ReadLine())
                            {
                                var c = l.Split('\t'); if (c.Length < 6) continue; var d = new Donor { File = c[0], At = long.Parse(c[1]), Verts = int.Parse(c[2]), Count = int.Parse(c[3]), Stride = int.Parse(c[4]) };
                                string k = d.Verts + "/" + d.Count + "/" + d.Stride; List<Donor> q; if (!donors.TryGetValue(k, out q)) donors[k] = q = new List<Donor>(); q.Add(d);
                            }
                return donors;
            }
        }

        /// <summary>Corner count as it was before lost triangles were taken out.</summary>
        internal void Stored(Mesh m, out int verts, out int count) { verts = I32(m.VertexOffset - 12); count = I32(m.VertexOffset - 8); }

        /// <summary>Points and corners of the copies; every file is opened once. A file that changed since the list was made is skipped.</summary>
        static void Fetch(string root, List<Donor> want)
        {
            foreach (var g in want.GroupBy(d => d.File))
            {
                List<Donor> need; lock (donorGate) need = g.Where(d => !donorData.ContainsKey(d.File + "|" + d.At)).ToList(); if (need.Count == 0) continue; string path = System.IO.Path.Combine(root, g.Key); if (!File.Exists(path)) continue;
                try
                {
                    using (var data = Load(path))
                        foreach (var d in need)
                        {
                            long size = (long)d.Verts * d.Stride + 4L * d.Count; byte[] b = new byte[0]; int* h = (int*)(data.Ptr + d.At - 20);
                            if (d.At > 20 && d.At + size <= data.Length && h[0] == d.Stride && h[2] == d.Verts && h[3] == d.Count) b = data.Slice(d.At, (int)size);
                            lock (donorGate) { string k = d.File + "|" + d.At; donorData[k] = b; donorAge.Add(k); while (donorAge.Count > 1 && donorData.Values.Sum(x => (long)x.Length) > 40000000) { donorData.Remove(donorAge[0]); donorAge.RemoveAt(0); } }
                        }
                }
                catch (Exception) { }
            }
        }

        /// <summary>Completes damaged shapes from undamaged copies. Shapes that are completely repaired lose their damage report.</summary>
        void UseTwins(List<Mesh> todo)
        {
            if (NoDonors) return; string full = System.IO.Path.GetFullPath(Path), low = full.ToLowerInvariant(); int cut = low.LastIndexOf("\\car_models\\", StringComparison.Ordinal); if (cut < 0) return;
            string root = full.Substring(0, cut + 12), here = full.Substring(cut + 12); var table = Donors(); var jobs = new List<KeyValuePair<Mesh, Donor>>();
            foreach (var m in todo)
            {
                List<Donor> l; if (!table.TryGetValue(m.VertexCount + "/" + m.IndexCount + "/" + m.Stride, out l)) continue;
                foreach (var d in l.OrderBy(x => string.Equals(x.File, here, StringComparison.OrdinalIgnoreCase) ? 0 : 1).Take(4)) if (!(d.At == m.VertexOffset && string.Equals(d.File, here, StringComparison.OrdinalIgnoreCase))) jobs.Add(new KeyValuePair<Mesh, Donor>(m, d));
            }
            foreach (var g in jobs.GroupBy(j => j.Value.File).OrderBy(g => string.Equals(g.Key, here, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenByDescending(g => g.Count()))
            {
                var open = g.Where(j => j.Key.Harm != null && !j.Key.Harm.Listed).ToList(); if (open.Count == 0) continue; Fetch(root, open.Select(j => j.Value).ToList());
                foreach (var j in open)
                {
                    byte[] b; lock (donorGate) if (!donorData.TryGetValue(j.Value.File + "|" + j.Value.At, out b)) continue; if (b.Length == 0 || j.Key.Harm == null || j.Key.Harm.Listed) continue;
                    if (Complete(j.Key, b)) { j.Key.Exact = true; string from = j.Value.File.Substring(0, j.Value.File.IndexOf('.')); int k = from.IndexOf('\\'); j.Key.Note = j.Key.Gaps + (j.Key.Gaps == 1 ? " gap" : " gaps") + " rebuilt from an undamaged copy in " + from.Substring(k + 1).Replace('\\', ' '); j.Key.Harm = null; j.Key.LostTriangles = j.Key.Guessed = 0; }
                }
            }
        }

        static double[] Solve(double[,] a, int n, int rhs)
        {   // a: n x (n + rhs)
            for (int c = 0; c < n; c++)
            {
                int p = c; for (int r = c + 1; r < n; r++) if (Math.Abs(a[r, c]) > Math.Abs(a[p, c])) p = r; if (Math.Abs(a[p, c]) < 1e-14) return null;
                if (p != c) for (int k = 0; k < n + rhs; k++) { double t = a[c, k]; a[c, k] = a[p, k]; a[p, k] = t; }
                for (int r = 0; r < n; r++) { if (r == c) continue; double f = a[r, c] / a[c, c]; if (f != 0) for (int k = c; k < n + rhs; k++) a[r, k] -= f * a[c, k]; }
            }
            var x = new double[n * rhs]; for (int r = 0; r < n; r++) for (int k = 0; k < rhs; k++) x[k * n + r] = a[r, n + k] / a[r, r]; return x;
        }

        /// <summary>Best matrix from the copy to the shape for a set of points (affine: turned, mirrored and stretched copies fit too); null when they do not fit.</summary>
        static double[] Affine(byte* V, byte* U, Mesh m, List<int> on, out List<int> fits, double tol)
        {
            fits = on; double[] best = null; var use = on; 
            // flat or thin pieces have no unique matrix: a little weight on "unchanged" or "mirrored" directions decides
            for (int go = 0; go < 8; go++)
            {
                if (use.Count < 4) return null; double cx = 0, cy = 0, cz = 0, dx = 0, dy = 0, dz = 0; foreach (int i in use) { Vec u = PosOf(U, m, i), v = PosOf(V, m, i); cx += u.X; cy += u.Y; cz += u.Z; dx += v.X; dy += v.Y; dz += v.Z; } int n = use.Count; cx /= n; cy /= n; cz /= n; dx /= n; dy /= n; dz /= n;
                var a = new double[3, 6]; foreach (int i in use) { Vec u = PosOf(U, m, i), v = PosOf(V, m, i); double[] p = { u.X - cx, u.Y - cy, u.Z - cz }, q = { v.X - dx, v.Y - dy, v.Z - dz }; for (int r = 0; r < 3; r++) { for (int c = 0; c < 3; c++) { a[r, c] += p[r] * p[c]; a[r, 3 + c] += p[r] * q[c]; } } }
                double size = a[0, 0] + a[1, 1] + a[2, 2]; if (size < 1e-12) return null; double e = size * 1e-9; double mx = a[0, 3] < 0 && Math.Abs(a[0, 3]) > 0.5 * a[0, 0] ? -1 : 1, my = a[1, 4] < 0 && Math.Abs(a[1, 4]) > 0.5 * a[1, 1] ? -1 : 1, mz = a[2, 5] < 0 && Math.Abs(a[2, 5]) > 0.5 * a[2, 2] ? -1 : 1; a[0, 0] += e; a[1, 1] += e; a[2, 2] += e; a[0, 3] += e * mx; a[1, 4] += e * my; a[2, 5] += e * mz;
                var x = Solve(a, 3, 3); if (x == null) return null; var M = new double[12]; for (int k = 0; k < 3; k++) { for (int c = 0; c < 3; c++) M[4 * k + c] = x[3 * k + c]; M[4 * k + 3] = (k == 0 ? dx : k == 1 ? dy : dz) - M[4 * k] * cx - M[4 * k + 1] * cy - M[4 * k + 2] * cz; }
                best = M; var off = on.Select(i => new KeyValuePair<int, double>(i, (Map(M, PosOf(U, m, i)) - PosOf(V, m, i)).Length)).ToList(); fits = off.Where(o => o.Value <= tol).Select(o => o.Key).ToList();
                if (fits.Count >= on.Count * 0.97) { if (go > 0 || fits.Count == on.Count) return best; use = fits; continue; }
                // drop the worst ones and try again
                var sorted = off.OrderBy(o => o.Value).ToList(); use = sorted.Take(Math.Max(4, Math.Max(fits.Count, (int)(use.Count * 0.8)))).Select(o => o.Key).ToList();
            }
            return fits.Count >= on.Count * 0.8 ? best : null;
        }
        static Vec Map(double[] M, Vec p) { return new Vec((float)(M[0] * p.X + M[1] * p.Y + M[2] * p.Z + M[3]), (float)(M[4] * p.X + M[5] * p.Y + M[6] * p.Z + M[7]), (float)(M[8] * p.X + M[9] * p.Y + M[10] * p.Z + M[11])); }

        bool Complete(Mesh m, byte[] copy)
        {
            var h = m.Harm; int N = m.VertexCount, C = m.IndexCount, st = m.Stride; byte* V = m.Own.Ptr; uint* ix = (uint*)(V + (long)N * st);
            fixed (byte* U = copy)
            {
                uint* jx = (uint*)(U + (long)N * st); for (int i = 0; i < C; i++) if (jx[i] >= N) return false;
                // the same corners in the same order, or turned over for a mirrored part
                var gone = new bool[C / 3 + 1]; foreach (var r in h.Ranges) for (int t = r[0] / 3; t <= (r[1] - 1) / 3 && t < gone.Length; t++) gone[t] = true;
                int seen = 0; var same = new int[3]; var turn = new[] { new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 2, 1, 0 } };
                for (int t = 0; t < C / 3; t++) { if (gone[t]) continue; seen++; for (int o = 0; o < 3; o++) if (ix[3 * t] == jx[3 * t + turn[o][0]] && ix[3 * t + 1] == jx[3 * t + turn[o][1]] && ix[3 * t + 2] == jx[3 * t + turn[o][2]]) same[o]++; }
                int way = Enumerable.Range(0, 3).OrderByDescending(o => same[o]).First(); if (seen < 8 || same[way] < seen * 0.6) return false;
                if (same[way] >= seen * 0.998 && h.Ranges.Count > 0)
                {   // the list of triangles is the same for sure, even when the points stand in another pose
                    for (int t = 0; t < C / 3; t++) if (gone[t]) for (int k = 0; k < 3; k++) ix[3 * t + k] = jx[3 * t + turn[way][k]]; h.Ranges.Clear(); h.Listed = true;
                }
                var doubt = new HashSet<int>(h.Points); foreach (int v in h.Maybe) doubt.Add(v); foreach (var c in h.Copies) for (int v = c[0]; v < c[1]; v++) doubt.Add(v);
                // every piece that hangs together may have moved by itself (wiper arm and blade)
                var up = Enumerable.Range(0, N).ToArray(); Func<int, int> root = x => { while (up[x] != x) x = up[x] = up[up[x]]; return x; }; for (int t = 0; t < C / 3; t++) { int a = root((int)jx[3 * t]), b = root((int)jx[3 * t + 1]); up[b] = a; b = root((int)jx[3 * t + 2]); up[b] = root(a); }
                var place = new Dictionary<string, int>(); for (int i = 0; i < N; i++) { float* f = (float*)(U + (long)i * st + m.PosAt); string k = f[0].ToString("R") + f[1].ToString("R") + f[2].ToString("R"); int o; if (place.TryGetValue(k, out o)) up[root(i)] = root(o); else place[k] = i; }
                double size = m.Sphere == null ? 1 : Math.Max(0.02, m.Sphere[3]), tol = Math.Min(0.0015, Math.Max(2e-5, size * 0.0006));
                var all = Enumerable.Range(0, N).Where(i => !doubt.Contains(i)).ToList(); List<int> fits; var whole = Affine(V, U, m, all, out fits, tol); var mine = new Dictionary<int, double[]>(); var members = Enumerable.Range(0, N).GroupBy(root).ToDictionary(g => g.Key, g => g.ToList());
                bool one = whole != null && fits.Count >= all.Count * 0.97;
                if (!one)
                {
                    foreach (var g in members) { var known = g.Value.Where(i => !doubt.Contains(i)).ToList(); List<int> f2; var M = known.Count < 6 ? null : Affine(V, U, m, known, out f2, tol); if (M != null) mine[g.Key] = M; }
                    // a piece with too few points left is only taken when all others moved together
                    foreach (var g in members) if (!mine.ContainsKey(g.Key) && g.Value.Any(doubt.Contains)) return false;
                    if (mine.Values.Count == 0) return false;
                }
                // are other values (texture places, colours) the same in the copy?
                var fix = new List<int>(); int good = 0, bad = 0;
                for (int i = 0; i < N; i++)
                {
                    double[] M = one ? whole : mine.ContainsKey(root(i)) ? mine[root(i)] : null; if (M == null) continue; float* u = (float*)(U + (long)i * st + m.PosAt), v = (float*)(V + (long)i * st + m.PosAt); double d = (Map(M, new Vec(u[0], u[1], u[2])) - new Vec(v[0], v[1], v[2])).Length;
                    if (doubt.Contains(i)) fix.Add(i); else if (d > tol * 4) { bad++; fix.Add(i); } else good++;
                }
                if (bad > N * 0.03 + 4) return false;
                var units = new HashSet<int>(); foreach (int u in m.Units) for (int k = 0; k < 12; k++) units.Add(u + k); for (int k = 0; k < 12; k++) units.Add(m.PosAt + k); var set = new HashSet<int>(fix);
                // the same shape with another texture layout: its texture places cannot be used
                double[] uvMap = null; if (m.UvAt >= 0 && fix.Count > 0)
                {
                    int eq = 0, n = 0; for (int i = 0; i < N; i++) { if (set.Contains(i)) continue; n++; bool ok = m.UvHalf ? *(uint*)(U + (long)i * st + m.UvAt) == *(uint*)(V + (long)i * st + m.UvAt) : Math.Abs(*(float*)(U + (long)i * st + m.UvAt) - *(float*)(V + (long)i * st + m.UvAt)) < 2e-3 && Math.Abs(*(float*)(U + (long)i * st + m.UvAt + 4) - *(float*)(V + (long)i * st + m.UvAt + 4)) < 2e-3; if (ok) eq++; }
                    if (eq < n * 0.97) { if (m.UvHalf) return false; uvMap = UvFit(V, U, m, set); if (uvMap == null) return false; }
                }
                foreach (int i in fix)
                {
                    double[] M = one ? whole : mine[root(i)]; byte* v = V + (long)i * st, u = U + (long)i * st; NativeBuffer.Copy(u, v, st); float* f = (float*)(v + m.PosAt); var p = Map(M, new Vec(f[0], f[1], f[2])); f[0] = p.X; f[1] = p.Y; f[2] = p.Z;
                    // directions: the matrix is close to a turn, possibly with a mirror
                    foreach (int q in m.Units) { f = (float*)(v + q); double x = f[0], y = f[1], z = f[2], a = M[0] * x + M[1] * y + M[2] * z, b = M[4] * x + M[5] * y + M[6] * z, c = M[8] * x + M[9] * y + M[10] * z, l = Math.Sqrt(a * a + b * b + c * c), l0 = Math.Sqrt(x * x + y * y + z * z); if (l < 1e-9) continue; f[0] = (float)(a * l0 / l); f[1] = (float)(b * l0 / l); f[2] = (float)(c * l0 / l); }
                    if (uvMap != null) { f = (float*)(v + m.UvAt); double x = f[0], y = f[1]; f[0] = (float)(uvMap[0] * x + uvMap[1] * y + uvMap[2]); f[1] = (float)(uvMap[3] * x + uvMap[4] * y + uvMap[5]); }
                }
                for (int t = 0; t < C / 3; t++) for (int k = 0; k < 3; k++) ix[3 * t + k] = jx[3 * t + turn[way][k]];
                return true;
            }
        }

        static double[] UvFit(byte* V, byte* U, Mesh m, HashSet<int> skip)
        {
            var a = new double[3, 5]; int n = 0; for (int i = 0; i < m.VertexCount; i++) { if (skip.Contains(i)) continue; float* u = (float*)(U + (long)i * m.Stride + m.UvAt), v = (float*)(V + (long)i * m.Stride + m.UvAt); double[] p = { u[0], u[1], 1 }; for (int r = 0; r < 3; r++) { for (int c = 0; c < 3; c++) a[r, c] += p[r] * p[c]; a[r, 3] += p[r] * v[0]; a[r, 4] += p[r] * v[1]; } n++; }
            if (n < 8) return null; var x = Solve(a, 3, 2); if (x == null) return null; int ok = 0; for (int i = 0; i < m.VertexCount; i++) { if (skip.Contains(i)) continue; float* u = (float*)(U + (long)i * m.Stride + m.UvAt), v = (float*)(V + (long)i * m.Stride + m.UvAt); if (Math.Abs(x[0] * u[0] + x[1] * u[1] + x[2] - v[0]) + Math.Abs(x[3] * u[0] + x[4] * u[1] + x[5] - v[1]) < 4e-3) ok++; }
            return ok > n * 0.97 ? x : null;
        }

        /// <summary>Looks through all cars and writes the list of undamaged copies that can complete damaged shapes.</summary>
        public static void FindTwins(string carModels, string output, Action<string> say)
        {
            NoDonors = true; var all = new List<Donor>(); var hurt = new HashSet<string>(); var gate = new object(); var files = Directory.GetFiles(carModels, "*_template.kluns.public", SearchOption.AllDirectories).Where(f => !f.Contains("simulation")).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList(); int done = 0;
            System.Threading.Tasks.Parallel.ForEach(files, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 4 }, f =>
            {
                try
                {
                    using (var x = Open(f)) foreach (var m in x.Meshes)
                        {
                            int v, c; x.Stored(m, out v, out c); var d = new Donor { File = f.Substring(carModels.TrimEnd('\\').Length + 1), At = m.VertexOffset, Verts = v, Count = c, Stride = m.Stride };
                            lock (gate) if (m.Gaps > 0 || !m.Intact) hurt.Add(v + "/" + c + "/" + m.Stride); else all.Add(d);
                        }
                }
                catch (Exception e) { say(f + ": " + e.Message); }
                lock (gate) if (++done % 50 == 0) say(done + " of " + files.Count);
            });
            // few files should have to be opened: those that help most come first
            var use = all.Where(d => hurt.Contains(d.Verts + "/" + d.Count + "/" + d.Stride)).ToList(); var rank = use.GroupBy(d => d.File).ToDictionary(g => g.Key, g => g.Select(d => d.Verts + "/" + d.Count + "/" + d.Stride).Distinct().Count()); var sb = new StringBuilder();
            foreach (var g in use.GroupBy(d => d.Verts + "/" + d.Count + "/" + d.Stride).OrderBy(g => g.Key, StringComparer.Ordinal)) foreach (var d in g.OrderByDescending(d => rank[d.File]).ThenBy(d => d.File, StringComparer.Ordinal).ThenBy(d => d.At).GroupBy(d => d.File).SelectMany(q => q.Take(2)).Take(6)) sb.Append(d.File).Append('\t').Append(d.At).Append('\t').Append(d.Verts).Append('\t').Append(d.Count).Append('\t').Append(d.Stride).Append("\t1\r\n");
            File.WriteAllText(output, sb.ToString()); say(hurt.Count + " damaged shapes, " + use.Select(d => d.Verts + "/" + d.Count + "/" + d.Stride).Distinct().Count() + " of them have undamaged copies");
        }
    }
}