using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Names = System.IO.Path;

namespace R3E
{
    public sealed unsafe partial class Archive
    {
        static string Role(string name)
        {
            string n = Regex.Replace(Names.GetFileNameWithoutExtension(name.Replace('/', '\\')), @"\d+", "").ToLowerInvariant(); var p = n.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries); return string.Join("_", p.Skip(Math.Max(0, p.Length - 2)));
        }

        /// <summary>
        /// Liveries of one team are mostly the same picture with another number. When this one comes out poorly and a team-mate's comes out well,
        /// the stored bytes are laid along the team-mate's: this shows where bytes were left out. Only places where both liveries differ keep the ordinary result.
        /// </summary>
        byte[] FromTeam(Texture t, byte[] s, byte[] img, int body)
        {
            int kind = KindOf(t.Info); if (inside || img == null || t.Name == null || kind != 1 && kind != 2 || s.Length < 200000) return null; string here = Names.GetFullPath(this.Path), dir = Names.GetDirectoryName(here); if (dir == null || dir.IndexOf("\\car_skins\\", StringComparison.OrdinalIgnoreCase) < 0) return null;
            string role = Role(t.Name); bool trace = Environment.GetEnvironmentVariable("R3E_TRACE") != null; var mates = new List<KeyValuePair<double, string>>(); var mine = Marks(s, s.Length);
            foreach (string f in Directory.GetFiles(dir, "*.kluns.public").Where(x => !x.Equals(here, StringComparison.OrdinalIgnoreCase)))
            {
                ZeroFill.Check(); try { using (var a = Open(f)) foreach (var o in a.Textures.Where(x => x.Name != null && x.Size == t.Size && Role(x.Name) == role && x.DataLen > 0))
                        {
                            byte[] q = a.Data.Slice(o.DataAt, o.DataLen); int asked = 0, hit = 0; for (int n = 0; n < 4000; n++) { int at = (int)((long)(q.Length - 16) * n / 4000); if (!Rich(q, at)) continue; asked++; if (mine.ContainsKey(BitConverter.ToUInt64(q, at) * 0x9E3779B97F4A7C15UL ^ BitConverter.ToUInt64(q, at + 8))) hit++; }
                            if (asked > 100 && hit > 0.06 * asked) mates.Add(new KeyValuePair<double, string>((double)hit / asked * o.DataLen / o.Size, f));
                        } }
                catch (InvalidDataException) { } catch (IOException) { }
            }
            inside = true; double was = t.Quality; byte[] best = null;
            try
            {
                foreach (var f in mates.OrderByDescending(x => x.Key).Select(x => x.Value).Distinct().Take(2))
                {
                    ZeroFill.Check(); using (var a = Open(f)) foreach (var o in a.Textures.Where(x => x.Name != null && x.Size == t.Size && Role(x.Name) == role).ToList())
                        {
                            byte[] d; try { d = o.Cut ? a.Rebuilt(o) : a.Data.Slice(o.DataAt, o.DataLen); } catch (InvalidOperationException) { continue; } if (trace) Console.Error.WriteLine("mate " + Names.GetFileName(f) + " " + o.Name + " q " + o.Quality + " " + o.Info.Width + "x" + o.Info.Height);
                            if (d == null || d.Length < 128 + body || o.Quality > 0.05 || o.Info.Width != t.Info.Width || o.Info.Height != t.Info.Height || o.Info.Mips != t.Info.Mips || KindOf(o.Info) != kind) continue;
                            double sure; byte[] r = Along(s, d, d.Length - body, body, best ?? img, out sure); if (r == null) continue; var z = new ZeroFill(kind, t.Info.Width, t.Info.Height, t.Info.Mips); if (z.Total != body) continue; z.Out = r; double q = z.Disagreement(0, 3); if (trace) Console.Error.WriteLine("  sure " + sure + " quality " + was + " -> " + q);
                            if (q < was) { was = q; best = r; t.Note = "rebuilt with the livery " + SkinTitle(f); }
                        }
                    if (best != null && was < 0.03) break;
                }
            }
            finally { inside = false; }
            if (best != null) t.Quality = was; return best;
        }

        static bool Rich(byte[] d, int at) { ulong a = BitConverter.ToUInt64(d, at), b = BitConverter.ToUInt64(d, at + 8); if (a == b || a == 0 || b == 0) return false; int k = 0; for (int i = 1; i < 16; i++) if (d[at + i] != d[at + i - 1]) k++; return k >= 7; }

