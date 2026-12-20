// Repairs what is cut out of car and skin files: image headers, runs of zeros in images, 255-byte gaps in meshes.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace R3E
{
    /// <summary>How much of the PC the tool may use.</summary>
    public static class Limits { public static int Threads = 2; public static void Calm() { try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal; } catch { } } }

    /// <summary>One picture as pixels.</summary>
    public sealed class Shot { public byte[] Px; public int W, H; }

    public unsafe sealed partial class Archive
    {
        // ---------------------------------------------------------------- textures
        static readonly SemaphoreSlim Heavy = new SemaphoreSlim(1);      // one large rebuild at a time keeps memory low

        /// <summary>Recognises the two ways image headers are cut. Returns where the image data ends, or -1.</summary>
        long FindCut(Texture t)
        {
            long h = t.Offset; if (h + 160 > N || t.Size < 136 || t.Size > 400000000) return -1;
            int lost = At(h, "S |") ? 2 : At(h, "DS |") ? 1 : 0; long pf = lost > 0 ? h + 76 - lost : h;
            if (P[h] == 0)
            {   // the start of the header is 76 zeros, stored shorter; how much shorter tells the rate of this file
                int z = 0; while (z < 76 && P[h + z] == 0) z++; bool zero = P[h - 1] == 0;        // the byte in front may or may not count as part of the run
                for (int q = 1; q < 250; q++) if (76 - ZeroFill.Cut(76, q) == z || zero && 77 - ZeroFill.Cut(77, q) == z + 1) { if (t.RateLo == 0) t.RateLo = q; t.RateHi = q; }
                if (t.RateLo == 0 || I32(h + z) != 32) t.RateLo = 0; else { t.RateLo = Math.Max(1, t.RateLo - 2); t.RateHi += 2; pf = h + z; lost = 3; }
            }
            if (lost == 0 && I32(pf) != 32)
            {   // or only the first letters of the header are gone, up to somewhere before or at the number of levels; the rate is not known then
                for (long o = h + 48; o <= h + 76; o++) if (I32(o) == 32 && P[o - 48] > 0 && P[o - 48] < 16 && Zeros(o - 47, o)) { pf = o; lost = 3; t.RateLo = 1; t.RateHi = 220; break; }
            }
            if (I32(pf) != 32) return -1;
            uint flags = (uint)I32(pf + 4); if (flags == 0 || flags > 0x3FFFF) return -1;
            if (lost == 3)
            {
                long caps = -1; for (long o = pf + 8; o < pf + 36 && caps < 0; o++) if (P[o + 1] == 16 && P[o + 3] == 0 && (P[o + 2] == 64 || P[o + 2] == 0) && (P[o] == 8 || P[o] == 10 || P[o] == 2 || P[o] == 0) && (flags != 4 || Zeros(pf + 5, o)) && (flags == 4 || o == pf + 32)) caps = o;
                if (caps >= 0) { t.DataAt = caps + (P[caps + 2] == 0 ? 2 : 3); t.HeadZeros = P[caps + 2] == 0 ? 18 : 17; }
                else if (flags == 4) { t.DataAt = pf + 5; t.HeadZeros = 47; }
                else { int k = 31; while (k > 4 && P[pf + k] == 0) k--; t.DataAt = pf + k + 1; t.HeadZeros = 51 - k; }
                if (flags != 4) { int bits = I32(pf + 12); if (bits != 8 && bits != 16 && bits != 24 && bits != 32) return -1; t.Header = new byte[128]; Buffer.BlockCopy(Data.Slice(pf, 32), 0, t.Header, 76, 32); }
            }
            else if (lost > 0)
            {
                var hd = new byte[128]; hd[0] = hd[1] = 68; Buffer.BlockCopy(Data.Slice(h, 111 - lost), 0, hd, lost, 111 - lost);     // the rest is zero and belongs to the first run
                t.Info = DdsInfo.Parse(hd);
                // the DXT letters are not stored either; the size tells which one it is
                if (flags == 4) foreach (uint cc in new[] { 0x31545844u, 0x35545844u }) if (t.Info.ExpectedSize != t.Size) { t.Info.FourCC = cc; Buffer.BlockCopy(BitConverter.GetBytes(cc), 0, hd, 84, 4); }
                if (t.Info.ExpectedSize != t.Size) return -1;
                t.Header = hd; t.HeadZeros = 17; t.DataAt = pf + 35;
            }
            else if (flags == 4)
            {
                bool kept = true; for (int k = 8; k < 20; k++) kept &= P[pf + k] == 0;
                t.DataAt = kept ? pf + 20 : pf + 8; t.HeadZeros = kept ? 0 : 12;
            }
            else
            {
                int bits = I32(pf + 12); if (bits != 8 && bits != 16 && bits != 24 && bits != 32) return -1;
                bool kept = true; for (int k = 35; k < 52; k++) kept &= P[pf + k] == 0;
                t.DataAt = kept ? pf + 52 : pf + 35; t.HeadZeros = kept ? 0 : 17; t.Header = new byte[128];
                Buffer.BlockCopy(Data.Slice(pf, 35), 0, t.Header, 76, 35);
            }
            long to = Math.Min(N, t.DataAt + t.Size + 4096), end = -1, next = -1;
            // smooth grey pictures contain runs of bytes that read like letters, so a real name is looked for first
            for (int pass = 0; pass < 2 && end < 0; pass++) for (long o = t.DataAt; o < to - 8 && end < 0; o++)
            {
                if (lost > 0 && lost < 3 && P[o] == 'o' && At(o, "object*")) { next = o; end = lost == 1 && P[o - 1] == '*' ? o - 1 : o; t.TailZeros = 0; break; }
                if (P[o + 2] != 0 || P[o + 3] != 0 || P[o + 1] > 3 || P[o] < 6 && P[o + 1] == 0) continue;
                int len = P[o] | P[o + 1] << 8; if (o + 4 + len > N || !RecordText(o + 4, len) || pass == 0 && !RealName(o + 4, len)) continue; if (pass == 0 && o - t.DataAt > t.Size + 160) break;
                long e = o; if (P[o + 4] != 'c' || !At(o + 4, "compiled_texture")) for (int k = 0; k < 2 && P[e - 1] == 1; k++) e--;
                next = e; bool gap = P[e - 1] == 0 && P[e - 2] == 0 && P[e - 3] == 0 && P[e - 4] == 0 && e - 4 >= t.DataAt;
                end = gap ? e - 4 : e; t.TailZeros = gap ? 0 : 4;
            }
            if (lost == 3)
            {   // here the words that start every record are a safer sign than anything that only looks like text
                long stop = Math.Min(N - 20, t.DataAt + t.Size + 600);
                for (long o = t.DataAt; o < stop; o++)
                {
                    byte c = P[o]; if (c != 'c' && c != 'o' && c != '/') continue;
                    if (c == 'c' ? At(o, "compiled_texture") : c == 'o' ? At(o, "one::Texture") || At(o, "one::Dx9Effect") || At(o, "one::Material") || At(o, "one::Technique") : At(o, "/art/") || At(o, "/cars/car_") || At(o, "/cars/motecs/") || At(o, "/fx/") || At(o, "/animation/")) { next = o; end = o - 4 > t.DataAt && I32(o - 4) > 2 && I32(o - 4) < 300 ? o - 4 : o; break; }
                }
            }
            if (lost == 3 && end >= t.DataAt) { end = LeftOver(Math.Max(t.DataAt, end - 260), end); t.TailZeros = 0; }
            if (end < t.DataAt) return -1;
            t.DataLen = (int)(end - t.DataAt); t.Lost = lost; if (t.DataLen > t.Size + 160) return -1;
            if (lost == 0 || lost == 3) { t.Info = Guess(t).FirstOrDefault(); if (t.Info == null) return -1; }
            return next;
        }

        /// <summary>
        /// In these files a picture is followed by the tail of a text that also stands complete a little later (path, material).
        /// Returns where the first such tail starts, which is where the picture ends.
        /// </summary>
        long LeftOver(long from, long end)
        {
            var texts = new HashSet<string> { "one::Dx9Effect", "one::Texture" };
            for (long o = from; o < Math.Min(N - 320, end + 900); o++)
            {
                int len = P[o] | P[o + 1] << 8; if (P[o + 2] != 0 || P[o + 3] != 0 || len < 8 || len > 300) continue;
                bool ok = true; for (int k = 0; k < len && ok; k++) ok = P[o + 4 + k] >= 32 && P[o + 4 + k] < 127; if (ok) texts.Add(Latin.GetString(Data.Slice(o + 4, len)));
            }
            long first = end;
            for (long o = from; o < Math.Min(N - 20, end + 300); o++)
            {   // the path of the next picture itself, which often lacks its first letters
                if (P[o] != 'c' || !At(o, "compiled_texture")) continue; string own = TailBefore(o - 4); int k = -1;
                foreach (string mark in new[] { "/_cars/textures/", "/art/", "cars/textures/", "/textures/" }) if (k < 0) k = own.IndexOf(mark, StringComparison.Ordinal);
                if (k >= 0) { for (int q = 3; q >= 0 && k > 0 && own[k - 1] == "/art"[q]; q--) k--; long at = o - 8 - own.Length + k; if (at - 4 >= from && I32(at - 4) == own.Length - k) at -= 4; if (at >= from && at < first) first = at; }
                else { int q = own.Length; while (q > 0 && (char.IsLetterOrDigit(own[q - 1]) || own[q - 1] == '_' || own[q - 1] == '.' || own[q - 1] == '/')) q--; long at = o - 8 - own.Length + q; if (own.Length - q > 3 && at >= from && at < first) first = at; }
                break;
            }
            // sometimes it is a piece from the middle of such a text
            string near = Latin.GetString(Data.Slice(from, (int)(end - from)));
            for (int k = 0; k + 8 <= near.Length && from + k < first; k++)
            {
                bool ok = true; for (int q = 0; q < 8 && ok; q++) ok = near[k + q] >= 32 && near[k + q] < 127; if (!ok) continue;
                string piece = near.Substring(k, 8); if (texts.Any(v => v.Contains(piece))) first = from + k;
            }
            foreach (string x in texts)
            {
                int need = x.EndsWith(".psd") || x.EndsWith(".dds") || x.EndsWith(".tga") ? 3 : 6;
                for (long o = from + need; o <= Math.Min(N, end + 60); o++)
                {
                    int k = 0; while (k < x.Length && o - 1 - k >= from && P[o - 1 - k] == x[x.Length - 1 - k]) k++; if (k < need) continue;
                    long at = o - k; if (k == x.Length && at - 4 >= from && I32(at - 4) == k) at -= 4; if (at < first) first = at; break;
                }
            }
            return first;
        }

        bool Zeros(long from, long to) { for (long o = from; o < to; o++) if (P[o] != 0) return false; return true; }

        bool RecordText(long o, int len)
        {
            // block data such as 55 55 55 reads as "UUU": ask for a separator and some variety
            int kinds = 0; ulong a = 0, b = 0; bool sep = false;
            for (int k = 0; k < len; k++) { byte c = P[o + k]; if (c < 128) { ulong bit = 1UL << (c & 63); if (c < 64) { if ((a & bit) == 0) kinds++; a |= bit; } else { if ((b & bit) == 0) kinds++; b |= bit; } } sep |= c == 47 || c == 46 || c == 95 || c == 58; if (!NameChar(c) && c != (byte)':' && c != (byte)' ' && c != (byte)'(' && c != (byte)')' && c != (byte)'+' && c != (byte)'&' && c != (byte)'#' && c != (byte)',' && c != (byte)'\'') return false; }
            return sep && kinds > 3;
        }

        /// <summary>Tells real record names (/fx/car, compiled_texture, wheel.fx) from picture data such as "/abbbcccdd".</summary>
        bool RealName(long o, int len)
        {
            if (len < 6) return false; int low = 0, jump = 0, slash = 0; bool tail = P[o + len - 3] == 46 && P[o + len - 2] == 102 && P[o + len - 1] == 120;
            for (int k = 0; k < len; k++) { byte c = P[o + k]; if (c >= 97 && c <= 122) low++; if (c == 47) slash++; if (k > 0) jump += Math.Abs(c - P[o + k - 1]); }
            return (len >= 12 || tail || slash > 1) && low >= len * 0.5 && jump >= 6 * (len - 1);
        }

        static int KindOf(DdsInfo i) { if ((i.Flags & 4) != 0) return i.Format == "DXT1" ? 1 : i.Format == "DXT5" ? 2 : -1; return i.Bits == 8 ? 0 : i.Bits == 16 ? 3 : i.Bits == 32 ? 4 : i.Bits == 24 ? 5 : -1; }

        /// <summary>Every picture size and format that gives exactly the stored number of bytes, most usual first.</summary>
        List<DdsInfo> Guess(Texture t)
        {
            var r = new List<DdsInfo>(); var rank = new List<int>(); int bits = t.Header == null ? 0 : BitConverter.ToInt32(t.Header, 88);
            foreach (int kind in bits == 0 ? new[] { 1, 2 } : new[] { bits == 8 ? 0 : bits == 16 ? 3 : bits == 32 ? 4 : 5 })
                for (int a = 0; a < 14; a++) for (int b = 0; b < 14; b++) foreach (int way in new[] { 0, 1, 2 })
                        {
                            int full = Math.Max(a, b) + 1, small = Math.Min(a, b) + 1, mips = way == 0 ? small : way == 1 ? full : 1;
                            if (way == 1 && full == small || way == 2 && mips == small) continue;
                            if (ZeroFill.ChainSize(kind, 1 << a, 1 << b, mips) != t.Size - 128) continue;
                            r.Add(DdsInfo.Make(kind, 1 << a, 1 << b, mips, t.Header)); rank.Add(Math.Abs(a - b) * 2 + (a < b ? 1 : 0) + way * 10);
                        }
            return r.Select((x, i) => new { x, i }).OrderBy(q => rank[q.i]).Select(q => q.x).ToList();
        }

        /// <summary>The complete DDS file of a texture whose stored form is cut; null for untouched ones.</summary>
        public byte[] Rebuilt(Texture t)
        {
            if (!t.Cut) return null; if (t.From != null && t.From != this) return t.From.Rebuilt(t);
            lock (t.Gate)
            {
                if (t.Own != null) return t.Own;
                t.Own = Store.Load(this, t); if (t.Own != null) return t.Own;
                bool large = t.DataLen > 600000; if (large) while (!Heavy.Wait(100)) ZeroFill.Check(); else ZeroFill.Check();
                try { t.Own = Rebuild(t); } finally { if (large) { Heavy.Release(); GC.Collect(); } }
                Store.Save(this, t); return t.Own;
            }
        }

        /// <summary>Frees the memory of a rebuilt texture; it is rebuilt again when needed.</summary>
        public void Forget(Texture t) { lock (t.Gate) t.Own = null; }

        public bool Ready(Texture t) { if (t.From != null && t.From != this) return t.From.Ready(t); return t.Own != null || Store.Has(this, t); }

        /// <summary>
        /// Rebuilding a texture takes long, so each result is kept in the temporary folder of Windows. The preview and
        /// the export then need it only once. The oldest files are removed when the folder grows over 3 GB.
        /// </summary>
        static class Store
        {
            static readonly string dir = Place();
            static string Place()
            {   // finished pictures from the time when the program had another name stay in use
                string t = System.IO.Path.GetTempPath(), now = System.IO.Path.Combine(t, "R3E Tool"), old = System.IO.Path.Combine(t, "R3EAssetTool"); if (System.IO.Directory.Exists(now) || !System.IO.Directory.Exists(old)) return now;
                try { System.IO.Directory.Move(old, now); return now; } catch (System.IO.IOException) { return old; } catch (UnauthorizedAccessException) { return old; }
            } static readonly object gate = new object();
            static string Name(Archive a, Texture t)
            {
                if (t.StoreName != null) return t.StoreName; byte[] s = a.Data.Slice(t.DataAt, t.DataLen);
                using (var sha = System.Security.Cryptography.SHA1.Create()) { string k = BitConverter.ToString(sha.ComputeHash(s)).Replace("-", ""); return t.StoreName = System.IO.Path.Combine(dir, (t.Lost > 0 ? "v5_" : "v6_") + k + "_" + t.Size + "_" + t.HeadZeros + "_" + t.TailZeros + "_" + t.Lost + "_" + t.Info.Width + "x" + t.Info.Height + ".tex"); }
            }
            public static bool Has(Archive a, Texture t) { try { return System.IO.File.Exists(Name(a, t)); } catch (Exception) { return false; } }
            public static byte[] Load(Archive a, Texture t)
            {
                try
                {
                    string f = Name(a, t); if (!System.IO.File.Exists(f)) return null;
                    using (var r = new System.IO.BinaryReader(new System.IO.Compression.DeflateStream(System.IO.File.OpenRead(f), System.IO.Compression.CompressionMode.Decompress)))
                    {
                        double q = r.ReadDouble(); string note = r.ReadString();
                        var d = new byte[t.Size]; int at = 0, n; while (at < d.Length && (n = r.Read(d, at, d.Length - at)) > 0) at += n; if (at < d.Length) return null;
                        t.Info = DdsInfo.Parse(d); t.Quality = q; t.Note = note; try { System.IO.File.SetLastWriteTimeUtc(f, DateTime.UtcNow); } catch (Exception) { } return d;
                    }
                }
                catch (Exception) { return null; }
            }
            public static void Save(Archive a, Texture t)
            {
                if (t.DataLen < 20000) return;
                try
                {
                    string f = Name(a, t), tmp = f + "." + Guid.NewGuid().ToString("N"); System.IO.Directory.CreateDirectory(dir);
                    using (var w = new System.IO.BinaryWriter(new System.IO.Compression.DeflateStream(System.IO.File.Create(tmp), System.IO.Compression.CompressionLevel.Fastest))) { w.Write(t.Quality); w.Write(t.Note ?? ""); w.Write(t.Own); }
                    lock (gate)
                    {
                        if (System.IO.File.Exists(f)) System.IO.File.Delete(tmp); else System.IO.File.Move(tmp, f);
                        var all = new System.IO.DirectoryInfo(dir).GetFiles("v*_*.tex").OrderBy(x => x.LastWriteTimeUtc).ToList(); long sum = all.Sum(x => x.Length); foreach (var x in all) { if (sum < 3000000000L) break; sum -= x.Length; x.Delete(); }
                    }
                }
                catch (Exception) { }
            }
        }

        int rateKnown, headKnown;
        /// <summary>How long the shortened header is in this file: the shortest one that several pictures share. 0 when that is not clear.</summary>
        int HeadOf()
        {
            if (headKnown == 0)
            {
                var runs = new List<int>(); foreach (var x in Textures.Where(v => v.Lost == 3 && v.HeadZeros == 47)) { int z = 0; while (z < 100 && z < x.DataLen && P[x.DataAt + z] == 0) z++; runs.Add(z); }
                headKnown = -1; if (runs.Count > 4 && runs.Count(r => r == runs.Min()) > 2) headKnown = runs.Min();
            }
            return Math.Max(0, headKnown);
        }
        /// <summary>How much this file shortens runs, in 1/256: the rate for which most runs in block pictures come from whole blocks.</summary>
        int RateOf(Texture t)
        {
            if (rateKnown > 0) return rateKnown; const int Top = 250;
            var hits = new double[256]; int seen = 0;
            foreach (var x in Textures.Where(v => v.Lost == 3 && v.Header == null))
            {
                var h = new int[2000]; long e = x.DataAt + x.DataLen; for (long o = x.DataAt; o < e;) { if (P[o] != 0) { o++; continue; } long q = o; while (q < e && P[q] == 0) q++; if (q - o < 2000) h[q - o]++; o = q; }
                for (int q = 1; q <= Top; q++)
                {
                    // hits beyond what chance would give
                    int least = t.RateLo > 180 ? 5 : 25, last = 0; double all = 0, got = 0, kinds = 0, range = 0; for (int L = least; L < 600; L++) if (L % 8 != 0) { all += h[L]; range++; }
                    for (int len = 40; ; len += 8) { int L = len - ZeroFill.Cut(len, q); if (L >= 600) break; if (L < least || L % 8 == 0 || L == last) continue; last = L; got += h[L]; kinds++; }
                    hits[q] += got - all * kinds / range; if (q == 1) seen += (int)all;
                }
                if (seen > 20000) break;
            }
            // the header tells it too, unless its own start is cut off
            Func<Func<int, bool>, int> top = fit => Enumerable.Range(1, Top).Where(fit).OrderByDescending(q => hits[q]).FirstOrDefault();
            int any = top(q => true), near = top(q => q >= t.RateLo && q <= t.RateHi), best = t.RateLo > 180 || near > 0 && hits[near] >= hits[any] * 0.5 ? near : any;
            return rateKnown = best;
        }

        /// <summary>Pictures whose zero runs were only shortened.</summary>
        byte[] Lengthen(Texture t, byte[] s, int body)
        {
            int lead = t.HeadZeros;
            if (s.Length > body + lead && s.Length <= body + lead + 64) Array.Resize(ref s, body + lead); int rate = RateOf(t); if (lead == 47 && HeadOf() > 0)
            {
                int first = 0, usual = HeadOf(); while (first < s.Length && s[first] == 0) first++;
                if (first == usual) { s = s.Skip(first).ToArray(); lead = 0; } else if (47 - ZeroFill.Cut(47, rate) != usual) lead = usual;
            }
            // the small levels stand at the end of the data and tell which size and format it is
            double low = double.MaxValue; DdsInfo info = null; var all = Guess(t); byte[] whole = s, use = s;
            if (t.Header == null) { double even = BlockRatio(s); var one = all.Where(c => KindOf(c) == (even > 1 ? 1 : 2)).ToList(); if ((even > 1.06 || even < 0.94) && one.Count > 0) all = one; }
            // the text behind the picture can hide its last bytes or look like part of it, so ends close by are tried when nothing fits
            if (t.Header != null && BitConverter.ToInt32(t.Header, 88) == 32 && s.Length > 4000)
            {   // 4 bytes a pixel: where the solid fourth byte stands shows whether one to three foreign bytes follow the picture
                var solid = new int[4]; for (int k = 0; k < Math.Min(40000, s.Length); k++) if (s[s.Length - 1 - k] == 255) solid[k & 3]++;
                int at = Array.IndexOf(solid, solid.Max()); if (at > 0 && solid[at] > solid[0] * 1.5) { Array.Resize(ref s, s.Length - at); whole = use = s; }
            }
            int plain = body + lead - ZeroFill.Cut(lead, rate) - whole.Length; if (Math.Abs(plain) > 64) plain = 0;        // the length if only the header got shorter
            foreach (int pad in new[] { 0, plain, 1, 2, 3, -1, -2, -3, 4, -4, -5, -6, -7, -8 }) { if (pad != 0 && (low < 12 && pad != plain || whole.Length == body + lead) || whole.Length + pad > body + lead) continue; s = whole; if (pad != 0) Array.Resize(ref s, s.Length + pad); int place = 0; foreach (var c in all)
            {
                double v = 1000; int kind = KindOf(c);
                if (c.Mips >= 3 && s.Length == body + lead)
                {   // nothing is missing, so larger levels can be compared directly
                    int cut = 0; while (cut + 4 < c.Mips && ZeroFill.ChainSize(kind, Math.Max(1, c.Width >> cut), Math.Max(1, c.Height >> cut), c.Mips - cut) > 400000) cut++;
                    var z = new ZeroFill(kind, Math.Max(1, c.Width >> cut), Math.Max(1, c.Height >> cut), c.Mips - cut); var end = new byte[z.Total]; Buffer.BlockCopy(s, s.Length - z.Total, end, 0, z.Total); v = z.Unshrink(end, 0, rate) ? z.Mismatch(0, 20) : 1000;
                }
                else if (c.Mips >= 3)
                {
                    int cut = 0; while (cut + 4 < c.Mips && ZeroFill.ChainSize(kind, Math.Max(1, c.Width >> cut), Math.Max(1, c.Height >> cut), c.Mips - cut) > 60000) cut++;
                    var z = new ZeroFill(kind, Math.Max(1, c.Width >> cut), Math.Max(1, c.Height >> cut), c.Mips - cut) { Tail = true }; int have = Math.Min(s.Length, z.Total); var end = new byte[have]; Buffer.BlockCopy(s, s.Length - have, end, 0, have);
                    v = z.Unshrink(end, 0, rate) ? z.LastCost : 1000;
                }
                v = (v + 0.5) * (1 + 0.03 * place++); if (pad != 0 && pad != plain) v *= 1.3; else if (plain != 0 && pad == plain) v *= 0.95; if (v < low) { low = v; info = c; use = s; }
            } }
            s = use; 
            if (info == null) return null; var f = new ZeroFill(KindOf(info), info.Width, info.Height, info.Mips);
            bool done = false; double least = 9; ZeroFill pick = null;
            for (int way = 0; way < 4; way++)
            {
                var z = new ZeroFill(KindOf(info), info.Width, info.Height, info.Mips) { Wide = way == 1 || way == 3 ? 5 : 1, Slack = way > 1 ? 60 : 0 };
                if (z.Unshrink(s, lead, rate)) { double v = z.Disagreement(0, 3) + (z.Left == 0 ? 0 : 0.05); if (v < least) { least = v; pick = z; } } if (least < 0.1) break;
            }
            if (pick != null) { f = pick; done = true; } if (!done || (t.Quality = f.Disagreement(0, 3)) > 0.3)
            {   // something else is missing: the same picture often stands complete in another file
                bool turn = t.DataLen > 600000; if (turn) Heavy.Release(); byte[] twin; try { twin = SecondCopy(t, body); } finally { if (turn) Heavy.Wait(); }
                if (twin != null) return twin; if (!done) { f = new ZeroFill(KindOf(info), info.Width, info.Height, info.Mips); if (!f.Slip(s, lead) || f.Disagreement(0, 3) > 0.2) return null; }
            }
            t.Info = info; t.Quality = f.Disagreement(0, 3); t.Raw = t.Quality + (f.Left == 0 ? 0 : 1); if (f.Runs == 0) { t.Quality = 0; t.Note = "header rebuilt"; return f.Out; }        // nothing is missing inside, so nothing is touched
            if (t.Quality > 0.03) { f.Mend(40); t.Quality = f.Disagreement(0, 3); } if (f.Exact) f.Straighten(); t.Note = "rebuilt"; return f.Out;
        }

        public static int TryBytes = 60000; public static float TryPrune = 500;
        byte[] Rebuild(Texture t)
        {
            byte[] s = Data.Slice(t.DataAt, t.DataLen); int body = (int)t.Size - 128; byte[] img = null;
            if (t.Lost == 3) img = Lengthen(t, s, body);
            else if (t.Lost > 0)
            {
                int lead = t.HeadZeros, miss = body + lead - s.Length, kind = KindOf(t.Info);
                if (miss <= 0) { img = new byte[body]; Buffer.BlockCopy(s, lead, img, 0, body); t.Note = "header repaired"; }
                else if (kind >= 0)
                {
                    var z = new ZeroFill(kind, t.Info.Width, t.Info.Height, t.Info.Mips);
                    if (z.Total == body && (z.Stretch(s, lead, 8) || z.Stretch(s, lead, 600) || kind == 3 && z.Stretch(s, lead, 3000))) {
                        img = z.Out; t.Note = "rebuilt"; t.Quality = z.Disagreement(0, 3);
                        if (t.Quality > 0.15 && z.Slip(s, lead)) { double q = z.Disagreement(0, 3); if (q < t.Quality) { img = z.Out; t.Quality = q; } }
                    }
                    else if (z.Total == body && z.Slip(s, lead) && z.Disagreement(0, 3) < 0.15) { img = z.Out; t.Note = "rebuilt"; t.Quality = z.Disagreement(0, 3); }
                    else if (z.Total == body && s.Length > 0) {
                        // the second copy may have to be rebuilt too and needs the turn that this texture holds
                        bool turn = t.DataLen > 600000; if (turn) Heavy.Release(); try { img = SecondCopy(t, body); } finally { if (turn) Heavy.Wait(); }
                        if (img == null) { img = Search(t, t.Info, s); t.Note = "rebuilt"; if (t.Quality > 0.3) { img = null; t.Quality = 0; } } }
                }
            }
            else
            {
                if (s.Length == 0) { img = new byte[body]; t.Note = "all black"; }
                else
                {
                    if (s.Length > body && s.Length <= body + 8) Array.Resize(ref s, body);
                    if (s.Length <= body)
                    {
                        DdsInfo best = PickSize(t, s);
                        img = Search(t, best, s); if (img != null) { t.Info = best; t.Note = s.Length == body ? "header rebuilt" : "rebuilt"; }
                    }
                }
            }
            if (img == null) throw new InvalidOperationException("this image could not be rebuilt");
            if (t.Quality > 0.15) t.Note += ", visible errors possible";
            var r = new byte[t.Size]; Buffer.BlockCopy(t.Info.ToHeader(), 0, r, 0, 128); Buffer.BlockCopy(img, 0, r, 128, body); return r;
        }

        /// <summary>Width, height and format of a picture whose header is damaged: the choice whose small levels fit together best.</summary>
        DdsInfo PickSize(Texture t, byte[] s)
        {
            if (t.Sure != null) return t.Sure; int body = (int)t.Size - 128;
                        DdsInfo best = t.Info; var all = Guess(t);
                        if (t.Header == null)
                        {   // the kind of blocks is not stored: 8-byte blocks repeat after 8 bytes, 16-byte blocks after 16
                            double even = BlockRatio(s); var one = all.Where(c => KindOf(c) == (even > 1 ? 1 : 2)).ToList(); if ((even > 1.06 || even < 0.94) && one.Count > 0) all = one; best = all[0];
                        }
                        if (all.Count > 1)
                        {
                            double low = double.MaxValue;
                            for (int k = 0; k < all.Count; k++)
                            {
                                var c = all[k]; var z = new ZeroFill(KindOf(c), c.Width, c.Height, c.Mips); int top = 0, sum = 0;
                                for (int m = c.Mips - 1; m >= 0 && sum < TryBytes; m--) { sum += z.Levels[m].Size; top = m; }
                                double v = c.Mips < 3 ? 60 : z.Run(s, t.HeadZeros, t.TailZeros, s.Length == body ? 0 : top, TryPrune) ? z.Mismatch(s.Length == body ? 0 : top, s.Length == body ? 20 : 4) : 1e6;
                                v = (v + (s.Length == body ? 0.1 : 2)) * (1 + (s.Length == body ? 0.01 : 0.04) * k); if (v < low) { low = v; best = c; }
                            }
                        }
            t.Sure = best; return best;
        }

        /// <summary>True when only the header has to be repaired, or the picture is small: that takes no time.</summary>
        public bool Quick(Texture t) { return t.From != null && t.From != this ? t.From.Quick(t) : t.Lost == 3 || t.DataLen <= 0 || t.DataLen >= t.Size - 128 || t.Size < 100000; }

        /// <summary>
        /// A small version of a damaged picture within a second or so: the rebuild works from the small levels up, so it can stop early.
        /// Null when the small levels alone do not give a sensible picture.
        /// </summary>
        public List<Shot> Sketch(Texture t, int edge)
        {
            if (t.From != null && t.From != this) return t.From.Sketch(t, edge); if (t.Lost == 3) return null; int body = (int)t.Size - 128; if (t.DataLen <= 0 || t.DataLen >= body) return null;
            byte[] s = Data.Slice(t.DataAt, t.DataLen); var i = t.Lost > 0 ? t.Info : PickSize(t, s); int kind = KindOf(i); if (kind < 0) return null;
            var z = new ZeroFill(kind, i.Width, i.Height, i.Mips); int top = 0; while (top + 2 < i.Mips && Math.Max(i.Width, i.Height) >> top > edge) top++; if (top == 0 || z.Total != body) return null;
            if (!z.Run(s, t.HeadZeros, t.TailZeros, top, 300) || z.Disagreement(top, 3) > 0.2) return null;
            var r = new List<Shot>();
            for (int m = top; m < i.Mips; m++) { var x = new Shot(); x.Px = i.Decode((o, n) => { var b = new byte[n]; Buffer.BlockCopy(z.Out, (int)o - 128, b, 0, n); return b; }, m, out x.W, out x.H); r.Add(x); }
            return r;
        }

        /// <summary>Some grey pictures are stored twice, in two formats. The other one can stand in for a damaged one.</summary>
        byte[] SecondCopy(Texture t, int body)
        {
            if (t.Name == null || t.Info.Format != "A8" && t.Info.Format != "L8") return null; Func<string, string> stem = n => System.Text.RegularExpressions.Regex.Replace(n, @"\.\w+$", "");
            var o = Textures.FirstOrDefault(x => x != t && x.Name != null && x.Intact && x.Info.CanDecode && x.Info.Format.StartsWith("DXT", StringComparison.Ordinal) && x.Info.Width == t.Info.Width && x.Info.Height == t.Info.Height && x.Info.Mips >= t.Info.Mips && stem(x.Name) == stem(t.Name)); if (o == null) return null;
            var r = new byte[body]; int at = 0; bool had = !o.Cut || Ready(o);
            for (int m = 0; m < t.Info.Mips; m++) { int w, h; byte[] px = Pixels(o, m, out w, out h); if (at + w * h > body) return null; for (int i = 0; i < w * h; i++) r[at++] = px[4 * i + 1]; }
            if (!had) Forget(o); if (at != body) return null; t.Quality = 0; t.Note = "taken from its second copy"; return r;
        }

        /// <summary>Full search for the places where zeros were taken out; wider and slower when the first try does not fit.</summary>
        static byte[] Search(Texture t, DdsInfo best, byte[] s)
        {
            int kind = KindOf(best); ZeroFill done = null; double score = 2;
            var wide = kind == 1 || kind == 2 ? new[] { 300f, 1500f, 5000f } : new[] { 600f, 2000f, 8000f };
            foreach (float prune in wide)
            {
                var z = new ZeroFill(kind, best.Width, best.Height, best.Mips); if (!z.Run(s, t.HeadZeros, t.TailZeros, 0, prune, prune < wide[wide.Length - 1])) continue;
                double q = z.Disagreement(0, 3) + (z.Exact ? 0 : 0.005); if (q < score) { score = q; done = z; }
                // a wrong start gives high numbers; only then is a wider search worth its time
                if (q < 0.015 || z.Exact && q < 0.05 || prune > wide[0] && (q < 0.08 || s.Length > 6000000)) break;
            }
            if (done == null) return null;
            if (!done.Exact && score > 0.006 || score > 0.03) done.Mend(40);
            // a picture that came out poorly has coloured specks where bytes stand a little off; they are smoothed away
            if (kind >= 3 || score > 0.03) done.Clean(40); if (done.Exact) done.Straighten();
            t.Quality = done.Disagreement(0, 3); return done.Out;
        }

        static double BlockRatio(byte[] s)
        {
            long a = 1, b = 1; for (int i = 0; i + 16 < s.Length; i++) { byte c = s[i]; if (c == 0 || c == 255) continue; if (c == s[i + 8]) a++; if (c == s[i + 16]) b++; }
            return (double)a / b;
        }

        // ---------------------------------------------------------------- meshes
        bool Good(Mesh m, byte* v)
        {
            foreach (int u in m.Units)
            {
                float* f = (float*)(v + u); float l = f[0] * f[0] + f[1] * f[1] + f[2] * f[2];
                if (!(l > 0.8f && l < 1.2f || l < 1e-6f || l > 2.9f && l < 3.1f)) return false;
            }
            foreach (int u in m.Floats) { float f = Math.Abs(*(float*)(v + u)); if (!(f < 20000) || f != 0 && f < 1.2e-38f) return false; }
            return true;
        }

        /// <summary>
        /// Gaps in meshes are always 255 bytes (or a multiple): the end of a block that repeats earlier data.
        /// The bytes in front of a gap therefore occur earlier too, and what follows there is what is missing.
        /// </summary>
        bool RepairMesh(Mesh m, long next)
        {
            forced = null; lastMiss = 0; if (!RepairFirst(m, next)) return false;
            for (int go = 0; go < 3 && m.NormalAt >= 0 && m.Own != null && sizes.Count > 1 && Reseat(m); go++) { }
            forced = null; return true;
        }
        int gapRate = -1;
        /// <summary>Size of a gap of k pieces: 255 bytes each, and in files that only shorten things, the share of 255 that the file takes away.</summary>
        long Gap(long k)
        {
            if (gapRate < 0) { var t = Textures.FirstOrDefault(x => x.Lost == 3); gapRate = t == null ? 256 : RateOf(t); }
            return k * 255 * gapRate / 256;
        }
        /// <summary>True for a total that is made of whole gaps; every gap is rounded down by itself.</summary>
        bool IsSum(long size) { if (Gap(1) == 255) return size % 255 == 0; if (Gap(1) < 1) return false; long k = size / Gap(1); while (k > 0 && Gap(k) >= size) { if (k * Gap(1) <= size) return true; k--; } return false; }
        readonly List<KeyValuePair<Mesh, long>> torn = new List<KeyValuePair<Mesh, long>>(); readonly List<long> tornMiss = new List<long>();
        /// <summary>What is missing in all damaged meshes together shows the exact rate of the file. When it differs from the first estimate, they are repaired again.</summary>
        void SettleRate()
        {
            var first = Textures.FirstOrDefault(x => x.Lost == 3); rateKnown = 0; headKnown = 0; if (first == null) return;
            int vote = RateOf(first), used = gapRate, best = vote; double top = double.MinValue; var miss = tornMiss.Where(x => x > 0).ToList(); if (miss.Count < 2) return;
            for (int q = Math.Max(1, vote - 10); q <= Math.Min(255, vote + 10); q++)
            {
                gapRate = q; double sum = -0.05 * Math.Abs(q - vote), unit = Gap(1);
                foreach (long x in miss) { if (!IsSum(x)) continue; double width = Gap((long)(x / unit)) - (long)(x / unit) * unit + 1; if (width < unit / 2) sum += Math.Log(unit / width); }
                if (sum > top) { top = sum; best = q; }
            }
            rateKnown = gapRate = best; if (best == used) return;
            foreach (var p in torn)
            {
                var m = p.Key; if (m.Own != null) m.Own.Dispose(); m.Own = null; m.Harm = null; m.Gaps = 0; m.Note = null; m.Sphere = null; m.Intact = false; m.Problem = "geometry is damaged in the game file";
                RepairMesh(m, p.Value);
            }
        }
        bool IsGap(long size) { if (Gap(1) == 255) return size % 255 == 0; long k = Math.Max(0, size * 256 / (255 * gapRate) - 1); while (Gap(k) < size) k++; return Gap(k) == size; }
        /// <summary>One gap that was filled: where, how many bytes, and the first whole point behind it.</summary>
        sealed class Hole { public long At, Resume; public int Size; public bool Points; }
        [ThreadStatic] static List<Hole> sizes; [ThreadStatic] static int[] forced; [ThreadStatic] static long usedNext, usedMore; [ThreadStatic] static bool usedFix; [ThreadStatic] static long lastMiss;

        /// <summary>How badly a triangle fits the stored directions when its points are read s places further on; -1 when they lie outside a..b.</summary>
        static double Misfit(Mesh m, uint* ix, int t, int a, int b, int s)
        {
            byte* V = m.Own.Ptr; int st = m.Stride; long A = (long)ix[3 * t] + s, B = (long)ix[3 * t + 1] + s, C = (long)ix[3 * t + 2] + s; if (A < a || B < a || C < a || A >= b || B >= b || C >= b) return -1;
            float* p = (float*)(V + A * st + m.PosAt), q = (float*)(V + B * st + m.PosAt), r = (float*)(V + C * st + m.PosAt); var n = Vec.Cross(new Vec(q[0] - p[0], q[1] - p[1], q[2] - p[2]), new Vec(r[0] - p[0], r[1] - p[1], r[2] - p[2]));
            float l = n.Length; if (l < 1e-12f) return 1; double sum = 0;
            for (int k = 0; k < 3; k++) { float* o = (float*)(V + (k == 0 ? A : k == 1 ? B : C) * st + m.NormalAt); sum += (1 - Math.Min(1, Math.Abs(n.X * o[0] + n.Y * o[1] + n.Z * o[2]) / l)) / 3; }
            return sum;
        }
        static double Misfit(Mesh m) { uint* ix = (uint*)(m.Own.Ptr + (long)m.VertexCount * m.Stride); double sum = 0; for (int t = 0; t < m.IndexCount / 3; t++) sum += Math.Max(0, Misfit(m, ix, t, 0, m.VertexCount, 0)); return sum; }
        /// <summary>
        /// A gap of 64 bytes and one of 64 + two points both leave the points lined up; the next gap then takes up the difference and
        /// all points in between sit at the wrong numbers. Their directions do not fit the triangles then, and other sizes are tried.
        /// </summary>
        bool Reseat(Mesh m)
        {
            var g = sizes; int n = g.Count(x => x.Points), st = m.Stride; if (n < 2) return false; double best = 0; int[] pick = null;
            // per section and shift: how badly its triangles fit now and how badly they would fit
            const int R = 12; var now = new double[n - 1, 2 * R + 1]; var was = new double[n - 1, 2 * R + 1]; var tris = new int[n - 1, 2 * R + 1]; var firm = new bool[n - 1]; bool any = false;
            uint* ix = (uint*)(m.Own.Ptr + (long)m.VertexCount * st); int T = m.IndexCount / 3; var mine = new List<int>[n - 1]; var from = new int[n - 1]; var to = new int[n - 1];
            for (int j = 0; j < n - 1; j++) { mine[j] = new List<int>(); from[j] = (int)((g[j].Resume + st - 1) / st); to[j] = (int)(g[j + 1].At / st); }
            for (int t = 0; t < T; t++)
            {
                long a = Math.Min(ix[3 * t], Math.Min(ix[3 * t + 1], ix[3 * t + 2])), b = Math.Max(ix[3 * t], Math.Max(ix[3 * t + 1], ix[3 * t + 2])); if (b - a > 4000) continue;
                int lo = 0, hi = n - 2; while (lo < hi) { int mid = (lo + hi + 1) / 2; if (from[mid] <= a + R) lo = mid; else hi = mid - 1; }
                for (int j = lo; j >= 0 && j > lo - 3; j--) if (a + R >= from[j] && b - R < to[j]) mine[j].Add(t);
            }
            for (int j = 0; j < n - 1; j++)
            {
                double own = 0; int seen = 0; foreach (int t in mine[j]) { double e = Misfit(m, ix, t, from[j], to[j], 0); if (e >= 0) { own += e; seen++; } }
                if (seen > 0 && own < seen * 0.02) { firm[j] = true; continue; } if (seen > 8) any = true;
                for (int s = -R; s <= R; s++) foreach (int t in mine[j]) { double e = Misfit(m, ix, t, from[j], to[j], s); if (e < 0) continue; double o = Misfit(m, ix, t, from[j], to[j], 0); if (o < 0) continue; now[j, s + R] += e; was[j, s + R] += o; tris[j, s + R]++; }
            }
            if (!any) return false;
            for (int i = 0; i + 1 < n; i++) for (int s = -R; s <= R; s++)
                {
                    if (s == 0) continue; double w = 0, v = 0; int c = 0;
                    for (int j = i; j + 1 < n && !firm[j]; j++)
                    {   // sections i..j are read s points further on, so they move s points to the front
                        w += was[j, s + R]; v += now[j, s + R]; c += tris[j, s + R];
                        int g0 = g[i].Size - s * st, g1 = g[j + 1].Size + s * st; if (g0 <= 0 || g1 <= 0 || c < 12 || w < c * 0.03 || v > w * 0.4) continue;
                        double win = w - v; if (IsGap(g0)) win *= 1.04; if (IsGap(g1)) win *= 1.04; if (win > best) { best = win; pick = new[] { i, j + 1, g0, g1 }; }
                    }
                }
            if (pick == null) return false;
            var keep = new { m.Own, m.Harm, m.Gaps, m.Note, m.Sphere, sizes, forced }; double before = Misfit(m);
            forced = g.Select(x => x.Size).ToArray(); forced[pick[0]] = pick[2]; forced[pick[1]] = pick[3]; m.Own = null; m.Harm = null;
            long next = usedNext, left; budget = 60000000; effort = 800000000; bool ok = TryRepair(m, ref next, usedMore, false, usedFix, out left) && Misfit(m) < before * 0.9;
            if (ok) { keep.Own.Dispose(); return true; }
            if (m.Own != null && m.Own != keep.Own) m.Own.Dispose(); m.Own = keep.Own; m.Harm = keep.Harm; m.Gaps = keep.Gaps; m.Note = keep.Note; m.Sphere = keep.Sphere; m.Intact = true; m.Problem = null; sizes = keep.sizes; forced = keep.forced; return false;
        }

        bool RepairFirst(Mesh m, long next)
        {
            // some cars hold tiny or unusual direction vectors: if the numbers are sane but no direction has length 1, do not ask for it
            int sane = 0, unit = 0, tries = Math.Min(40, m.VertexCount); var units = m.Units;
            for (int k = 0; k < tries; k++)
            {
                byte* v = P + m.VertexOffset + (long)k * m.Stride; if (v + m.Stride > P + next) break; if (Good(m, v)) unit++;
                m.Units = new int[0]; if (Good(m, v)) sane++; m.Units = units;
            }
            if (sane > tries * 0.9 && unit < tries * 0.2) m.Units = new int[0];
            budget = 60000000; effort = 800000000; small = false; if (TryAll(m, next)) return true; small = true; if (TryAll(m, next)) return true;
            long left; return TryRepair(m, ref next, 0, true, false, out left);
        }
        [ThreadStatic] static bool small; [ThreadStatic] static long budget, effort; [ThreadStatic] static int oddLast;

        bool TryAll(Mesh m, long next)
        {
            long left = 0, more = 0, was = -1; bool fix = false; long end = next;
            // the size of a large hole is ambiguous; what is unexplained at the end tells how far off the choice was
            for (int go = 0; go < 5; go++)
            {
                if (TryRepair(m, ref end, more, false, fix, out left)) return true; if (left == 0) break;
                if (left > 0) { if (left == was) break; was = left; more += left; } else if (fix || left < -600) break; else { end += left; fix = true; more = 0; }       // the record ends earlier than assumed
            }
            return fix && small && TryRepair(m, ref end, 0, true, true, out left);
        }

        bool TryRepair(Mesh m, ref long next, long more, bool salvage, bool fix, out long left)
        {
            left = 0; bool grown = false; int oddSeen = 0; usedNext = next; usedMore = more; usedFix = fix; sizes = new List<Hole>();
            // the first mesh of every layout has a description of that layout between its bounding sphere and the next record
            long want = m.IndexOffset + 4L * m.IndexCount + 16, pick = -1;
            for (int d = 160; d >= 24 && pick < 0 && !fix; d--)
            {   // a layout description opens with 0, 1 and closes with FF 00 00 00 11
                if (I32(next - d) != 0 || I32(next - d + 4) != 1 || I32(next - 5) != 0x11 && I32(next - 9) != 0x11 && I32(next - 8) != 0x11 && I32(next - 7) != 0x11 && I32(next - 11) != 0x11 && I32(next - 12) != 0x11) continue;
                uint* last = (uint*)(P + next - d - 28); float* b = (float*)(P + next - d - 16);
                if (last[0] < m.VertexCount && last[1] < m.VertexCount && last[2] < m.VertexCount && b[3] > 1e-5f && b[3] < 1e5f && Math.Abs(b[0]) + Math.Abs(b[1]) + Math.Abs(b[2]) < 1e5f) pick = next - d;
            }
            for (int round = 0; round < 2 && pick < 0 && !fix; round++)
                for (int d = 0; d < 160 && pick < 0; d++)
                {
                    long gone = want - (next - d); if (gone < -64 || round == 0 && (gone <= 0 || !IsSum(gone))) continue;
                    uint* last = (uint*)(P + next - d - 28); if (last[0] >= m.VertexCount || last[1] >= m.VertexCount || last[2] >= m.VertexCount) continue;
                    float* b = (float*)(P + next - d - 16); if (!(b[3] > 1e-5f && b[3] < 1e5f) || !(Math.Abs(b[0]) + Math.Abs(b[1]) + Math.Abs(b[2]) < 1e5f)) continue;
                    int inside = 0; double far = 0; int seen = Math.Min(12, m.VertexCount);
                    for (int k = 0; k < seen; k++)
                    {
                        float* f = (float*)(P + m.VertexOffset + (long)k * m.Stride + m.PosAt); double x = f[0] - b[0], y = f[1] - b[1], z = f[2] - b[2], l = Math.Sqrt(x * x + y * y + z * z);
                        if (l <= b[3] * 1.02 + 0.02) { inside++; far = Math.Max(far, l); }
                    }
                    if (round == 0 && b[3] < 50 || inside > seen / 2 && far > b[3] * 0.05) pick = next - d;
                }
            if (pick > 0) next = pick;
            long vbytes = (long)m.VertexCount * m.Stride, total = vbytes + 4L * m.IndexCount;
            long have = next - 16 - m.VertexOffset, miss = total - have; lastMiss = miss;
            if (have < 64 || !salvage && (miss > total / 2 || miss > 255 * 4000) || total > 1000000000) { m.Problem += " (" + miss + " bytes)"; return false; }
            var own = new NativeBuffer(total); byte* O = own.Ptr, S = P + m.VertexOffset; int st = m.Stride, gaps = 0, guessed = 0; long q = 0, s = 0;
            var lostV = new HashSet<int>(); var lostI = new List<long>(); var harm = new Damage { Points = lostV }; bool ok = true; uint nv = (uint)m.VertexCount; float* sp = (float*)(P + next - 16);
            float sr = sp[3]; bool ball = sr > 0 && sr < 1e6f; double lim = (sr * 1.02 + 0.02) * (sr * 1.02 + 0.02);
            Func<long, bool> good = a =>
            {
                byte* v = (byte*)a; if (!Good(m, v)) return false; if (!ball) return true;
                float* f = (float*)(v + m.PosAt); double x = f[0] - sp[0], y = f[1] - sp[1], z = f[2] - sp[2]; return x * x + y * y + z * z <= lim;
            };
            Func<long, bool> goodIx = a => *(uint*)a < nv;
            while (q < total)
            {
                bool vert = q < vbytes; int unit = vert ? st : 4; var test = vert ? good : goodIx; long stop = vert ? vbytes : total;
                if (s + unit <= have && test((long)(S + s))) { NativeBuffer.Copy(S + s, O + q, unit); q += unit; s += unit; continue; }
                
                // where does the data continue to make sense after a gap?
                long bestLen = 0, bestC = 0, bestD = 0; int bestG = 0, anyG = 0; long resume = 0; int back = vert ? 2 * st : 400;
                var room = new byte[255 * 8 + 4 * st + 1024];
                fixed (byte* R = room)
                    for (int need = 10; need >= 4 && anyG == 0; need -= 6) for (int turn = 1; turn < 480 && bestLen == 0; turn++)
                    {
                        // usual gaps first, then one large hole that takes (nearly) everything that is missing
                        // and the small losses (or left-over bytes) that some newer files have
                        long gl; bool odd = false;
                        if (forced != null && sizes.Count < forced.Length) { if (turn > 1) break; gl = forced[sizes.Count]; odd = !IsGap(gl); }
                        else if (!small) { if (turn >= 80) break; gl = turn < 9 ? Gap(turn) : miss - Gap(turn - 9); }
                        else if (turn < 4) gl = Gap(turn); else if (turn < 330) { gl = turn < 324 ? turn - 3 : Gap(turn - 320); odd = turn < 324; } else if (turn < 401) gl = miss - Gap(turn - 330); else { gl = 400 - turn; odd = true; }
                        if (gl == 0 || anyG != 0 || !odd && (gl < 0 || gl > miss)) continue; int g = (int)gl;
                        // first unit that lies completely behind the gap, for a cut at the bad unit
                        long r0 = -1;
                        for (long u = q / unit * unit; u <= q + g + (g > 2040 || vert && g >= Gap(1) || forced != null ? 2048 : 2 * unit) && r0 < 0; u += unit)
                        {
                            if (u - q + s - g < s - back) continue; bool fine = true; int seen = 0;
                            for (long w = u; w < u + need * unit && w < stop && fine; w += unit, seen++) { long sv = s + w - q - g; fine = sv >= 0 && sv + unit <= have && test((long)(S + sv)); }
                            if (fine && seen >= Math.Min(need, (stop - u + unit - 1) / unit)) r0 = u;
                        }
                        if (r0 < 0) continue; if (forced == null && g > 2040 && !grown && more > 0 && g + more <= miss) { grown = true; g += (int)more; r0 += more; if (r0 >= stop) r0 = stop; }
                        if (forced == null && anyG == 0 && odd && g > 0 && ++oddSeen == oddLast && more > 0 && more < 2048 && more % st == 0 && !grown) { grown = true; g += (int)more; r0 = Math.Min(stop, r0 + more); }
                        if (anyG == 0) { anyG = g; resume = r0; }
                        if (g > 2040 || g < 0 || g < Gap(1) || budget <= 0) break; long cMin = Math.Max(16, q - back), cMax = Math.Min(q + unit, stop);
                        // stored bytes up to the end of the bad unit, in output positions
                        // the stored bytes of the bad unit are laid behind the finished output, so that everything before c can be read in one piece
                        NativeBuffer.Copy(S + s, O + q, Math.Max(0, Math.Min(cMax - q, have - s)));
                        for (long c = cMax; c >= cMin; c--)
                        {
                            if (c + g > total || c - q > have - s) continue;
                            ulong lo = *(ulong*)(O + c - 16), hi = *(ulong*)(O + c - 8); long dMax = Math.Min(c - 16, 70000);
                            budget -= dMax; for (long d = 4; d <= dMax && effort > 0; d += vert ? 1 : 4)
                            {
                                long src0 = c - 16 - d; if (*(ulong*)(O + src0 + 8) != hi || *(ulong*)(O + src0) != lo) continue;
                                long len = 16; byte* e1 = O + c - 8, e2 = e1 - d; while (len < 4000 && c - len - 8 - d >= 0 && *(ulong*)(e1 - len) == *(ulong*)(e2 - len)) len += 8; while (len < 4000 && c - len - 1 - d >= 0 && O[c - len - 1] == O[c - len - 1 - d]) len++; effort -= len / 8;
                                if (len <= bestLen || len < 40) continue;
                                // build the area and check it
                                long a0 = c / unit * unit, a1 = Math.Min(stop, (c + g + unit - 1) / unit * unit); if (a0 > q) a0 = q;
                                if (a1 - a0 > room.Length) continue; bool right = true; effort -= a1 - a0;
                                for (long x = a0; x < a1 && right; x++)
                                {
                                    byte b; if (x < c) b = O[x]; else if (x < c + g) { long y = x - d; b = y >= a0 ? R[y - a0] : O[y]; } else { long y = s + x - g - q; if (y < 0 || y >= have) { right = false; break; } b = S[y]; }
                                    R[x - a0] = b;
                                }
                                for (long w = a0; w < a1 && right; w += unit) right = test((long)(R + (w - a0)));
                                for (long w = a1; w < a1 + 8 * unit && w < stop && right; w += unit) { long y = s + w - g - q; right = y >= 0 && y + unit <= have && test((long)(S + y)); }
                                if (right) { bestLen = len; bestC = c; bestD = d; bestG = g; }
                            }
                        }
                    }
                gaps++;
                Action<long, long, long, long> keep = (from0, to0, left1, s0) =>
                {   // the gap cuts through two points: half of each may be left
                    if (left1 < 12 || left1 >= 2 * st || s0 < 0 || s0 + left1 > have) return; long s1 = s0 + left1;
                    Action<long, long> hint = (v, o) => { float* f = (float*)(S + o); var p = new Vec(f[0], f[1], f[2]); if (!(Math.Abs(p.X) + Math.Abs(p.Y) + Math.Abs(p.Z) < 1e4f)) return; List<Vec> l; if (!harm.Hints.TryGetValue((int)v, out l)) harm.Hints[(int)v] = l = new List<Vec>(); l.Add(p); };
                    var cut = new byte[left1]; for (int k = 0; k < left1; k++) cut[k] = S[s0 + k]; harm.Cuts.Add(new Cut { First = (int)(from0 / st), Last = (int)(to0 / st - 1), Left = cut });
                    if (m.PosAt == 0) hint(from0 / st, s0); foreach (int u in m.Floats) if (u > 0 && u + 12 <= st && st - u <= left1) hint(to0 / st - 1, s1 - st + u);
                };
                if (bestLen > 0)
                {
                    sizes.Add(new Hole { At = Math.Min(q, bestC), Resume = bestC + bestG, Size = bestG, Points = vert });
                    // cut may lie a little before the place where the damage showed
                    long c = bestC; if (c > q) { NativeBuffer.Copy(S + s, O + q, c - q); }
                    s += c - q; for (long x = c; x < c + bestG; x++) O[x] = O[x - bestD];
                    long end = (c + bestG + unit - 1) / unit * unit; if (end > stop) end = Math.Max(stop, c + bestG);
                    if (vert) { harm.Copies.Add(new[] { (int)(c / st), (int)Math.Min(m.VertexCount, (c + bestG + st - 1) / st), (int)bestLen }); if (end <= vbytes) keep(q, end, end - q - bestG, s - (c - q)); }
                    long rest = Math.Min(end - c - bestG, have - s); if (rest > 0) NativeBuffer.Copy(S + s, O + c + bestG, rest);
                    s += rest; q = end; miss -= bestG; continue;
                }
                for (long take = 0; take < 40 && anyG == 0 && vert; take++)
                {
                    long size = miss - Gap(take); if (size <= 0 || q + size <= vbytes - 2048) break;   // a large hole that reaches from the vertices into the triangle list
                    long u = Math.Max(vbytes, (q + size - vbytes + 3) / 4 * 4 + vbytes);
                    for (; u < total - 64 && anyG == 0; u += 4) { bool fine = true; for (int k = 0; k < 16 && fine; k++) fine = goodIx((long)(S + s + u + 4 * k - q - size)); if (fine) { anyG = (int)size; resume = u; } }
                }
                if (anyG == 0) { ok = false; break; }
                sizes.Add(new Hole { At = q, Resume = resume, Size = anyG, Points = vert && resume <= vbytes });
                guessed++; s += resume - q - anyG;
                if (vert && resume <= vbytes) keep(q, resume, resume - q - anyG, s - (resume - q - anyG));
                if (vert && resume < vbytes) harm.Maybe.Add((int)(resume / st));
                if (vert) for (long w = q; w < Math.Min(resume, vbytes); w += unit) { lostV.Add((int)(w / st)); }
                if (resume > vbytes) { lostI.Add(Math.Max(q, vbytes) - vbytes); lostI.Add(resume - vbytes); }
                for (long x = q; x < resume && x < total; x++) O[x] = 0;
                q = resume; miss -= anyG;
            }
            bool whole = ok && miss == 0 && s == have; oddLast = oddSeen;
            // every gap was explained but the sizes are a few bytes off: kept as it is when keeping only the certain part fails
            bool near = !whole && ok && salvage && Environment.GetEnvironmentVariable("NONEAR") == null && Math.Abs(miss) <= 16 && Math.Abs(have - s) <= 16 && q >= total;
            byte[] snap = null; List<long> snapI = null; HashSet<int> snapV = null; int snapG = gaps, snapQ = guessed;
            if (near) { snap = new byte[total]; System.Runtime.InteropServices.Marshal.Copy((IntPtr)O, snap, 0, (int)total); snapI = new List<long>(lostI); snapV = new HashSet<int>(lostV); }
            if (!whole && salvage)
            {   // keep what is certain: everything in front of the damage, and what lines up with the end of the record
                long known = Math.Min(q / st, m.VertexCount), got = 0; while (got < m.IndexCount && have - 4 * (got + 1) >= 0 && goodIx((long)(S + have - 4 * (got + 1)))) got++;
                for (long x = vbytes; x < total - 4 * got; x++) O[x] = 0; NativeBuffer.Copy(S + have - 4 * got, O + total - 4 * got, 4 * got);
                lostI.Clear(); if (got < m.IndexCount) { lostI.Add(0); lostI.Add(4 * (m.IndexCount - got)); }
                long from = m.VertexCount; if (got == m.IndexCount) { long at = have - 4 * got; while (from > known && at - st >= 0 && good((long)(S + at - st))) { at -= st; from--; NativeBuffer.Copy(S + at, O + from * st, st); } }
                for (long v = known; v < from; v++) { lostV.Add((int)v); for (int x = 0; x < st; x++) O[v * st + x] = 0; }
                whole = got > 2 && lostV.Count < m.VertexCount; guessed++; gaps = Math.Max(gaps, 1);
            }
            if (!whole && near)
            {
                System.Runtime.InteropServices.Marshal.Copy(snap, 0, (IntPtr)O, (int)total); lostI.Clear(); lostI.AddRange(snapI); lostV.Clear(); lostV.UnionWith(snapV); gaps = snapG; guessed = snapQ;
                long tail = Math.Min(total - vbytes, 4L * 3 * 8); lostI.Add(total - vbytes - tail); lostI.Add(total - vbytes); whole = true;
            }
            if (!whole) { if (ball && !float.IsNaN(sp[0] + sp[1] + sp[2]) && Math.Abs(sp[0]) + Math.Abs(sp[1]) + Math.Abs(sp[2]) < 1e4f) m.Hint = new[] { sp[0], sp[1], sp[2], sp[3] }; left = miss; m.Problem ="geometry is damaged in the game file (" + gaps + " gaps, " + miss + " bytes unexplained)"; own.Dispose(); return false; }
            m.Own = own; m.Sphere = new[] { sp[0], sp[1], sp[2], sp[3] };
            for (int k = 0; k + 1 < lostI.Count; k += 2) if (lostI[k + 1] > lostI[k]) harm.Ranges.Add(new[] { (int)(lostI[k] / 4), (int)((lostI[k + 1] + 3) / 4) });
            harm.Maybe.ExceptWith(lostV); if (lostV.Count > 0 || harm.Ranges.Count > 0 || harm.Maybe.Count > 0 || harm.Copies.Count > 0) m.Harm = harm;          // completed by Heal when all meshes are known
            m.Gaps = gaps; m.Intact = true; m.Problem = null; m.Note = gaps + (gaps == 1 ? " gap rebuilt" : " gaps rebuilt");return true;
        }
        public byte* VertexData(Mesh m) { if (m.Home != null && m.Home != this) return m.Home.VertexData(m); return m.Own != null ? m.Own.Ptr : Data.Ptr + m.VertexOffset; }
        public uint* IndexData(Mesh m) { if (m.Home != null && m.Home != this) return m.Home.IndexData(m); return (uint*)(m.Own != null ? m.Own.Ptr + (long)m.VertexCount * m.Stride : Data.Ptr + m.IndexOffset); }
    }
}
