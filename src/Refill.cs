// The last repair of damaged parts: wrongly joined triangles go, loose points are joined again (Knit), and where the points themselves
// are lost the surface is taken from the other half, from the partner on the other side or from another detail level (Cover).
using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        static readonly bool noKnit = Environment.GetEnvironmentVariable("NOKNIT") != null, noLay = Environment.GetEnvironmentVariable("NOLAY") != null;
        static bool IsCloth(string bare) { return bare.Contains("net") || bare.Contains("belt") || bare.Contains("strap"); }

        void Refill()
        {
            if (noKnit) return; foreach (var z in Meshes.Distinct()) if (Misread(this, z)) misread.Add(z); if (Environment.GetEnvironmentVariable("LAYLOG") != null) LayLog = true; try { Joins(); } catch (Exception) { } try { Others(); } catch (Exception) { } try { Weaves(false); } catch (Exception) { } try { Unlisted(); } catch (Exception e) { if (Cover.Log != null) Cover.Log("unlisted " + e); } try { Plate(); } catch (Exception) { } try { CivicWiper(); } catch (Exception) { } try { Copies(); } catch (Exception) { } try { Weaves(true); } catch (Exception) { } certain = null; try { Nearly(); } catch (Exception) { } try { Blade(); Tips(); } catch (Exception) { } var todo = Meshes.Where(m => m != null && !m.Whole && m.Intact && !m.Helper && m.Stored > 0 && m.Gaps > 0 && m.PosAt >= 0 && m.NormalAt >= 0 && m.IndexCount >= 3).Distinct().ToList(); var how = new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
            foreach (var m in todo) { Sane(m); Ball(m); try { if (!copied.Contains(m)) Halve(m); } catch (InvalidOperationException) { } catch (IndexOutOfRangeException) { } } System.Threading.Tasks.Parallel.ForEach(todo, how, m => { if (complete.Contains(m) && Bare(m).Contains("glass")) return; try { KnitOne(m); } catch (InvalidOperationException) { } catch (IndexOutOfRangeException) { } });
            if (noLay) return; todo = todo.Where(m => m.Stored > m.IndexCount / 3 && m.BoneAt < 0).ToList(); Flat(); var fresh = new Dictionary<Mesh, Action>(); System.Threading.Tasks.Parallel.ForEach(todo, how, m => { try { var a = LayOne(m); if (a != null) lock (fresh) fresh[m] = a; } catch (InvalidOperationException) { } catch (IndexOutOfRangeException) { } }); foreach (var a in fresh.Values) a(); foreach (var m in todo) Sane(m); if (across != null) { across.Dispose(); across = null; } acrossTried = false; foreach (var c in clouds) try { c(); } catch (Exception) { } clouds.Clear();
            // what was taken from elsewhere is a new edge to join at
        }

        /// <summary>Only triangles that face where their three points say they face. In a damaged part the others join points that do not belong together.</summary>
        static Cover.Sheet Sound(Cover.Sheet s, out int gone)
        {
            var face = new List<double[]>(); int plus = 0, minus = 0; foreach (var t in s.T) { var A = s.P[t[0]]; var U = s.P[t[1]] - A; var W = s.P[t[2]] - A; double x = U.Y * W.Z - U.Z * W.Y, y = U.Z * W.X - U.X * W.Z, z = U.X * W.Y - U.Y * W.X, l = Gap(x, y, z); var d = new double[3]; if (l > 1e-12) for (int k = 0; k < 3; k++) { var n = s.D[t[k]]; d[k] = (x * n.X + y * n.Y + z * n.Z) / l; } if (d[0] + d[1] + d[2] > 0) plus++; else minus++; face.Add(d); }
            int sign = plus >= minus ? 1 : -1; var r = new Cover.Sheet { P = s.P, D = s.D, U = s.U, W = s.W, HasUv = s.HasUv }; for (int i = 0; i < s.T.Count; i++) if (face[i].Min(v => v * sign) > 0.25) r.T.Add(s.T[i]); int had = s.T.Count;
            // a long triangle that hangs on its neighbours by at most one edge is a stray one; taking it out can leave the next one hanging
            double lx = 1e9, ly = 1e9, lz = 1e9, hx = -1e9, hy = -1e9, hz = -1e9; var spot = new Dictionary<string, int>(); Func<int, int> id = v => { var p = s.P[v]; string k = Math.Round(p.X * 5000) + "," + Math.Round(p.Y * 5000) + "," + Math.Round(p.Z * 5000); int n; if (!spot.TryGetValue(k, out n)) spot[k] = n = spot.Count; return n; };
            foreach (var t in r.T) foreach (int v in t) { var p = s.P[v]; lx = Math.Min(lx, p.X); ly = Math.Min(ly, p.Y); lz = Math.Min(lz, p.Z); hx = Math.Max(hx, p.X); hy = Math.Max(hy, p.Y); hz = Math.Max(hz, p.Z); } double big = r.T.Count == 0 ? 1 : Gap(hx - lx, hy - ly, hz - lz);
            bool stray = 1 - r.T.Count / (double)Math.Max(1, had) > 0.08; for (int turn = 0; stray && turn < 6; turn++)
            {
                var used = new Dictionary<long, int>(); Func<int, int, long> key = (a, b) => { int x = id(a), y = id(b); return x < y ? (long)x << 32 | (uint)y : (long)y << 32 | (uint)x; }; foreach (var t in r.T) for (int k = 0; k < 3; k++) { long e = key(t[k], t[(k + 1) % 3]); int n; used.TryGetValue(e, out n); used[e] = n + 1; }
                int before = r.T.Count; r.T.RemoveAll(t => { double far = 0; int hold = 0; for (int k = 0; k < 3; k++) { far = Math.Max(far, (s.P[t[k]] - s.P[t[(k + 1) % 3]]).Len); if (used[key(t[k], t[(k + 1) % 3])] == 2) hold++; } return far > 0.12 * big && hold < 2; }); if (r.T.Count == before) break;
            }
            gone = had - r.T.Count; return r;
        }

        // this file once more, only read: what is certain in it and nothing else
        Archive plain; bool plainTried; Archive PlainSelf() { if (!plainTried) { plainTried = true; bool was = rawOpen; rawOpen = true; try { plain = Open(System.IO.Path.GetFullPath(Path)); if (plain.Meshes.Count != Meshes.Count) { plain.Dispose(); plain = null; } else foreach (var z in plain.Meshes.Distinct()) Misread(plain, z); } catch (Exception) { plain = null; } finally { rawOpen = was; } } return plain; }

        void Put(Mesh m, byte* V, int st, int N, Cover.Sheet sheet, List<Cover.Fresh> points)
        {
            long vb = (long)(N + points.Count) * st; var own = new NativeBuffer(vb + 12L * sheet.T.Count); NativeBuffer.Copy(V, own.Ptr, (long)N * st); for (int i = 0; i < points.Count; i++)
            {
                var p = points[i]; byte* z = own.Ptr + (long)(N + i) * st; int like = p.Like; while (like >= N) like = points[like - N].Like; NativeBuffer.Copy(V + (long)like * st, z, st); float* f = (float*)(z + m.PosAt); f[0] = (float)p.P.X; f[1] = (float)p.P.Y; f[2] = (float)p.P.Z; f = (float*)(z + m.NormalAt); f[0] = (float)p.D.X; f[1] = (float)p.D.Y; f[2] = (float)p.D.Z;
                if (m.UvAt >= 0) { if (m.UvHalf) { ushort* h = (ushort*)(z + m.UvAt); h[0] = ToHalf((float)p.U); h[1] = ToHalf((float)(1 - p.W)); } else { f = (float*)(z + m.UvAt); f[0] = (float)p.U; f[1] = (float)(1 - p.W); } }
            }
            uint* o = (uint*)(own.Ptr + vb); foreach (var t in sheet.T) foreach (int v in t) *o++ = (uint)v; if (m.Own != null) m.Own.Dispose(); m.Own = own; m.VertexCount = N + points.Count; m.IndexCount = 3 * sheet.T.Count;
        }

        /// <summary>A badly damaged part whose left and right are alike: only what is certain is kept, each half gives the other what it lost. The loose points are joined after that.</summary>
        bool Halve(Mesh m)
        {
            string bare = Bare(m); int now = m.Intact ? m.IndexCount / 3 : 0; if (m.Stored - now <= Math.Max(8, 0.05 * m.Stored) || m.Stored > 30000 || m.BoneAt >= 0 || IsCloth(bare) || bare.Contains("wheel") || bare.Contains("motion") || bare.Contains("tyre") || bare.Contains("wiper") || bare.Contains("shadow")) return false;
            var x = PlainSelf(); if (x == null) return false; var s = x.Meshes[Meshes.IndexOf(m)]; if (s == null || !s.Intact || Bare(s) != bare || s.Stride != m.Stride || s.PosAt != m.PosAt || s.Sphere == null) return false; int unsound; var all0 = Certain(x, s); var o = Sound(all0, out unsound); if (Cover.Log != null) Cover.Log("halve " + bare + " certain " + all0.T.Count + ", facing wrong " + unsound); double left = o.T.Count / (double)Math.Max(1, m.Stored); var bad = new HashSet<int>(s.LostSet ?? new int[0]);
            var sheet = o; var points = new List<Cover.Fresh>(); var from = new List<string>(); var c = new Cover(sheet, bad); if (!(c.Size > 0)) return false; bool seat = bare.Contains("seat"); var kin = seat ? x.Meshes.Where(q => q != null && q != s && q.Intact && q.PosAt >= 0 && q.NormalAt >= 0 && q.BoneAt < 0 && q.Sphere != null && Bare(q).Contains("seat") && !Bare(q).Contains("decal")).Distinct().ToList() : new List<Mesh>();
            // the other parts of the same seat know the middle better when little is left of this one
            var mids = new List<double> { m.Sphere != null ? m.Sphere[0] : s.Sphere[0] }; foreach (var q in kin) { var z = Certain(x, q); if (z.T.Count < 60) continue; double on1; double mid1 = new Cover(z, new HashSet<int>(q.LostSet ?? new int[0])).Middle(z, new[] { (double)q.Sphere[0] }, out on1); if (on1 > 0.75) mids.Insert(0, mid1); }
            Func<Cover.Sheet, bool, string, bool> lay = (z, all, name) => { if (c.Lay(z, m.Stored, 0, 0, all) == 0) return false; points.AddRange(c.Points); sheet = Grown(sheet, c); from.Add(c.Added.Count + " from " + name); c = new Cover(sheet, bad); return true; };
            if (o.T.Count >= 12) { double on, mid = c.Middle(o, mids, out on); if (Cover.Log != null) Cover.Log("halve " + bare + " certain " + o.T.Count + " of " + m.Stored + " mirrored " + on.ToString("0.00") + " at " + mid.ToString("0.0000")); if (on >= 0.3 && on >= 0.72 * Math.Min(1, left)) lay(Cover.Mirror(o, mid), true, "the other half"); }
            if (kin.Count > 0 && m.Stored - sheet.T.Count > 0.1 * m.Stored)
            {   // one part for each half of the seat: the partner shows what this one looks like; what already is there stays out
                var there = kin.Select(q => Certain(x, q)).ToList(); foreach (double mid in mids.Take(kin.Count)) foreach (var z in there) { var w = Cover.Mirror(z, mid); double on = c.On(w); if (Cover.Log != null) Cover.Log("halve " + bare + " on a mirrored part of the seat: " + on.ToString("0.00")); if (on >= 0.8 && m.Stored - sheet.T.Count > 0.1 * m.Stored) lay(Cover.Without(Cover.Clip(w, new Knit.V3(s.Sphere[0], s.Sphere[1], s.Sphere[2]), 1.03 * s.Sphere[3]), there, c.Size, 0.004), true, "the partner part"); }
            }
            if (from.Count == 0) return false; if (Cover.Log != null) Cover.Log("halve " + bare + " was " + now + " now " + sheet.T.Count + " of " + m.Stored + ": " + string.Join(", ", from)); if (sheet.T.Count < 0.8 * now) return false;
            Put(m, x.VertexData(s), s.Stride, s.VertexCount, sheet, points); m.LostSet = bad.ToArray(); m.Shaky = null; m.Rebuilt = null; m.Harm = null; m.LostTriangles = Math.Max(0, m.Stored - sheet.T.Count); m.Note = "built from what is certain and " + string.Join(", ", from); return true;
        }

        /// <summary>A part that was given up because most of it is lost: its good points are joined again and the other half helps. It comes back only when most of its surface does.</summary>
        void Revive()
        {
            foreach (var m in Meshes.Where(q => q != null && !q.Intact && !q.Helper && q.BoneAt < 0 && q.PosAt >= 0 && q.NormalAt >= 0 && q.VertexCount > 12 && q.VertexCount < 5000 && q.LostSet != null && q.Sphere != null && q.Stored > 8).Distinct().ToList())
            {
                bool half = false; try { half = Halve(m); } catch (InvalidOperationException) { } catch (IndexOutOfRangeException) { } if (half) { m.Intact = true; m.Gaps = Math.Max(1, m.Gaps); KnitOne(m); if (Cover.Log != null) Cover.Log("revive " + Bare(m) + " by halves " + m.IndexCount / 3 + " of " + m.Stored); if (m.IndexCount / 3 >= 0.7 * m.Stored) { m.Problem = null; continue; } m.Intact = false; if (m.Problem == null) m.Problem = "most of this part is lost in the game file"; continue; }
                byte* V = VertexData(m); if (V == null) continue; int N = m.VertexCount, st = m.Stride; var bad = new HashSet<int>(m.LostSet); var get = Points(m); float[] b = m.Sphere; for (int i = 0; i < N; i++) { if (bad.Contains(i)) continue; var p = get(i); if (!(Gap(p[0] - b[0], p[1] - b[1], p[2] - b[2]) <= 1.05 * b[3]) || Math.Abs(Gap(p[3], p[4], p[5]) - 1) > 0.1) bad.Add(i); }
                if (Cover.Log != null) Cover.Log("revive " + Bare(m) + " good points " + (N - bad.Count) + " of " + N + " stored " + m.Stored); if (N - bad.Count < 12) continue;
                var k = new Knit(N, get, m.UvAt >= 0, IndexData(m), 0, bad.ToArray()); k.Run(m.Stored); if (k.Added.Count < 6) continue; long vb = (long)N * st; var own = new NativeBuffer(vb + 12L * k.Added.Count); NativeBuffer.Copy(V, own.Ptr, vb); uint* o = (uint*)(own.Ptr + vb); foreach (var t in k.Added) foreach (int v in t) *o++ = (uint)v;
                string why = m.Problem; if (m.Own != null) m.Own.Dispose(); m.Own = own; m.IndexCount = 3 * k.Added.Count; m.LostSet = bad.ToArray(); m.Intact = true; m.Gaps = Math.Max(1, m.Gaps); int joined = k.Added.Count; try { Flat(); var a = LayOne(m); if (a != null) a(); } catch (InvalidOperationException) { } catch (IndexOutOfRangeException) { }
                if (Cover.Log != null) Cover.Log("revive " + Bare(m) + " joined " + joined + " now " + m.IndexCount / 3 + " of " + m.Stored); if (m.IndexCount / 3 < 0.9 * m.Stored) { m.Intact = false; m.Problem = why; continue; } m.Problem = null; m.LostTriangles = Math.Max(0, m.Stored - m.IndexCount / 3); m.Note = "most of it is lost in the game file; joined again from the points that are left and from the other half";
            }
        }

        /// <summary>A triangle with a point nowhere near the earth is never right.</summary>
        /// <summary>Behind a gap a direction can be taken for a place. Such a point is exactly 1 m away from the middle of the car and has no direction of its own.
        /// These points count as lost, and triangles that use them are taken out.</summary>
        static bool Misread(Archive a, Mesh m)
        {
            if (m == null || m.Gaps == 0 || m.PosAt < 0 || m.NormalAt < 0 || m.VertexCount < 12) return false; byte* V = a.VertexData(m); if (V == null) return false; var wrong = new HashSet<int>();
            for (int i = 0; i < m.VertexCount; i++) { float* f = (float*)(V + (long)i * m.Stride + m.PosAt), g = (float*)(V + (long)i * m.Stride + m.NormalAt); if (Math.Abs(Gap(f[0], f[1], f[2]) - 1) < 0.004 && !(Math.Abs(Gap(g[0], g[1], g[2]) - 1) < 0.05)) wrong.Add(i); }
            if (wrong.Count < 3) return false; var all = new HashSet<int>(m.LostSet ?? new int[0]); all.UnionWith(wrong); m.LostSet = all.ToArray(); if (!m.Intact || m.IndexCount < 3) return true;
            uint* ix = a.IndexData(m); var keep = new List<uint>(); for (int t = 0; t + 2 < m.IndexCount; t += 3) if (!wrong.Contains((int)ix[t]) && !wrong.Contains((int)ix[t + 1]) && !wrong.Contains((int)ix[t + 2])) { keep.Add(ix[t]); keep.Add(ix[t + 1]); keep.Add(ix[t + 2]); }
            if (keep.Count == m.IndexCount || keep.Count < 3) return true; long vb = (long)m.VertexCount * m.Stride; var b = new NativeBuffer(vb + 4L * keep.Count); NativeBuffer.Copy(V, b.Ptr, vb); uint* o = (uint*)(b.Ptr + vb); foreach (uint v in keep) *o++ = v; if (m.Own != null) m.Own.Dispose(); m.Own = b; m.IndexCount = keep.Count; return true;
        }

        readonly HashSet<Mesh> misread = new HashSet<Mesh>();
        /// <summary>Last look at parts that had such points: nothing may reach out of the space that the good points take up.</summary>
        void MisreadEnd()
        {
            foreach (var m in misread) if (m.Intact && m.IndexCount >= 3 && m.PosAt >= 0)
                {
                    Misread(this, m); byte* V = VertexData(m); var good = new List<float[]>(); { uint* q = IndexData(m); foreach (uint v in Enumerable.Range(0, m.IndexCount).Select(i => q[i]).Distinct()) { float* f = (float*)(V + (long)v * m.Stride + m.PosAt); if (Math.Abs(Gap(f[0], f[1], f[2]) - 1) >= 0.004) good.Add(new[] { f[0], f[1], f[2] }); } } if (good.Count < 12) continue;
                    var b = new float[4]; for (int c = 0; c < 3; c++) b[c] = good.Select(p => p[c]).OrderBy(z => z).ElementAt(good.Count / 2); b[3] = 1.5f * (float)good.Select(p => Gap(p[0] - b[0], p[1] - b[1], p[2] - b[2])).OrderBy(z => z).ElementAt((int)(good.Count * 0.95)); if (b[3] > 0.6) continue; uint* ix = IndexData(m); Func<uint, bool> ok = v => { float* f = (float*)(V + (long)v * m.Stride + m.PosAt); return Gap(f[0] - b[0], f[1] - b[1], f[2] - b[2]) <= b[3]; };
                    var keep = new List<uint>(); for (int t = 0; t + 2 < m.IndexCount; t += 3) if (ok(ix[t]) && ok(ix[t + 1]) && ok(ix[t + 2])) { keep.Add(ix[t]); keep.Add(ix[t + 1]); keep.Add(ix[t + 2]); } if (Cover.Log != null) Cover.Log("misread " + Bare(m) + " " + m.IndexCount / 3 + " -> " + keep.Count / 3);
                    if (keep.Count == m.IndexCount || keep.Count < 0.5 * m.IndexCount) continue; long vb = (long)m.VertexCount * m.Stride; var n = new NativeBuffer(vb + 4L * keep.Count); NativeBuffer.Copy(V, n.Ptr, vb); uint* o = (uint*)(n.Ptr + vb); foreach (uint v in keep) *o++ = v; if (m.Own != null) m.Own.Dispose(); m.Own = n; m.IndexCount = keep.Count;
                }
        }

        void Sane(Mesh m)
        {
            if (m.Own == null) return; byte* V = VertexData(m); uint* ix = IndexData(m); int T = m.IndexCount / 3, w = 0; Func<uint, bool> ok = v => { if (v >= m.VertexCount) return false; float* f = (float*)(V + (long)v * m.Stride + m.PosAt); return Math.Abs(f[0]) < 1e5f && Math.Abs(f[1]) < 1e5f && Math.Abs(f[2]) < 1e5f; };
            for (int t = 0; t < T; t++) { if (!ok(ix[3 * t]) || !ok(ix[3 * t + 1]) || !ok(ix[3 * t + 2])) continue; if (w != t) { ix[3 * w] = ix[3 * t]; ix[3 * w + 1] = ix[3 * t + 1]; ix[3 * w + 2] = ix[3 * t + 2]; } w++; } if (T > w && Cover.Log != null) { var why = new List<string>(); for (int t = 0; t < T && why.Count < 4; t++) for (int k = 0; k < 3; k++) { uint v = ix[3 * t + k]; if (!ok(v)) { why.Add(v >= m.VertexCount ? v + " past the end " + m.VertexCount : v + "=" + *(float*)(V + (long)v * m.Stride + m.PosAt) + "," + *(float*)(V + (long)v * m.Stride + m.PosAt + 4)); break; } } Cover.Log("sane " + Bare(m) + " out " + (T - w) + " of " + T + " | " + string.Join(" ; ", why)); } m.IndexCount = 3 * w; m.LostTriangles += T - w;
        }

        /// <summary>The stored place and size can be damaged too. The partner on the other side tells it, when the points that are left lie inside; otherwise the points themselves.</summary>
        void Ball(Mesh m)
        {
            var bad = new HashSet<int>(m.LostSet ?? new int[0]); var pts = new List<Knit.V3>(); var get = Points(m); for (int i = 0; i < m.VertexCount; i++) { if (bad.Contains(i)) continue; var f = get(i); if (Math.Abs(f[0]) < 1000 && Math.Abs(f[1]) < 1000 && Math.Abs(f[2]) < 1000 && Math.Abs(f[0]) + Math.Abs(f[1]) + Math.Abs(f[2]) > 1e-5) pts.Add(new Knit.V3(f[0], f[1], f[2])); } if (pts.Count < 6) return;
            Func<float[], double> inside = b => b == null || !(b[3] > 1e-4f) || !(Math.Abs(b[0]) + Math.Abs(b[1]) + Math.Abs(b[2]) < 1e4f) ? 0 : pts.Count(p => Gap(p.X - b[0], p.Y - b[1], p.Z - b[2]) <= 1.03 * b[3]) / (double)pts.Count; if (inside(m.Sphere) >= 0.8) return;
            foreach (var q in Meshes) if (q != null && q != m && q.Intact && q.Sphere != null && Partner(Bare(m), Bare(q))) { var b = new[] { -q.Sphere[0], q.Sphere[1], q.Sphere[2], q.Sphere[3] }; if (inside(b) >= 0.9) { m.Sphere = b; return; } }
            double x0 = pts.Min(p => p.X), x1 = pts.Max(p => p.X), y0 = pts.Min(p => p.Y), y1 = pts.Max(p => p.Y), z0 = pts.Min(p => p.Z), z1 = pts.Max(p => p.Z); m.Sphere = new[] { (float)(x0 + x1) / 2, (float)(y0 + y1) / 2, (float)(z0 + z1) / 2, (float)Gap(x1 - x0, y1 - y0, z1 - z0) / 2 };
        }

        // the other file of the same car, opened only when something is still missing: the cockpit often has a surface of the outside and the other way round
        Archive across; bool acrossTried; readonly object acrossGate = new object();
        Archive Across()
        {
            lock (acrossGate) { if (acrossTried || NoDonors) return across; acrossTried = true; string full = System.IO.Path.GetFullPath(Path), low = full.ToLowerInvariant(), other = low.EndsWith("\\car_template.kluns.public") ? "cockpit" : low.EndsWith("\\cockpit_template.kluns.public") ? "car" : null; if (other == null || !low.Contains("\\car_models\\")) return null; string f = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(full), other + "_template.kluns.public"); if (!System.IO.File.Exists(f)) return null; bool was = rawOpen; rawOpen = true; try { across = Open(f); across.Flat(); } catch (Exception) { across = null; } finally { rawOpen = was; } return across; }
        }

        Func<int, float[]> Points(Mesh m)
        {
            byte* V = VertexData(m); int st = m.Stride; return i => { var r = new float[8]; float* p = (float*)(V + (long)i * st + m.PosAt), d = (float*)(V + (long)i * st + m.NormalAt); for (int q = 0; q < 3; q++) { r[q] = p[q]; r[3 + q] = d[q]; } if (m.UvAt >= 0) m.Uv(V + (long)i * st, out r[6], out r[7]); return r; };
        }

        void KnitOne(Mesh m)
        {
            byte* V = VertexData(m); uint* ix = IndexData(m); int N = m.VertexCount, T = m.IndexCount / 3, st = m.Stride; var k = new Knit(N, Points(m), m.UvAt >= 0, ix, T, m.LostSet ?? new int[0]);
            int off = IsCloth(Bare(m)) ? 0 : k.Peel(); k.Run(m.Stored - k.Kept.Count); if (k.Added.Count == 0 && off == 0) return; var list = k.Kept.Concat(k.Added).ToList();
            long vb = (long)N * st; var own = new NativeBuffer(vb + 12L * list.Count); NativeBuffer.Copy(V, own.Ptr, vb); uint* o = (uint*)(own.Ptr + vb); foreach (var t in list) foreach (int v in t) *o++ = (uint)v;
            if (m.Own != null) m.Own.Dispose(); m.Own = own; m.IndexCount = 3 * list.Count; m.LostTriangles = Math.Max(0, m.LostTriangles + off - k.Added.Count); m.Note = (string.IsNullOrEmpty(m.Note) ? "" : m.Note + ", ") + k.Added.Count + " triangles joined again from " + k.FreePoints + " loose points" + (off > 0 ? ", " + off + " wrongly joined ones taken out" : "");
        }

        /// <summary>Left and right of the same thing: the names differ in one letter.</summary>
        static bool Partner(string a, string b) { if (a.Length != b.Length) return false; int n = 0; for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) { n++; if (!(a[i] == 'l' && b[i] == 'r' || a[i] == 'r' && b[i] == 'l')) return false; } return n == 1; }

        // parts that stand where their points say
        readonly HashSet<Mesh> flat = new HashSet<Mesh>();
        void Flat() { flat.Clear(); foreach (var mo in Models) foreach (var p in mo.Parts) { var q = mo.Meshes[p.Shape]; if (q == null || !q.Intact || q.Helper || q.PosAt < 0) continue; var w = mo.World(p.Node); if (Math.Abs(w[0] - 1) + Math.Abs(w[5] - 1) + Math.Abs(w[10] - 1) + Math.Abs(w[3]) + Math.Abs(w[7]) + Math.Abs(w[11]) < 1e-3) flat.Add(q); } }

        Cover.Sheet SheetOf(Mesh m) { return Cover.Read(m.VertexCount, Points(m), m.UvAt >= 0, IndexData(m), m.IndexCount / 3); }

        /// <summary>Finds the missing surface elsewhere. The part itself is changed later, so that all parts can be looked at together.</summary>
        Action LayOne(Mesh m)
        {
            bool roughly = false; string bare = Bare(m); if (complete.Contains(m) || IsCloth(bare) || bare.Contains("shadow") || m.Sphere == null) return null; var broken = new HashSet<int>(m.LostSet ?? new int[0]); var made = new List<string>(); var sheet = SheetOf(m); int lost = m.Stored - m.IndexCount / 3; var c = new Cover(sheet, broken);
            int cut = 0; var points = new List<Cover.Fresh>(); var tris = new List<int[]>(); float[] b = m.Sphere; float R = b[3]; if (!(R > 1e-3f)) return null; Func<bool> take = () => { if (c.Added.Count == 0) return false; points.AddRange(c.Points); tris.AddRange(c.Added); return true; };
            Func<string, bool> next = from => { if (!take()) return false; made.Add(c.Added.Count + " from " + from); if (c.Slack > 0) roughly = true; lost -= c.Added.Count; sheet = Grown(sheet, c); c = new Cover(sheet, broken); return true; };
            // other parts of this file that fill the same ball, or its mirror image: the partner on the other side and other detail levels, those
            // with the same number of triangles first. Then the own other half, and only then what fits roughly.
            var at = new Knit.V3(b[0], b[1], b[2]); bool half = !bare.Contains("wheel") && !bare.Contains("motion") && !bare.Contains("tyre");
            var others = Meshes.Where(q => q != null && q != m && q.Intact && q.Sphere != null && q.PosAt >= 0 && q.NormalAt >= 0 && q.BoneAt < 0 && q.IndexCount >= 30 && Math.Abs(q.Sphere[3] / R - 1) <= 0.03f).Distinct().OrderBy(q => Math.Abs(q.IndexCount / 3 - m.Stored)).ToList();
            List<Cover.Sheet> also; if (extra.TryGetValue(m, out also)) foreach (var z in also)
                {
                    if (lost <= 0) break; double on = c.On(z); if (Cover.Log != null) Cover.Log(bare + " on its other copy: " + on.ToString("0.00") + ", lost " + lost); var was = new List<int[]>(sheet.T); if (c.Lay(z, lost, 0, 0, true) > 0) next("its copy in the other file");
                }
            foreach (bool rough in new[] { false, true })
            {
                foreach (var q in others)
                {
                    if (lost <= 0) break; float[] w = q.Sphere; double here = Gap(w[0] - b[0], w[1] - b[1], w[2] - b[2]), there = Gap(-w[0] - b[0], w[1] - b[1], w[2] - b[2]), tol = 0.04 * R; if (Partner(bare, Bare(q))) there = Math.Min(there, tol * 0.99 + Math.Max(0, there - 0.5 * R)); if (here > tol && there > tol) continue; var o = SheetOf(q);
                    foreach (bool turn in new[] { false, true })
                    {
                        if (lost <= 0 || (turn ? there : here) > tol) continue; var z = turn ? Cover.Mirror(o, 0) : o; double on = c.On(z); if (on < 0.95) { var z2 = Cover.Move(z, new Knit.V3(turn ? -w[0] : w[0], w[1], w[2]), at, R / w[3]); double on2 = c.On(z2); if (on2 > on) { z = z2; on = on2; } }
                        double slack = 0; if (on < 0.9) { if (!rough || turn) continue; c.Slack = 0.012 * R; on = c.On(z); if (on < 0.9) { c.Slack = 0; continue; } slack = c.Slack; } else if (rough) continue;
                        if (Cover.Log != null) Cover.Log(bare + " on " + (turn ? "mirrored " : "") + Bare(q) + ": " + on.ToString("0.00") + (slack > 0 ? " roughly" : "")); string from = (turn ? "the mirror image of " : "") + Bare(q).Replace("shape", "");
                        if (slack > 0) { if (c.Lay(z, lost, 0.2, 0.5) > 0) next(from); else c.Slack = 0; continue; }
                        // the same part: a whole one of the same fineness is taken as it is, otherwise what does not lie on it goes. Nothing is changed when that would leave less than before.
                        bool twin = Math.Abs(Math.Max(q.Stored, q.IndexCount / 3) - m.Stored) <= Math.Max(2, 0.01 * m.Stored); var was = new List<int[]>(sheet.T); int lost0 = lost, off = q.Stored <= q.IndexCount / 3 && (q.Gaps == 0 || q.LostTriangles == 0) && on > 0.96 && twin ? c.Empty() : c.Clean(z, twin), got = c.Lay(z, lost + off, 0.2, -1, true);
                        if (was.Count - off + got < Math.Min(was.Count, 0.9 * m.Stored) || sheet.T.Count + got == 0) { sheet.T.Clear(); sheet.T.AddRange(was); c = new Cover(sheet, broken); continue; }
                        lost += off; cut += off; if (got > 0) next(from);
                    }
                }
                if (lost > 0 && half && c.OwnHalf(lost) > 0) next("the other half"); if (lost <= 0) break;
            }            // a bigger part that has this surface too (the body of the farther detail levels): only the piece inside the ball counts
            if (lost > 3 && flat.Contains(m)) foreach (var q in flat)
                {
                    if (lost <= 3) break; if (q == m || q.Sphere == null || q.BoneAt >= 0 || q.IndexCount < 30 || q.NormalAt < 0 || q.IndexCount > 400000) continue; float[] w = q.Sphere; if (Math.Abs(w[3] / R - 1) <= 0.03f && Gap(w[0] - b[0], w[1] - b[1], w[2] - b[2]) <= 0.04 * R || Gap(w[0] - b[0], w[1] - b[1], w[2] - b[2]) > w[3] + 0.1 * R || w[3] < 0.8f * R) continue;
                    var z = Cover.Clip(SheetOf(q), at, 1.02 * R); if (z.T.Count < 8) continue; double on = c.On(z), slack = 0; if (on < 0.9) { c.Slack = Math.Min(0.02, 0.01 * R); on = c.On(z); if (on >= 0.9) slack = c.Slack; else { c.Slack = 0; continue; } }
                    if (Cover.Log != null) Cover.Log(bare + " on a piece of " + Bare(q) + ": " + on.ToString("0.00") + (slack > 0 ? " roughly" : "")); if (c.Lay(z, lost, 0, 0.7) > 0) { next(Bare(q).Replace("shape", "")); roughly = true; } else c.Slack = 0;
                }
            // a sister shape that is not quite the same: only where it agrees all around the hole
            if (lost > 3) foreach (var q in others)
                {
                    if (lost <= 3) break; float[] w = q.Sphere; double here = Gap(w[0] - b[0], w[1] - b[1], w[2] - b[2]), there = Gap(-w[0] - b[0], w[1] - b[1], w[2] - b[2]), tol = 0.06 * R; var o = SheetOf(q); foreach (bool turn in new[] { false, true }) { if (lost <= 3 || (turn ? there : here) > tol) continue; var z = turn ? Cover.Mirror(o, 0) : o; double on = c.On(z); if (on < 0.45 || on >= 0.9) continue; if (Cover.Log != null) Cover.Log(bare + " partly on " + Bare(q) + ": " + on.ToString("0.00")); if (c.Lay(z, lost, 0.2, 0.8) > 0) { next((turn ? "the mirror image of " : "") + Bare(q).Replace("shape", "")); roughly = true; } }
                }
            if (lost > 8 && lost > 0.06 * m.Stored && flat.Contains(m)) { var x = Across(); if (x != null) foreach (var q in x.flat)
                {
                    if (lost <= 3) break; if (q.Sphere == null || q.BoneAt >= 0 || q.IndexCount < 24 || q.NormalAt < 0 || q.IndexCount > 400000 || Gap(q.Sphere[0] - b[0], q.Sphere[1] - b[1], q.Sphere[2] - b[2]) > q.Sphere[3] + 0.1 * R || q.Sphere[3] < 0.8f * R) continue; var z = Cover.Clip(Certain(x, q), at, 1.02 * R); if (z.T.Count < 6) continue;
                    double on = c.On(z), slack = 0; if (on < 0.85) { c.Slack = Math.Min(0.02, 0.012 * R); on = c.On(z); if (on >= 0.85) slack = c.Slack; else { c.Slack = 0; continue; } } if (Cover.Log != null) Cover.Log(bare + " on the other file " + Bare(q) + ": " + on.ToString("0.00") + (slack > 0 ? " roughly" : "")); if (c.Lay(z, lost, 0, 0.7) > 0) { next(Bare(q).Replace("shape", "") + " in the other file"); roughly = true; } else c.Slack = 0;
                } }
            bool sure = !roughly;
            if (tris.Count == 0 && cut == 0) return null; int N = m.VertexCount, st = m.Stride; return () =>
            {
                byte* V = VertexData(m); int T = sheet.T.Count - tris.Count; long vb = (long)(N + points.Count) * st; var own = new NativeBuffer(vb + 12L * (T + tris.Count)); NativeBuffer.Copy(V, own.Ptr, (long)N * st);
                for (int i = 0; i < points.Count; i++)
                {
                    var p = points[i]; byte* z = own.Ptr + (long)(N + i) * st; int like = p.Like; while (like >= N) like = points[like - N].Like; NativeBuffer.Copy(V + (long)like * st, z, st); float* f = (float*)(z + m.PosAt); f[0] = (float)p.P.X; f[1] = (float)p.P.Y; f[2] = (float)p.P.Z; f = (float*)(z + m.NormalAt); f[0] = (float)p.D.X; f[1] = (float)p.D.Y; f[2] = (float)p.D.Z;
                    if (m.UvAt >= 0) { if (m.UvHalf) { ushort* h = (ushort*)(z + m.UvAt); h[0] = ToHalf((float)p.U); h[1] = ToHalf((float)(1 - p.W)); } else { f = (float*)(z + m.UvAt); f[0] = (float)p.U; f[1] = (float)(1 - p.W); } }
                }
                uint* o = (uint*)(own.Ptr + vb); foreach (var t in sheet.T) foreach (int v in t) *o++ = (uint)v; if (m.Own != null) m.Own.Dispose(); m.Own = own; m.VertexCount = N + points.Count; m.IndexCount = 3 * (T + tris.Count); m.LostTriangles = Math.Max(0, m.LostTriangles + cut - tris.Count);
                m.Whole = sure; m.Note = (string.IsNullOrEmpty(m.Note) ? "" : m.Note + ", ") + "missing surface taken over: " + string.Join(", ", made);
            };
        }
        internal static bool LayLog { set { Cover.Log = value ? (Action<string>)(t => Console.WriteLine("LAY " + t)) : null; } }
        static double Gap(double x, double y, double z) { return Math.Sqrt(x * x + y * y + z * z); }
        static Cover.Sheet Grown(Cover.Sheet s, Cover c)
        {
            var r = new Cover.Sheet { P = s.P.Concat(c.Points.Select(p => p.P)).ToArray(), D = s.D.Concat(c.Points.Select(p => p.D)).ToArray(), U = s.U.Concat(c.Points.Select(p => p.U)).ToArray(), W = s.W.Concat(c.Points.Select(p => p.W)).ToArray(), HasUv = s.HasUv }; r.T.AddRange(s.T); r.T.AddRange(c.Added); return r;
        }

    }
}