        /// <summary>Every place of a data stream by the 16 bytes that stand there; places that repeat are marked -1.</summary>
        static Dictionary<ulong, int> Marks(byte[] d, int end, int from = 0, int step = 1)
        {
            var r = new Dictionary<ulong, int>((end - from) / step); for (int i = from; i + 16 <= end; i += step) { if (!Rich(d, i)) continue; ulong k = BitConverter.ToUInt64(d, i) * 0x9E3779B97F4A7C15UL ^ BitConverter.ToUInt64(d, i + 8); int was; r[k] = r.TryGetValue(k, out was) ? -1 : i; } return r;
        }

        static byte[] Along(byte[] s, byte[] d, int off, int body, byte[] img, out double sure)
        {
            sure = 0; int miss = body - s.Length; var marks = Marks(d, off + body, off, 8); var P = new List<int>(); var D = new List<int>();
            for (int p = 0; p + 16 <= s.Length; p++) { if (!Rich(s, p)) continue; int f; if (!marks.TryGetValue(BitConverter.ToUInt64(s, p) * 0x9E3779B97F4A7C15UL ^ BitConverter.ToUInt64(s, p + 8), out f) || f < 0) continue; f -= off; int g = f - p; if (g >= 0 && g <= miss) { P.Add(p); D.Add(g); } }
            if (P.Count < 200) return null;
            // the longest run of places whose shift never shrinks
            var tail = new List<int>(); var prev = new int[P.Count]; for (int i = 0; i < P.Count; i++) { int lo = 0, hi = tail.Count; while (lo < hi) { int m = (lo + hi) / 2; if (D[tail[m]] <= D[i]) lo = m + 1; else hi = m; } prev[i] = lo > 0 ? tail[lo - 1] : -1; if (lo == tail.Count) tail.Add(i); else tail[lo] = i; }
            var chain = new List<int>(); for (int i = tail[tail.Count - 1]; i >= 0; i = prev[i]) chain.Add(i); chain.Reverse();
            // a shift seen only once is chance
            chain = chain.Where((x, i) => i > 0 && D[chain[i - 1]] == D[x] || i + 1 < chain.Count && D[chain[i + 1]] == D[x]).ToList(); if (chain.Count < 100) return null;
            var r = (byte[])img.Clone(); long known = 0; int p0 = 0, d0 = 0; bool begin = true;
            for (int n = 0; n <= chain.Count; n++)
            {
                bool last = n == chain.Count; int p1 = last ? s.Length : P[chain[n]], d1 = last ? miss : D[chain[n]];
                if (d1 == d0) { Buffer.BlockCopy(s, p0, r, p0 + d0, p1 - p0); known += p1 - p0; }
                else
                {
                    int a = p0; if (!begin) while (a < p1 && s[a] == d[off + a + d0]) a++; int b = p1; if (!last) while (b > a && s[b - 1] == d[off + b - 1 + d1]) b--;
                    Buffer.BlockCopy(s, p0, r, p0 + d0, a - p0); Buffer.BlockCopy(s, b, r, b + d1, p1 - b); known += a - p0 + p1 - b; int from = a + d0, to = b + d1;
                    if (a == b) Buffer.BlockCopy(d, off + from, r, from, to - from);
                    else
                    {   // both liveries differ here and bytes are missing too: one cut is tried at every place, against what surrounds it in the team-mate's picture
                        int len = b - a, cut = d1 - d0; if (len < 200000) { long bad = 0; for (int i = a; i < b; i++) if (s[i] != d[off + i + d1]) bad++; long low = bad; int at = a; for (int i = a; i < b; i++) { if (s[i] != d[off + i + d1]) bad--; if (s[i] != d[off + i + d0]) bad++; if (bad < low) { low = bad; at = i + 1; } }
                            if (low < 0.6 * len || len < 64) { Buffer.BlockCopy(s, a, r, from, at - a); for (int i = at + d0; i < at + d1; i++) r[i] = d[off + i]; Buffer.BlockCopy(s, at, r, at + d1, b - at); } }
                    }
                }
                if (last) break; p0 = p1; d0 = d1; begin = false;
            }
            sure = (double)known / s.Length; return sure > 0.3 ? r : null;
        }
    }
}