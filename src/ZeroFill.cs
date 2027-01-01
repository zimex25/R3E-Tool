// Rebuilds image data of car files, where long runs of zero bytes are left out.
// The method (a search over the mip chain, each level checked against the smaller one) follows the description
// that comes with R3E Tool 0.2.8 by GM25; this is an independent C# version.
using System;
using System.Linq;
using System.Collections.Generic;

namespace R3E
{
    public unsafe sealed partial class ZeroFill
    {
        const int MinRun = 33, K = 8192, B = 2 * K + 1;
        const float Inf = 1e30f; public static float Reach = 200;
        /// <summary>Asked often by the thread that rebuilds: true stops the work, because nobody waits for the result any more.</summary>
        [ThreadStatic] static Func<bool> halt;
        public static void Check() { if (halt != null && halt()) throw new OperationCanceledException(); }
        public static void While(Func<bool> stop, Action work) { var old = halt; halt = stop; try { work(); } finally { halt = old; } }

        public sealed class Level { public int Off, Size, W, H, BW, BH; }

        /// <summary>0 = 8 bit, 1 = DXT1, 2 = DXT5, 3 = 16 bit, 4 = 32 bit, 5 = 24 bit.</summary>
        public readonly int Kind;
        readonly bool unc; readonly int bpp, BB, nch;
        public readonly List<Level> Levels = new List<Level>();
        public readonly int Total;
        public byte[] Out; public bool[] Put;       // result and which bytes were put back
        public bool Exact; public int Runs; public double Cost;

        public static int[] Plain(int kind) { return new[] { 1, 0, 0, 2, 4, 3 }; }
        public static int BytesPer(int kind) { return kind == 3 ? 2 : kind == 4 ? 4 : kind == 5 ? 3 : 1; }

        public ZeroFill(int kind, int w, int h, int mips)
        {
            Kind = kind; unc = kind == 0 || kind >= 3; bpp = BytesPer(kind); BB = unc ? 1 : kind == 1 ? 8 : 16; nch = kind == 2 ? 4 : 3;
            int o = 0;
            for (int m = 0; m < mips; m++)
            {
                var l = new Level { Off = o, W = w, H = h, BW = unc ? w : Math.Max(1, (w + 3) / 4), BH = unc ? h : Math.Max(1, (h + 3) / 4) };
                l.Size = l.BW * l.BH * (unc ? bpp : BB); Levels.Add(l); o += l.Size;
                w = Math.Max(1, w / 2); h = Math.Max(1, h / 2);
            }
            Total = o;
        }

        public static long ChainSize(int kind, int w, int h, int mips)
        {
            long s = 0; bool u = kind == 0 || kind >= 3;
            for (int m = 0; m < mips; m++) { s += u ? (long)w * h * BytesPer(kind) : (long)Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * (kind == 1 ? 8 : 16); w = Math.Max(1, w / 2); h = Math.Max(1, h / 2); }
            return s;
        }

        // ---------------------------------------------------------------- block decoding (RGBA order)
        static void Pal(int c, float* o) { o[0] = (c >> 11) * (255f / 31); o[1] = (c >> 5 & 63) * (255f / 63); o[2] = (c & 31) * (255f / 31); o[3] = 255; }
        static void DecodeBlock(int kind, byte* b, float* px)
        {
            byte* cb = kind == 2 ? b + 8 : b; int c0 = cb[0] | cb[1] << 8, c1 = cb[2] | cb[3] << 8;
            float* p = stackalloc float[16]; Pal(c0, p); Pal(c1, p + 4);
            bool four = kind == 2 || c0 > c1;
            for (int k = 0; k < 3; k++)
                if (four) { p[8 + k] = (2 * p[k] + p[4 + k]) / 3; p[12 + k] = (p[k] + 2 * p[4 + k]) / 3; } else { p[8 + k] = (p[k] + p[4 + k]) / 2; p[12 + k] = 0; }
            p[11] = 255; p[15] = four ? 255 : 0;
            uint ix = *(uint*)(cb + 4);
            for (int i = 0; i < 16; i++, ix >>= 2) { float* s = p + (ix & 3) * 4; px[i * 4] = s[0]; px[i * 4 + 1] = s[1]; px[i * 4 + 2] = s[2]; px[i * 4 + 3] = s[3]; }
            if (kind != 2) return;
            float* a = stackalloc float[8]; a[0] = b[0]; a[1] = b[1];
            if (b[0] > b[1]) for (int k = 1; k < 7; k++) a[k + 1] = ((7 - k) * a[0] + k * a[1]) / 7;
            else { for (int k = 1; k < 5; k++) a[k + 1] = ((5 - k) * a[0] + k * a[1]) / 5; a[6] = 0; a[7] = 255; }
            ulong ai = 0; for (int k = 0; k < 6; k++) ai |= (ulong)b[2 + k] << (8 * k);
            for (int i = 0; i < 16; i++, ai >>= 3) px[i * 4 + 3] = a[ai & 7];
        }

        /// <summary>Average of each 2x2 pixel group of a block: 4 groups with nch channels.</summary>
        void Quads(byte* b, byte* q)
        {
            float* px = stackalloc float[64]; DecodeBlock(Kind, b, px);
            for (int g = 0; g < 4; g++)
            {
                int at = (g >> 1) * 8 + (g & 1) * 2;
                for (int k = 0; k < nch; k++) q[g * nch + k] = (byte)((px[at * 4 + k] + px[at * 4 + 4 + k] + px[at * 4 + 16 + k] + px[at * 4 + 20 + k]) * 0.25f + 0.5f);
            }
        }

        /// <summary>Level as pixels: 4 channels for block formats, the raw bytes otherwise.</summary>
        byte[] Image(Level l)
        {
            int ch = unc ? bpp : 4; var img = new byte[l.W * l.H * ch];
            if (unc) { Buffer.BlockCopy(Out, l.Off, img, 0, img.Length); return img; }
            float* px = stackalloc float[64];
            fixed (byte* d = Out)
                for (int by = 0; by < l.BH; by++) for (int bx = 0; bx < l.BW; bx++)
                    {
                        DecodeBlock(Kind, d + l.Off + (by * l.BW + bx) * BB, px);
                        for (int i = 0; i < 16; i++)
                        {
                            int x = bx * 4 + (i & 3), y = by * 4 + (i >> 2); if (x >= l.W || y >= l.H) continue;
                            int at = (y * l.W + x) * 4; for (int k = 0; k < 4; k++) img[at + k] = (byte)(px[i * 4 + k] + 0.5f);
                        }
                    }
            return img;
        }

        // ---------------------------------------------------------------- the search
        /// <summary>One walk through the data (backwards over the small levels, or forwards over the largest).</summary>
        sealed class Walk
        {
            public int Len; public bool Fwd, Rep;
            public int[] Cen; public ushort[] Lo, Hi; public long[] Skip;       // Skip: bit position every 256 steps
            public List<byte[]> Bits = new List<byte[]>(); public long Used;      // pieces of 1 MB
            public float[] C = New(), Z = New(), R = New(); public int lo = K, hi = K; public int T;
            public float[][] LandV; public int[] LandLo, LandHi, LandCen; public bool[] LandSet;
            static float[] New() { var f = new float[B]; for (int i = 0; i < B; i++) f[i] = Inf; return f; }
            public Walk(int len, bool fwd)
            {
                Len = len; Fwd = fwd; Cen = new int[len + 1]; Lo = new ushort[len + 1]; Hi = new ushort[len + 1]; Skip = new long[len / 256 + 2];
                C[K] = 0; LandV = new float[MinRun + 1][]; for (int i = 0; i <= MinRun; i++) LandV[i] = new float[B];
                LandLo = new int[MinRun + 1]; LandHi = new int[MinRun + 1]; LandCen = new int[MinRun + 1]; LandSet = new bool[MinRun + 1];
            }
            public int Get(int t, int j, long off)
            {
                if (j < Lo[t] || j > Hi[t]) return 0;
                long b = off + (j - Lo[t]); return Rep ? Bits[(int)(b >> 21)][b >> 1 & 0xFFFFF] >> (int)((b & 1) * 4) & 15 : Bits[(int)(b >> 22)][b >> 2 & 0xFFFFF] >> (int)((b & 3) * 2) & 3;
            }
        }

        /// <summary>Set before Run: some files also leave out repeated blocks and keep only the first one. The search may then go on with the block before.</summary>
        public bool Repeats; bool[] again; const float RepPrice = 60, RepByte = 0.5f, RepOdd = 40;
        byte[] src; int n; byte[] quad; bool strict; float prune; long budget;

        /// <summary>
        /// Puts the zeros back. headZeros / tailZeros: zeros in the header or after the image that belonged to the
        /// same run, so a run at the very start or end may be shorter. top > 0 only tests the small levels.
        /// </summary>
        /// hasty: stop as soon as a level has clearly gone wrong, so that a wider search can start.
        public bool Run(byte[] stored, int headZeros, int tailZeros, int top, float pruneAt, bool hasty = false)
        {
            src = stored; n = stored.Length; prune = pruneAt; budget = Repeats ? 2600000000L : 1600000000L;
            int miss = Total - n; if (miss < 0) return false;
            Out = new byte[Total]; Put = new bool[Total]; Runs = 0; Exact = false; strict = false;
            if (miss == 0) { Buffer.BlockCopy(stored, 0, Out, 0, n); Exact = true; return true; }
            if (!unc)
            {
                int cnt = 0, bad = 0, co = Kind == 2 ? 8 : 0;
                Action<int> chk = p => { int a = src[p + co] | src[p + co + 1] << 8, b = src[p + co + 2] | src[p + co + 3] << 8; if ((a | b) != 0) { cnt++; if (a < b) bad++; } };
                for (int p = 0; p + BB <= n && p < 64 * BB; p += BB) chk(p);
                for (int p = n - BB; p >= 0 && p > n - 64 * BB; p -= BB) chk(p);
                strict = cnt >= 16 && bad == 0;
                if (quad == null && top == 0 && (long)n * 4 * nch < 260000000)
                {
                    quad = new byte[n * 4 * nch];
                    fixed (byte* s = src, q = quad) for (int v = 0; v + BB <= n; v++) Quads(s + v, q + (long)v * 4 * nch);
                }
            }
            if (Repeats)
            {
                if (unc) return false; again = new bool[Total];
            }
            int nm = Levels.Count, first = Math.Max(nm == 1 ? 0 : 1, top), revLen = 0;
            for (int m = nm - 1; m >= first; m--) revLen += Levels[m].Size;
            var rev = new Walk(revLen, false) { Rep = Repeats }; int at = 0;
            for (int m = nm - 1; m >= first; m--) { if (!Step(rev, m, at, miss, tailZeros, at == 0)) return false; at += Levels[m].Size; Preview(rev, m, at); if (hasty && Levels[m].W >= 64 && Levels[m].H >= 32 && m + 2 < nm && Disagreement(m, 1) > 0.15 && Disagreement(m, 1) > 3 * Disagreement(m + 1, 1)) return false; }
            if (top > 0) { int e; bool z; Cost = BestEnd(rev, out e, out z); return Cost < Inf; }
            var mark = new bool[Total];
            if (nm == 1)
            {
                float bv = Inf; int bi = -1; bool bz = false, any;
                for (int i = rev.lo; i <= rev.hi; i++) if (rev.Cen[rev.T] + i - K == miss) { float v = Math.Min(rev.C[i], rev.Z[i]); if (v < bv) { bv = v; bi = i; bz = rev.Z[i] < rev.C[i]; } }
                any = bi >= 0; if (!any) BestEnd(rev, out bi, out bz);
                Exact = any; Back(rev, bi, bz, 0, (t, z, g) => { mark[Total - 1 - t] = z; if (g) again[Total - 1 - t] = true; }); Fill(mark, -1); return true;
            }
            var fw = new Walk(Levels[0].Size, true) { Rep = Repeats };
            if (!Step(fw, 0, 0, miss, headZeros, true)) return false;
            float best = Inf; int b0 = -1, b1 = -1; bool z0 = false, z1 = false;
            for (int i = fw.lo; i <= fw.hi; i++)
            {
                int j = miss - (fw.Cen[fw.T] + i - K) - rev.Cen[rev.T] + K; if (j < rev.lo || j > rev.hi) continue;
                float v = Math.Min(fw.C[i], fw.Z[i]) + Math.Min(rev.C[j], rev.Z[j]);
                if (v < best) { best = v; b0 = i; b1 = j; z0 = fw.Z[i] < fw.C[i]; z1 = rev.Z[j] < rev.C[j]; }
            }
            Exact = b0 >= 0; Cost = best;
            if (!Exact) { BestEnd(fw, out b0, out z0); BestEnd(rev, out b1, out z1); }
            if (Repeats) Array.Clear(again, 0, Total); Back(fw, b0, z0, 0, (t, z, g) => { mark[t] = z; if (g) again[t] = true; }); Back(rev, b1, z1, 0, (t, z, g) => { mark[Total - 1 - t] = z; if (g) again[Total - 1 - t] = true; });
            Fill(mark, Levels[0].Size);
            return true;
        }

        /// <summary>Writes the result: stored bytes everywhere except where zeros were put back.</summary>
        void Fill(bool[] mark, int split)
        {
            int p = 0, to = split < 0 ? 0 : split;
            for (int o = 0; o < to; o++) if (mark[o]) Out[o] = 0; else { Out[o] = p < n ? src[p] : (byte)0; p++; }
            p = n - 1; for (int o = Total - 1; o >= to; o--) if (mark[o]) Out[o] = 0; else { Out[o] = p >= 0 ? src[p] : (byte)0; p--; }
            if (Repeats) { Again(0, to, true); Again(to, Total, false); }
            Put = mark; Runs = 0; for (int o = 1; o < Total; o++) if (mark[o] && !mark[o - 1]) Runs++;
        }

        /// <summary>Writes the repeated patterns; the block in which the stored bytes go on again belongs to the pattern when it stands on its other side too.</summary>
        void Again(int from, int to, bool fwd)
        {
            int step = fwd ? 1 : -1, o = fwd ? from : to - 1;
            while (o >= from && o < to)
            {
                if (!again[o]) { o += step; continue; }
                while (o >= from && o < to && again[o]) { int p = o - step * BB; Out[o] = p >= from && p < to ? Out[p] : (byte)0; o += step; }
                int k = o / BB * BB, g = k - step * BB; if (g < from || g + BB > to) continue;
                for (int q = 0; q < 2; q++)
                {
                    int here = k + q * step * BB, good = 0; if (here < from || here + BB > to) break; bool same = true; for (int i = 0; i < BB; i++) if (Out[here + i] != Out[g + i]) { same = false; break; } if (same) continue;
                    for (int w = 1; w <= 2 && good == 0; w++) { int b = here + w * step * BB; if (b < from || b + BB > to) break; bool eq = true; for (int i = 0; i < BB; i++) if (Out[b + i] != Out[g + i]) { eq = false; break; } if (eq) good = w; }
                    if (good > 0) for (int i = 0; i < BB; i++) Out[here + i] = Out[g + i];
                }
            }
        }

        // Blocks that are only partly zero: quads by position in the stored data, number of bytes kept and which end is zero
        const int PSize = 1 << 13; byte[] partQ; long[] partKey;
        unsafe float Part(byte* S, long bs, int zFrom, int zTo, float* wq, int per, int colorAt)
        {
            if (bs < 0 || bs + BB > n) return Inf;
            int form = zFrom == 0 ? zTo : BB + zFrom; int slot = (int)(bs & PSize - 1) * 2 * BB + form; long key = bs * 64 + form + 1;
            fixed (byte* pq = &partQ[slot * 16])
            {
                if (partKey[slot] != key)
                {
                    byte* b = stackalloc byte[16]; for (int k = 0; k < BB; k++) b[k] = k >= zFrom && k < zTo ? (byte)0 : S[bs + k];
                    Quads(b, pq); partKey[slot] = key;
                }
                float c = 0; for (int k = 0; k < per; k++) { float x = pq[k] - wq[k]; c += x < 0 ? -x : x; }
                c /= nch; if (strict) { int a = colorAt, l0 = 0, l1 = 0; for (int k = 1; k >= 0; k--) { l0 = l0 << 8 | (a + k >= zFrom && a + k < zTo ? 0 : S[bs + a + k]); l1 = l1 << 8 | (a + 2 + k >= zFrom && a + 2 + k < zTo ? 0 : S[bs + a + 2 + k]); } if (l0 < l1) c += 200; }
                return c;
            }
        }

        /// <summary>A block whose first bytes are zero has no colours; no program writes pixel numbers behind that, so a run hardly ever ends there.</summary>
        float Hollow(int zeros) { return zeros % 8 >= 4 || Kind == 2 && zeros < 8 && zeros > 1 ? HollowPrice : 0; }
        public static float HollowPrice = 80;

        static float BestEnd(Walk w, out int bi, out bool z)
        {
            float bv = Inf; bi = K; z = false;
            for (int i = w.lo; i <= w.hi; i++) { if (w.C[i] < bv) { bv = w.C[i]; bi = i; z = false; } if (w.Z[i] < bv) { bv = w.Z[i]; bi = i; z = true; } }
            return bv;
        }

        void Back(Walk w, int bi, bool z, int stop, Action<int, bool, bool> set)
        {
            int t = w.T; long d = w.Cen[t] + bi - K; bool rep = false;
            // bit offsets are only kept every 256 steps; walk one such group at a time
            var off = new long[257]; int grp = -1;
            while (t > stop)
            {
                int g = t >> 8; if (g != grp) { grp = g; long b = w.Skip[g]; for (int q = 0; q < 256 && (g << 8) + q <= w.T; q++) { off[q] = b; b += w.Hi[(g << 8) + q] - w.Lo[(g << 8) + q] + 1; } }
                int x = w.Get(t, (int)(d - w.Cen[t] + K), off[t & 255]);
                if (rep) { set(t - 1, true, true); rep = (x & 8) == 0; t--; d--; }
                else if (!z) { set(t - 1, false, false); rep = (x & 4) != 0; z = !rep && (x & 1) != 0; t--; }
                else if ((x & 2) != 0) { int len = Math.Min(MinRun, t); for (int q = 1; q <= len; q++) set(t - q, true, false); t -= len; d -= len; z = false; }
                else { set(t - 1, true, false); t--; d--; }
            }
        }

        /// <summary>Best guess of a level just walked: the reference for the next larger one.</summary>
        void Preview(Walk w, int m, int end)
        {
            var l = Levels[m]; int e; bool z; BestEnd(w, out e, out z); long d = w.Cen[w.T] + e - K; int from = end - l.Size;
            var isZ = new bool[l.Size]; if (Repeats) Array.Clear(again, l.Off, l.Size); Back(w, e, z, from, (t, q, g) => { if (t >= from) { isZ[t - from] = q; if (g) again[l.Off + l.Size - 1 - (t - from)] = true; } });
            int zeros = 0; foreach (bool q in isZ) if (q) zeros++;
            long dd = d - zeros;
            for (int t = 0; t < l.Size; t++)
            {
                int o = l.Off + l.Size - 1 - t;
                if (isZ[t]) { Out[o] = 0; dd++; } else { long v = from + t - dd; Out[o] = v < 0 || v >= n ? (byte)0 : src[n - 1 - v]; }
            }
            if (Repeats) Again(l.Off, l.Off + l.Size, false);
        }

        bool Step(Walk w, int mi, int baseT, int cap, int edgeZeros, bool start)
        {
            var M = Levels[mi]; int L = M.Size; bool fwd = w.Fwd; Level P = mi + 1 < Levels.Count ? Levels[mi + 1] : null;
            int units = unc ? L : M.BW * M.BH, per = unc ? 1 : 4 * nch;
            float zpb = unc || P == null ? 0f : 1f, pzt = unc ? 4f : 2f;
            var zcost = new float[units]; var black = new bool[units]; var want = new float[P == null ? 0 : units * per];
            if (P != null)
            {
                byte[] im = Image(P);
                if (unc)
                    for (int y = 0; y < M.H; y++)
                    {
                        float fy = (y + 0.5f) * P.H / M.H - 0.5f; int y0 = (int)Math.Floor(fy); float ay = fy - y0; int ya = Math.Max(0, Math.Min(P.H - 1, y0)), yb = Math.Max(0, Math.Min(P.H - 1, y0 + 1));
                        for (int x = 0; x < M.W; x++)
                        {
                            float fx = (x + 0.5f) * P.W / M.W - 0.5f; int x0 = (int)Math.Floor(fx); float ax = fx - x0; int xa = Math.Max(0, Math.Min(P.W - 1, x0)), xb = Math.Max(0, Math.Min(P.W - 1, x0 + 1));
                            for (int c = 0; c < bpp; c++)
                            {
                                int a = im[(ya * P.W + xa) * bpp + c], b = im[(ya * P.W + xb) * bpp + c], e = im[(yb * P.W + xa) * bpp + c], f = im[(yb * P.W + xb) * bpp + c], u = (y * M.W + x) * bpp + c;
                                float v = (1 - ay) * ((1 - ax) * a + ax * b) + ay * ((1 - ax) * e + ax * f);
                                want[u] = v; zcost[u] = v; black[u] = v < pzt && (a == 0 || b == 0 || e == 0 || f == 0);
                            }
                        }
                    }
                else
                    for (int by = 0; by < M.BH; by++) for (int bx = 0; bx < M.BW; bx++)
                        {
                            int u = by * M.BW + bx; float zc = 0, mx = 0;
                            for (int q = 0; q < 4; q++)
                            {
                                int px = Math.Min(P.W - 1, bx * 2 + (q & 1)), py = Math.Min(P.H - 1, by * 2 + (q >> 1)), s = (py * P.W + px) * 4;
                                // a block of zero bytes is black and, in DXT1, opaque
                                for (int k = 0; k < nch; k++) { float v = im[s + k]; want[u * per + q * nch + k] = v; zc += v; if (v > mx) mx = v; }
                            }
                            zcost[u] = zc / nch; black[u] = mx < pzt;
                        }
            }
            // the band follows the zeros that are certainly needed
            var zsum = new double[L + 1]; int cen = w.Cen[baseT];
            var rise = new bool[L];
            for (int t = 0; t < L;)
            {
                int u = (fwd ? t : L - 1 - t) / BB; if (!black[u]) { t++; continue; }
                int e = t; while (e < L && black[(fwd ? e : L - 1 - e) / BB]) e++;
                if (e - t >= MinRun) for (int q = t; q < e; q++) rise[q] = true;
                t = e;
            }
            for (int t = 0; t < L; t++) { int li = fwd ? t : L - 1 - t; bool ev = P != null && (unc || (fwd ? li % BB == 0 : li % BB == BB - 1)); zsum[t + 1] = zsum[t] + (ev ? zcost[li / BB] : 0) + zpb; }
            // runs begun in the previous level finish in this one
            for (int s = 0; s <= MinRun; s++) if (w.LandSet[s])
                {
                    int due = -1; for (int t = 1; t <= MinRun; t++) if ((baseT + t) % (MinRun + 1) == s) due = t;
                    if (due < 0) { w.LandSet[s] = false; continue; }
                    float add = (float)zsum[Math.Min(due, L)]; for (int j = w.LandLo[s]; j <= w.LandHi[s]; j++) w.LandV[s][j] += add;
                }
            float[] C = w.C, Z = w.Z, NC = new float[B], NZ = new float[B], R = w.R, NR = new float[B]; bool more = Repeats && P != null; if (Repeats) for (int i = 0; i < B; i++) { NR[i] = Inf; if (!more) R[i] = Inf; } var tb = new byte[B]; bool[] late = new bool[B], nlate = new bool[B]; int lo = w.lo, hi = w.hi;
            const float VPen = 200f; float Lams = unc ? 60f : 25f;
            bool haveQuad = quad != null; byte* tmp = stackalloc byte[16]; int colorAt = Kind == 2 ? 8 : 0; int walkLen = w.Len;
            bool parts = !unc && P != null; float bestNow = 0; if (parts && partQ == null) { partQ = new byte[(PSize * 2 * BB + 1) * 16]; partKey = new long[PSize * 2 * BB + 1]; }
            fixed (byte* S = src, Q = quad ?? new byte[1]) fixed (float* W = want.Length > 0 ? want : new float[1])
                for (int t = 0; t < L; t++)
                {
                    if ((t & 4095) == 0) Check(); int T = baseT + t, c0 = cen, c1 = c0 + (rise[t] ? 1 : 0), dj = c0 - c1, li = fwd ? t : L - 1 - t, unit = li / BB;
                    bool ev = P != null && (unc || (fwd ? li % BB == 0 : li % BB == BB - 1)); float zs = (ev ? zcost[unit] : 0) + zpb;
                    int flo = Math.Max(0, lo + dj), fhi = Math.Min(B - 1, hi + dj + 1);
                    for (int j = flo; j <= fhi; j++) { NC[j] = Inf; NZ[j] = Inf; tb[j] = 0; } if (more) for (int j = flo; j <= fhi; j++) NR[j] = Inf;
                    int slotTo = (T + MinRun) % (MinRun + 1); bool canStart = T + MinRun <= walkLen; float[] lv = w.LandV[slotTo]; int ll = B, lh = -1; float runCost = canStart ? (float)(zsum[Math.Min(L, t + MinRun)] - zsum[t]) : 0;
                    float* wq = ev ? W + (long)unit * per : null;
                    int ph = parts ? (fwd ? li % BB : BB - 1 - li % BB) : 0; float* pw = ph != 0 ? W + (long)unit * per : null; float near = bestNow + Reach;
                    for (int i = lo; i <= hi; i++)
                    {
                        float cc = C[i], zz = Z[i], rr = more ? R[i] : Inf; if (cc >= Inf && zz >= Inf && rr >= Inf) { if (canStart) lv[i] = Inf; continue; }
                        int d = c0 + i - K; long v = (long)T - d; int sv = v < 0 || v >= n ? -1 : fwd ? S[v] : S[n - 1 - v];
                        if (sv >= 0)
                        {
                            float fromZ = sv != 0 ? zz : Inf; int j = i + dj;
                            if (ph != 0 && fromZ < near)
                            {   // the block began with the end of the run
                                fromZ += (fwd ? Part(S, v - ph, 0, ph, pw, per, colorAt) : Part(S, n - 1 - v - (BB - ph - 1), BB - ph, BB, pw, per, colorAt)) - zcost[unit]; if (fwd) fromZ += Hollow(ph);
                            }
                            float b = cc < fromZ ? cc : fromZ; bool fromR = rr < b; if (fromR) b = rr;
                            if (fromR && (T & BB - 1) != 0) { b += RepOdd; if (b >= Math.Min(cc, fromZ)) { b = Math.Min(cc, fromZ); fromR = false; } }
                            if (b < Inf && j >= 0 && j < B)
                            {
                                if (ev)
                                {
                                    if (unc) b += Math.Abs(sv - wq[0]);
                                    else
                                    {
                                        long bs = fwd ? v : n - 1 - v - (BB - 1);
                                        if (bs < 0 || bs + BB > n) b += 1000;
                                        else
                                        {
                                            byte* q; if (haveQuad) q = Q + bs * per; else { Quads(S + bs, tmp); q = tmp; }
                                            float c = 0; for (int k = 0; k < per; k++) { float x = q[k] - wq[k]; c += x < 0 ? -x : x; }
                                            b += c / nch; byte* cb = S + bs + colorAt;
                                            if (strict && *(ushort*)cb < *(ushort*)(cb + 2)) b += VPen;
                                        }
                                    }
                                }
                                if (b < NC[j]) { NC[j] = b; tb[j] = (byte)(tb[j] & 10 | (fromR ? 4 : fromZ < cc ? 1 : 0)); nlate[j] = !ev && (fromR || fromZ < cc || late[i]); }
                            }
                        }
                        if (zz < Inf && d < cap) { int j = i + dj + 1; float val = zz + zs; if (j >= 0 && j < B && val < NZ[j]) { NZ[j] = val; tb[j] &= 13; } }
                        if (more && d < cap)
                        {   // the pattern of the block before goes on
                            bool begin = ev && cc + RepPrice < rr && v >= BB && v <= n; float val = begin ? cc + RepPrice : rr; int j = i + dj + 1;
                            if (val < Inf && j >= 0 && j < B)
                            {
                                val += RepByte;
                                if (ev)
                                {
                                    long bs = fwd ? v - BB : n - v; byte* q; if (haveQuad) q = Q + bs * per; else { Quads(S + bs, tmp); q = tmp; }
                                    float c = 0; for (int k = 0; k < per; k++) { float x = q[k] - wq[k]; c += x < 0 ? -x : x; } val += c / nch; if (black[unit]) val += BB * zpb + 1;
                                }
                                if (val < NR[j]) { NR[j] = val; tb[j] = (byte)(tb[j] & 7 | (begin ? 8 : 0)); }
                            }
                        }
                        if (canStart)
                        {
                            float lval = Inf;
                            if (cc < Inf && d + MinRun <= cap && sv != 0)
                            {
                                long vb = v - 1; int before = vb < 0 || vb >= n ? -1 : fwd ? S[vb] : S[n - 1 - vb];
                                if (before != 0)
                                {
                                    lval = cc + Lams + runCost;
                                    if (ph != 0 && cc < near && !late[i])
                                    {   // the block ends with the start of the run; what was assumed at its beginning is taken back
                                        long bs = fwd ? v - ph : n - 1 - (v - ph) - (BB - 1);
                                        if (bs >= 0 && bs + BB <= n)
                                        {
                                            float was = Part(S, bs, BB, BB, pw, per, colorAt), now = fwd ? Part(S, bs, ph, BB, pw, per, colorAt) : Part(S, bs, 0, BB - ph, pw, per, colorAt);
                                            lval += now - was; if (!fwd) lval += Hollow(BB - ph);
                                        }
                                    }
                                }
                            }
                            lv[i] = lval; if (lval < Inf) { if (i < ll) ll = i; if (i > lh) lh = i; }
                        }
                    }
                    if (canStart) { w.LandSet[slotTo] = lh >= 0; w.LandLo[slotTo] = ll; w.LandHi[slotTo] = lh; w.LandCen[slotTo] = c0 + MinRun; }
                    int slot = (T + 1) % (MinRun + 1);
                    if (w.LandSet[slot])
                    {
                        float[] vals = w.LandV[slot]; int sh0 = w.LandCen[slot] - c1;
                        for (int i = w.LandLo[slot]; i <= w.LandHi[slot]; i++)
                        {
                            float val = vals[i]; int j = i + sh0; if (val >= Inf || j < 0 || j >= B) continue;
                            if (j < flo) { for (int q = j; q < flo; q++) { NC[q] = Inf; NZ[q] = Inf; NR[q] = Inf; tb[q] = 0; } flo = j; }
                            if (j > fhi) { for (int q = fhi + 1; q <= j; q++) { NC[q] = Inf; NZ[q] = Inf; NR[q] = Inf; tb[q] = 0; } fhi = j; }
                            if (val < NZ[j]) { NZ[j] = val; tb[j] |= 2; }
                        }
                        w.LandSet[slot] = false;
                    }
                    // a run cut together with zeros of the header (or behind the image) may be shorter here
                    if (start && T + 1 < MinRun && T + 1 + edgeZeros >= MinRun && T + 1 <= cap && src[fwd ? 0 : n - 1] != 0)
                    {
                        int j = T + 1 - c1 + K; float val = Lams + (float)zsum[Math.Min(L, t + 1)];
                        if (j >= 0 && j < B)
                        {
                            if (j < flo) { for (int q = j; q < flo; q++) { NC[q] = Inf; NZ[q] = Inf; NR[q] = Inf; tb[q] = 0; } flo = j; }
                            if (j > fhi) { for (int q = fhi + 1; q <= j; q++) { NC[q] = Inf; NZ[q] = Inf; NR[q] = Inf; tb[q] = 0; } fhi = j; }
                            if (val < NZ[j]) { NZ[j] = val; tb[j] |= 2; }
                        }
                    }
                    float bv = Inf; int jb = -1; for (int j = flo; j <= fhi; j++) { float x = NC[j] < NZ[j] ? NC[j] : NZ[j]; if (more && NR[j] < x) x = NR[j]; if (x < bv) { bv = x; jb = j; } }
                    if (jb < 0) return false; bestNow = bv;
                    float lim = bv + prune; int nlo = flo, nhi = fhi; while (NC[nlo] > lim && NZ[nlo] > lim && (!more || NR[nlo] > lim)) nlo++; while (NC[nhi] > lim && NZ[nhi] > lim && (!more || NR[nhi] > lim)) nhi--;
                    int sh = jb - K;
                    if (Math.Abs(sh) > 512 || nlo - sh < 0 || nhi - sh >= B)
                    {
                        if (nlo - sh < 0) sh = nlo; if (nhi - sh >= B) sh = nhi - (B - 1);
                        if (sh != 0) { int cnt = nhi - nlo + 1; Array.Copy(NC, nlo, NC, nlo - sh, cnt); Array.Copy(NZ, nlo, NZ, nlo - sh, cnt); if (more) Array.Copy(NR, nlo, NR, nlo - sh, cnt); Array.Copy(tb, nlo, tb, nlo - sh, cnt); Array.Copy(nlate, nlo, nlate, nlo - sh, cnt); }
                        nlo -= sh; nhi -= sh; c1 += sh;
                    }
                    w.Cen[T + 1] = cen = c1; w.Lo[T + 1] = (ushort)nlo; w.Hi[T + 1] = (ushort)nhi;
                    if ((T + 1 & 255) == 0) w.Skip[T + 1 >> 8] = w.Used; else if (T == 0) { w.Skip[0] = 0; w.Lo[0] = 1; w.Hi[0] = 0; }
                    if (Repeats)
                    {
                        long want4 = w.Used + (nhi - nlo + 1) >> 1; if (want4 * 2 > budget) return false; while (want4 + 2 > (long)w.Bits.Count << 20) w.Bits.Add(new byte[1 << 20]);
                        for (int j = nlo; j <= nhi; j++, w.Used++) if (tb[j] != 0) w.Bits[(int)(w.Used >> 21)][w.Used >> 1 & 0xFFFFF] |= (byte)(tb[j] << (int)((w.Used & 1) * 4));
                        var s4 = C; C = NC; NC = s4; s4 = Z; Z = NZ; NZ = s4; s4 = R; R = NR; NR = s4; var l4 = late; late = nlate; nlate = l4; lo = nlo; hi = nhi; continue;
                    }
                    long need = w.Used + (nhi - nlo + 1) >> 2;
                    if (need > budget) return false; while (need + 2 > (long)w.Bits.Count << 20) w.Bits.Add(new byte[1 << 20]);
                    for (int j = nlo; j <= nhi; j++, w.Used++) if (tb[j] != 0) w.Bits[(int)(w.Used >> 22)][w.Used >> 2 & 0xFFFFF] |= (byte)(tb[j] << (int)((w.Used & 3) * 2));
                    var sw = C; C = NC; NC = sw; sw = Z; Z = NZ; NZ = sw; var sl = late; late = nlate; nlate = sl; lo = nlo; hi = nhi;
                }
            w.C = C; w.Z = Z; w.R = R; w.lo = lo; w.hi = hi; w.T = baseT + L;
            return true;
        }

        // ---------------------------------------------------------------- checks afterwards
        /// <summary>Share of pixels (largest levels) that disagree with the next smaller level.</summary>
        public double Disagreement(int from, int count)
        {
            double sum = 0; int used = 0, ch = unc ? bpp : 4, nc = unc ? bpp : 3;
            for (int m = from; m < Math.Min(Levels.Count - 1, from + count); m++)
            {
                Level a = Levels[m], b = Levels[m + 1]; if (b.W * 2 != a.W || b.H * 2 != a.H) break;
                byte[] big = Image(a), small = Image(b); long bad = 0;
                for (int y = 0; y < b.H; y++) for (int x = 0; x < b.W; x++)
                        if (Off(big, a.W, small, b.W, x, y, ch, nc) > 40) bad++;
                sum += (double)bad / (b.W * b.H); used++;
            }
            return used == 0 ? 0 : sum / used;
        }
        static float Off(byte[] big, int bw, byte[] small, int sw, int x, int y, int ch, int nc)
        {
            float mx = 0; int p = (2 * y * bw + 2 * x) * ch, q = p + bw * ch, s = (y * sw + x) * ch;
            for (int k = 0; k < nc; k++) { float v = Math.Abs((big[p + k] + big[p + ch + k] + big[q + k] + big[q + ch + k]) * 0.25f - small[s + k]); if (v > mx) mx = v; }
            return mx;
        }

        /// <summary>Average difference between neighbouring levels: low for the right size, high for a wrong one.</summary>
        public double Mismatch(int from, int count)
        {
            double sum = 0; int used = 0, ch = unc ? bpp : 4, nc = unc ? bpp : 3;
            for (int m = from; m < Math.Min(Levels.Count - 1, from + count); m++)
            {
                Level a = Levels[m], b = Levels[m + 1]; if (b.W * 2 != a.W || b.H * 2 != a.H || b.W * b.H < 16) break;
                byte[] big = Image(a), small = Image(b); double e = 0;
                for (int y = 0; y < b.H; y++) for (int x = 0; x < b.W; x++) e += Off(big, a.W, small, b.W, x, y, ch, nc);
                sum += e / (b.W * b.H); used++;
            }
            return used == 0 ? 0 : sum / used;
        }

        /// <summary>
        /// Near places where zeros were put back a few bytes off, blocks can turn into coloured specks. Those that
        /// clearly disagree with the next smaller level are replaced by that level, enlarged.
        /// </summary>
        public int Clean(float thr, bool strict = false)
        {
            if (Kind == 0) return 0;
            int fixedN = 0, reach = unc ? 64 : BB * 3; var near = new int[Total + 1]; for (int i = 0; i < Total; i++) near[i + 1] = near[i] + (Put[i] ? 1 : 0);
            float* px = stackalloc float[64]; int ch = unc ? bpp : 4, nc = unc ? bpp : 3;
            for (int mi = Levels.Count - 2; mi >= 0; mi--)
            {
                Level M = Levels[mi], P = Levels[mi + 1]; if (M.W < 16 || M.H < 16 || P.W * 2 != M.W || P.H * 2 != M.H) continue;
                byte[] small = Image(P), big = Image(M); int cell = unc ? 1 : 2, cw = P.W / cell, chh = P.H / cell;
                var dev = new float[cw * chh]; var cand = new bool[cw * chh]; var calm = new List<float>();
                for (int y = 0; y < chh; y++) for (int x = 0; x < cw; x++)
                    {
                        float mx = 0; for (int q = 0; q < cell * cell; q++) mx = Math.Max(mx, Off(big, M.W, small, P.W, x * cell + q % cell, y * cell + q / cell, ch, nc));
                        dev[y * cw + x] = mx; bool c;
                        if (unc) { int a = M.Off + (2 * y * M.W + 2 * x) * bpp, b = a + M.W * bpp; c = Near(near, a, a + 2 * bpp, reach) || Near(near, b, b + 2 * bpp, reach); }
                        else { int a = M.Off + (y * M.BW + x) * BB; c = Near(near, a, a + BB, reach); }
                        cand[y * cw + x] = c; if (!c) calm.Add(mx);
                    }
                float lim = thr; if (calm.Count > 64) { calm.Sort(); lim = Math.Max(thr, calm[Math.Min(calm.Count - 1, (int)(calm.Count * 0.99))] * 1.1f); if (lim > 160) lim = 1e9f; } if (strict) lim = thr;
                for (int y = 0; y < chh; y++) for (int x = 0; x < cw; x++)
                    {
                        int at = y * cw + x; if (!cand[at]) continue;
                        if (dev[at] <= lim)
                        {
                            if (dev[at] <= thr) continue; bool lone = true;
                            for (int dy = -1; dy <= 1 && lone; dy++) for (int dx = -1; dx <= 1; dx++) { int a = x + dx, b = y + dy; if ((dx | dy) != 0 && a >= 0 && b >= 0 && a < cw && b < chh && dev[b * cw + a] > thr * 0.5f) { lone = false; break; } }
                            if (!lone) continue;
                        }
                        fixedN++; int side = cell * 2;
                        for (int i = 0; i < side * side; i++)
                        {
                            int X = x * side + i % side, Y = y * side + i / side;
                            for (int k = 0; k < ch; k++)
                            {
                                float v = Up(small, P, X, Y, k, ch);
                                if (unc) Out[M.Off + (Y * M.W + X) * bpp + k] = (byte)(v + 0.5f); else px[i * 4 + k] = k == 3 && Kind != 2 ? 255 : v;
                            }
                        }
                        if (!unc) fixed (byte* o = Out) Encode(px, o + M.Off + at * BB);
                    }
            }
            return fixedN;
        }
        /// <summary>
        /// A strip where most of the picture has nothing to do with the next smaller level was put together wrongly.
        /// It is replaced by that smaller level, enlarged: a little softer, but right. Returns the number of replaced cells.
        /// </summary>
        public int Mend(float thr)
        {
            int total = 0, ch = unc ? bpp : 4, nc = unc ? bpp : 3, cell = unc ? 1 : 2, side = cell * 2; float* px = stackalloc float[64]; var usual = new List<double>(); byte[] first = null;
            for (int mi = Levels.Count - 2; mi >= 0; mi--)
            {
                Level M = Levels[mi], P = Levels[mi + 1]; if (M.W < 64 || M.H < 64 || P.W * 2 != M.W || P.H * 2 != M.H) { first = null; continue; } Check();
                // a level is judged by the smaller one as it was stored too: what was softened there must not soften everything above it
                byte[] small = Image(P), big = Image(M), stored = first ?? small; first = (byte[])big.Clone(); int cw = P.W / cell, rows = P.H / cell, cells = cw * rows, win = Math.Min(64, cells / 4), bad = 0; var dev = new byte[cells]; var wrong = new bool[cells];
                for (int y = 0; y < rows; y++) for (int x = 0; x < cw; x++)
                    {
                        float mx = 0; for (int q = 0; q < cell * cell; q++) mx = Math.Max(mx, Off(big, M.W, small, P.W, x * cell + q % cell, y * cell + q / cell, ch, nc));
                        if (mx > thr * 0.4f && stored != small) { float m2 = 0; for (int q = 0; q < cell * cell; q++) m2 = Math.Max(m2, Off(big, M.W, stored, P.W, x * cell + q % cell, y * cell + q / cell, ch, nc)); if (m2 < mx) mx = m2; }
                        dev[y * cw + x] = (byte)Math.Min(255, mx); if (mx > thr) bad++;
                    }
                // pictures with very fine detail disagree everywhere; the smaller levels show how much is normal
                double normal = usual.Count == 0 ? 0 : usual.Average(); int need = (int)(win * Math.Max(0.4, Math.Min(0.95, normal * 3))), sum = 0;
                // the way was lost for a large part of this level: there even strips that fit here and there are not to be trusted
                if (bad > cells / 12 && normal < 0.03) need = Math.Max(4, win / 12);
                for (int i = 0; i < cells; i++)
                {
                    if (dev[i] > thr) sum++; if (i >= win && dev[i - win] > thr) sum--;
                    if (i >= win - 1 && sum >= need) for (int q = i - win + 1; q <= i; q++) wrong[q] = true;
                }
                // a single wrong row between right ones is left where a shift began or ended
                for (int at = 0; at < cells; at++) if (dev[at] > thr && !wrong[at] && (at < cw || dev[at - cw] < thr * 0.4f || wrong[at - cw]) && (at + cw >= cells || dev[at + cw] < thr * 0.4f || wrong[at + cw])) wrong[at] = true;
                int done = 0;
                for (int at = 0; at < cells; at++)
                {
                    if (!wrong[at] || dev[at] < thr * 0.4f) continue; done++; int x = at % cw, y = at / cw;
                    for (int i = 0; i < side * side; i++)
                    {
                        int X = x * side + i % side, Y = y * side + i / side;
                        for (int k = 0; k < ch; k++) { float v = Up(small, P, X, Y, k, ch); if (unc) Out[M.Off + (Y * M.W + X) * bpp + k] = (byte)(v + 0.5f); else px[i * 4 + k] = k == 3 && Kind != 2 ? 255 : v; }
                    }
                    if (!unc) fixed (byte* o = Out) Encode(px, o + M.Off + at * BB);
                }
                total += done; if (done < cells / 50) usual.Add((double)bad / cells);
            }
            return total;
        }
        /// <summary>
        /// In one-channel pictures a wrong guess in a tiny level doubles in every larger one: all levels agree, but a band of
        /// rows stands a few pixels to the side. Such a band shows as a single sudden jump between two rows; it is moved back.
        /// </summary>
        public int Straighten()
        {
            if (Kind != 0) return 0; Level M = Levels[0]; int w = M.W, h = M.H, moved = 0; if (w < 128 || h < 64 || w > 4096) return 0; if (Centre()) { Shrink(); return 1; } int most = Math.Max(8, w / 24);
            for (int go = 0; go < 3; go++)
            {
                var cost = new float[h]; for (int y = 1; y < h; y++) { long c = 0; int a = y * w, b = a - w; for (int x = 0; x < w; x++) c += Math.Abs(Out[a + x] - Out[b + x]); cost[y] = c; }
                int at = -1, by = 0; float gain = 0;
                for (int y = 4; y < h - 4; y++)
                {
                    var near = new[] { cost[y - 3], cost[y - 2], cost[y - 1], cost[y + 1], cost[y + 2], cost[y + 3] }; Array.Sort(near); float mid = near[3];
                    if (cost[y] < 4 * w || cost[y] < mid * 1.5f || near[1] < w) continue;
                    // how far would the rows have to move to fit as well as their neighbours do?
                    int best = 0; float bv = cost[y];
                    for (int s = -most; s <= most; s++) { long c = 0; int a = y * w, b = a - w; for (int x = Math.Max(0, s); x < w + Math.Min(0, s); x++) c += Math.Abs(Out[a + x] - Out[b + x - s]); if (c < bv) { bv = c; best = s; } }
                    if (Math.Abs(best) < 3 || bv > mid * 1.2f || bv > cost[y] * 0.65f) continue; float g = (cost[y] - bv) / mid; if (g > gain) { gain = g; at = y; by = best; }
                }
                if (at < 0) break;
                // the rest of the usual slant between two rows stays
                int slant = 0; foreach (int y in new[] { at - 2, at - 1, at + 1, at + 2 }) { int bs = 0; long bc = long.MaxValue; for (int s = -8; s <= 8; s++) { long c = Math.Abs(s); int a = y * w, b = a - w; for (int x = Math.Max(0, s); x < w + Math.Min(0, s); x++) c += Math.Abs(Out[a + x] - Out[b + x - s]); if (c < bc) { bc = c; bs = s; } } slant += bs; }
                by -= (int)Math.Round(slant / 4.0); if (Math.Abs(by) < 2) break;
                // move the smaller part; only over black
                bool top = at <= h / 2; int from = top ? 0 : at * w, to = top ? at * w : w * h, d = top ? by : -by; int lo = d > 0 ? to - d : from, e = d > 0 ? from : to + d; bool free = true;
                for (int i = 0; i < Math.Abs(d) && free; i++) free = Out[lo + i] < 6; if (!free) break;
                var part = new byte[to - from]; Buffer.BlockCopy(Out, from, part, 0, part.Length); Array.Clear(Out, from, part.Length);
                if (d > 0) Buffer.BlockCopy(part, 0, Out, from + d, part.Length - d); else Buffer.BlockCopy(part, -d, Out, from, part.Length + d); moved++;
            }
            if (moved > 0) Shrink(); return moved;
        }
        /// <summary>Makes all smaller levels of a one-channel picture anew.</summary>
        void Shrink()
        {
            for (int m = 1; m < Levels.Count; m++)
            {
                Level a = Levels[m - 1], b = Levels[m]; for (int y = 0; y < b.H; y++) for (int x = 0; x < b.W; x++) { int x0 = Math.Min(a.W - 1, 2 * x), x1 = Math.Min(a.W - 1, 2 * x + 1), y0 = Math.Min(a.H - 1, 2 * y), y1 = Math.Min(a.H - 1, 2 * y + 1); Out[b.Off + y * b.W + x] = (byte)((Out[a.Off + y0 * a.W + x0] + Out[a.Off + y0 * a.W + x1] + Out[a.Off + y1 * a.W + x0] + Out[a.Off + y1 * a.W + x1] + 2) / 4); }
            }
        }
        /// <summary>
        /// Round things on black, like a glowing brake disc: every row has the same middle. Rows whose black part came out a little
        /// too long or too short are pushed back to it. Returns false when the picture is not round or nothing was wrong.
        /// </summary>
        bool Centre()
        {
            Level M = Levels[0]; int w = M.W, h = M.H; if (w != h) return false; const int Dark = 24; var l = new int[h]; var r = new int[h]; var mid = new List<int>(); int rows = 0;
            for (int y = 0; y < h; y++)
            {
                // crumbs that stand alone do not count
                l[y] = -1; int o = y * w; for (int x = 0; x < w;) { if (Out[o + x] <= Dark) { x++; continue; } int e = x; while (e < w && Out[o + e] > Dark) e++; if (e - x >= 12) { if (l[y] < 0) l[y] = x; r[y] = e - 1; } x = e; }
                if (l[y] >= 0) { mid.Add(l[y] + r[y]); rows++; }
            }
            if (rows < h * 0.8) return false; mid.Sort(); int c = mid[mid.Count / 2], good = 0, pairs = 0, same = 0, off = 0; if (Math.Abs(c - w + 1) > w / 16) return false;
            for (int y = 0; y < h; y++) { if (l[y] < 0) continue; if (Math.Abs(l[y] + r[y] - c) <= 2) good++; else off++; int q = h - 1 - y; if (y < q && l[q] >= 0) { pairs++; if (Math.Abs(r[y] - l[y] - r[q] + l[q]) <= 3) same++; } }
            // a circle is narrow at the top and widest in the middle
            if (off == 0 || good < rows * 0.7 || same < pairs * 0.85 || l[h / 2] < 0 || r[h / 2] - l[h / 2] < w * 0.7 || l[h / 8] < 0 || r[h / 8] - l[h / 8] > (r[h / 2] - l[h / 2]) * 0.85) return false;
            // rows half a pixel off are normal; a wrong stretch of rows gets clearly further away somewhere
            var wrong = new bool[h]; bool any = false; for (int y = 0; y < h; y++)
            {
                int e = y, far = 0; for (; e < h && l[e] >= 0 && Math.Abs(l[e] + r[e] - c) >= 2; e++) far = Math.Max(far, Math.Abs(l[e] + r[e] - c));
                if (far >= 5) { any = true; for (int q = y; q < e; q++) wrong[q] = true; } if (e > y) y = e;
            }
            if (!any) return false;
            for (int y = 0; y < h; y++)
            {
                if (l[y] < 0) continue; int dev = l[y] + r[y] - c, d = -dev / 2; if (!wrong[y] || Math.Abs(d) > w / 8) d = 0;
                // the soft edge belongs to it; what gets brighter again further out is a crumb
                int o = y * w, from = l[y], to = r[y], dim = 255; while (from > 0 && Out[o + from - 1] > 0 && Out[o + from - 1] <= dim + 3) { from--; dim = Math.Min(dim, Out[o + from]); } dim = 255; while (to < w - 1 && Out[o + to + 1] > 0 && Out[o + to + 1] <= dim + 3) { to++; dim = Math.Min(dim, Out[o + to]); }
                var part = new byte[to - from + 1]; Buffer.BlockCopy(Out, o + from, part, 0, part.Length); Array.Clear(Out, o, w); for (int i = 0; i < part.Length; i++) { int x = from + d + i; if (x >= 0 && x < w) Out[o + x] = part[i]; }
            }
            return true;
        }
        static bool Near(int[] sum, int a, int b, int reach) { return sum[Math.Min(sum.Length - 1, b + reach)] - sum[Math.Max(0, a - reach)] > 0; }
        /// <summary>A pixel of the enlarged smaller level. Curves instead of straight lines keep edges crisp, the four pixels that come from one
        /// keep its value as their average, and nothing gets brighter or darker than what is around it.</summary>
        static float Up(byte[] im, Level P, int x, int y, int k, int ch)
        {
            int X = Math.Min(P.W - 1, x / 2), Y = Math.Min(P.H - 1, y / 2); float v = Curve(im, P, x, y, k, ch), mean = (Curve(im, P, 2 * X, 2 * Y, k, ch) + Curve(im, P, 2 * X + 1, 2 * Y, k, ch) + Curve(im, P, 2 * X, 2 * Y + 1, k, ch) + Curve(im, P, 2 * X + 1, 2 * Y + 1, k, ch)) / 4, own = im[(Y * P.W + X) * ch + k], lo = own, hi = own;
            for (int b = Math.Max(0, Y - 1); b <= Math.Min(P.H - 1, Y + 1); b++) for (int a = Math.Max(0, X - 1); a <= Math.Min(P.W - 1, X + 1); a++) { float q = im[(b * P.W + a) * ch + k]; if (q < lo) lo = q; if (q > hi) hi = q; }
            return Math.Max(lo, Math.Min(hi, own + Lift * (v - mean)));
        }
        /// <summary>Makes up for what the averaging took away.</summary>
        internal static float Lift = 1.5f;
        static float Curve(byte[] im, Level P, int x, int y, int k, int ch)
        {
            float fx = (x + 0.5f) / 2 - 0.5f, fy = (y + 0.5f) / 2 - 0.5f, r = 0; int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy); float ax = fx - x0, ay = fy - y0;
            for (int j = -1; j <= 2; j++) { float w = Bow(ay, j); int yy = Math.Max(0, Math.Min(P.H - 1, y0 + j)); for (int i = -1; i <= 2; i++) r += w * Bow(ax, i) * im[(yy * P.W + Math.Max(0, Math.Min(P.W - 1, x0 + i))) * ch + k]; } return r;
        }
        static float Bow(float t, int i) { switch (i) { case -1: return ((-0.5f * t + 1) * t - 0.5f) * t; case 0: return (1.5f * t - 2.5f) * t * t + 1; case 1: return ((-1.5f * t + 2) * t + 0.5f) * t; default: return (0.5f * t - 0.5f) * t * t; } }
        static int To565(float* p) { return Math.Min(31, (int)(p[0] * 31 / 255 + 0.5f)) << 11 | Math.Min(63, (int)(p[1] * 63 / 255 + 0.5f)) << 5 | Math.Min(31, (int)(p[2] * 31 / 255 + 0.5f)); }
        void Encode(float* px, byte* o)
        {
            byte* cb = o;
            if (Kind == 2)
            {
                float mn = 255, mx = 0; for (int i = 0; i < 16; i++) { mn = Math.Min(mn, px[i * 4 + 3]); mx = Math.Max(mx, px[i * 4 + 3]); }
                o[0] = (byte)(mx + 0.5f); o[1] = (byte)(mn + 0.5f); ulong bits = 0;
                if (o[0] > o[1]) for (int i = 0; i < 16; i++) { int s = (int)((o[0] - px[i * 4 + 3]) * 7 / (o[0] - o[1]) + 0.5f); s = Math.Max(0, Math.Min(7, s)); bits |= (ulong)(s == 0 ? 0 : s == 7 ? 1 : s + 1) << (3 * i); }
                for (int k = 0; k < 6; k++) o[2 + k] = (byte)(bits >> (8 * k)); cb = o + 8;
            }
            int lo = 0, hi = 0; float a = 1e9f, b = -1e9f; for (int i = 0; i < 16; i++) { float l = px[i * 4] * 0.3f + px[i * 4 + 1] * 0.59f + px[i * 4 + 2] * 0.11f; if (l < a) { a = l; lo = i; } if (l > b) { b = l; hi = i; } }
            int c0 = To565(px + hi * 4), c1 = To565(px + lo * 4); if (c0 < c1) { int s = c0; c0 = c1; c1 = s; }
            uint idx = 0;
            if (c0 != c1)
            {
                float* p = stackalloc float[16]; Pal(c0, p); Pal(c1, p + 4); for (int k = 0; k < 3; k++) { p[8 + k] = (2 * p[k] + p[4 + k]) / 3; p[12 + k] = (p[k] + 2 * p[4 + k]) / 3; }
                for (int i = 0; i < 16; i++) { int best = 0; float bd = 1e9f; for (int q = 0; q < 4; q++) { float d = 0; for (int k = 0; k < 3; k++) d += Math.Abs(px[i * 4 + k] - p[q * 4 + k]); if (d < bd) { bd = d; best = q; } } idx |= (uint)best << (2 * i); }
            }
            cb[0] = (byte)c0; cb[1] = (byte)(c0 >> 8); cb[2] = (byte)c1; cb[3] = (byte)(c1 >> 8); *(uint*)(cb + 4) = idx;
        }

        // ---------------------------------------------------------------- newer skins: shortened runs
        /// <summary>
        /// Some newer skins keep long runs of zeros but store each one shorter by floor(length * rate / 256).
        /// The rate differs per file; it and the few ambiguous lengths follow from the exact number of missing bytes.
        /// </summary>
        public bool Stretch(byte[] s, int lead, int slack)
        {   // lead: zeros of the header in front of the image, part of the same run when the image starts black
            src = s; n = s.Length; head = lead; int miss = Total + lead - n; if (miss <= 0) return false;
            var at = new List<int>(); var len = new List<int>();
            for (int i = 0; i < n;) { if (s[i] != 0) { i++; continue; } int e = i; while (e < n && s[e] == 0) e++; if (e - i > 32) { at.Add(i); len.Add(e - i); } i = e; }
            if (at.Count == 0) return false;
            for (int rate = 1; rate <= 24; rate++)
            {
                int low = 0, high = 0; var add = new int[at.Count]; var amb = new bool[at.Count];
                for (int r = 0; r < at.Count; r++)
                {
                    int x = len[r]; while (x - Cut(x, rate) < len[r]) x++;
                    add[r] = x - len[r]; amb[r] = x + 1 - Cut(x + 1, rate) == len[r]; low += add[r]; high += add[r] + (amb[r] ? 1 : 0);
                }
                if (miss < low - slack || miss > high + slack) continue;
                int left = unc ? ChooseSum(at, len, add, amb, miss, low) : miss - Choose(at, len, add, amb, miss);
                if (Math.Abs(left) > slack * 2) continue;
                int rest = left;
                foreach (int big in Enumerable.Range(0, len.Count).OrderByDescending(q => len[q])) { if (rest == 0) break; int d = rest > 0 ? rest : Math.Max(rest, -add[big]); add[big] += d; rest -= d; }
                if (rest != 0) continue;
                var full = new byte[Total + lead]; var put = new bool[Total + lead]; int o = 0, p = 0;
                for (int r = 0; r < at.Count; r++)
                {
                    int to = at[r] + len[r]; Buffer.BlockCopy(s, p, full, o, to - p); o += to - p; p = to;
                    for (int q = 0; q < add[r]; q++) put[o++] = true;
                }
                Buffer.BlockCopy(s, p, full, o, n - p); Rate = rate; Left = left; Runs = at.Count; Exact = left == 0;
                Out = new byte[Total]; Put = new bool[Total]; Buffer.BlockCopy(full, lead, Out, 0, Total); Array.Copy(put, lead, Put, 0, Total); return true;
            }
            return false;
        }
        /// <summary>
        /// Some files shorten by so much that a stored run of, say, 17 zeros may have been 17 or 40 long. Every length that the rule
        /// allows is tried; blocks have to stay lined up, other pictures have to look like their smaller levels.
        /// </summary>
        public bool Unshrink(byte[] s, int lead, int rate)
        {
            src = s; n = s.Length; head = lead; int miss = Total + lead - n; Rate = rate; if (miss < 0) return false;
            if (miss == 0) { Runs = 0; Exact = true; Out = new byte[Total]; Put = new bool[Total]; Buffer.BlockCopy(s, lead, Out, 0, Total); if (!Tail) return true; }
            int least = 33 - Cut(33, rate); var at = new List<int>(); var len = new List<int>(); var ways = new List<int[]>(); var known = new Dictionary<int, int[]>();
            for (int i = 0; i < n;)
            {
                if (s[i] != 0) { i++; continue; } int e = i; while (e < n && s[e] == 0) e++; int L = e - i; i = e; if (L < least) continue; int[] w;
                if (!known.TryGetValue(L, out w)) { var l = new List<int>(); if (L <= 32) l.Add(0); for (int x = Math.Max(33, Math.Min(L + Cut(65536, rate), (int)(L * 256L / (257 - rate))) - 3); x - Cut(x, rate) <= L; x++) if (x - Cut(x, rate) == L) l.Add(x - L); known[L] = w = l.ToArray(); }
                if (w.Length == 0) w = new[] { 0 }; at.Add(e - L); len.Add(L); ways.Add(w);
            }
            var add = new int[at.Count]; int sum = WaysByLook(at, len, ways, add, miss); if (Tail) return true; int rest = miss - sum; Left = rest;
            if (at.Count == 0 && miss > 0 || Math.Abs(rest) > Math.Max(64, Total / 500)) return false;
            foreach (int big in Enumerable.Range(0, len.Count).OrderByDescending(q => len[q])) { if (rest == 0) break; int d = rest > 0 ? rest : Math.Max(rest, -add[big]); add[big] += d; rest -= d; }
            if (rest != 0) return false; var full = new byte[Total + lead]; var put = new bool[Total + lead]; int o = 0, p = 0;
            for (int r = 0; r < at.Count; r++) { int to = at[r] + len[r]; Buffer.BlockCopy(s, p, full, o, to - p); o += to - p; p = to; for (int q = 0; q < add[r]; q++) put[o++] = true; }
            Buffer.BlockCopy(s, p, full, o, n - p); Runs = at.Count; Exact = Left == 0; Out = new byte[Total]; Put = new bool[Total]; Buffer.BlockCopy(full, lead, Out, 0, Total); Array.Copy(put, lead, Put, 0, Total); return true;
        }
        /// <summary>From the end of the data, level by level: each level has to look like the smaller one, which is finished by then.</summary>
        int WaysByLook(List<int> at, List<int> len, List<int[]> ways, int[] add, int miss)
        {
            int co = Kind == 2 ? 8 : 0; byte[] avg = unc ? null : Averages();
            // what the runs in front can still add: keeps the total reachable
            var restLo = new int[at.Count + 1]; var restHi = new int[at.Count + 1]; for (int r = 0; r < at.Count; r++) { restLo[r + 1] = restLo[r] + ways[r][0]; restHi[r + 1] = restHi[r] + ways[r][ways[r].Length - 1]; }
            int R = at.Count, m = Levels.Count - 1; int Band = 600 * Wide; float give = 4000 * Wide;
            var refv = new byte[Total + 1]; Out = new byte[Total]; var sum = new long[Total + 1]; var cost = new float[] { 0 }; int lo = 0; var back = new ushort[R][]; var backLo = new int[R]; int basePos = Total, p = n;
            for (int r = R; r >= 0; r--)
            {
                if ((r & 63) == 0) Check(); int start = r > 0 ? at[r - 1] + len[r - 1] : 0;
                while (p > start)
                {
                    int take = Math.Min(128, p - start), from = p - take, outAt = basePos - take, bx = Best(cost) + lo;
                    while (m > 0 && outAt - bx < Levels[m].Off)
                    {
                        // writes what is settled so far; the next larger level is compared with it
                        int x = bx, q = r, pos = basePos - bx, pp = p; Array.Clear(Out, Math.Max(0, pos), Total - Math.Max(0, pos));
                        for (; ; q++) { int e = q < R ? at[q] : n, a = Math.Max(0, -pos), c = Math.Min(e - pp, Total - pos); if (c > a) Buffer.BlockCopy(src, pp + a, Out, pos + a, c - a); if (q >= R) break; int d = back[q][x - backLo[q]]; pos += e - pp + len[q] + d; x -= d; pp = e + len[q]; }
                        Guide(m, refv); m--; var l = Levels[m]; for (int k = l.Off; k < l.Off + l.Size; k++) sum[k + 1] = sum[k] + refv[k]; for (int k = l.Off + l.Size + 1; k <= l.Off + l.Size + Levels[m + 1].Size && k <= Total; k++) sum[k] = sum[l.Off + l.Size];
                    }
                    int end = m + 1 < Levels.Count ? Levels[m].Off + Levels[m].Size : 0, beg = Levels[m].Off;
                    for (int k = 0; k < cost.Length; k++)
                    {
                        if (cost[k] >= Inf) continue; int o = outAt - (lo + k), c = 0, a = Math.Max(0, beg - o), b = Math.Min(take, end - o);
                        if (!unc)
                        {
                            int q0 = a + ((co - o - a) % BB + BB) % BB, stop = Math.Min(b, (r < R ? at[r] : n) - from - 7);
                            for (int q = q0; q < stop; q += BB) { int i = (from + q) * 3, j = o + q; int d = avg[i] - refv[j], e = avg[i + 1] - refv[j + 1], f = avg[i + 2] - refv[j + 2]; c += (d < 0 ? -d : d) + (e < 0 ? -e : e) + (f < 0 ? -f : f); if (Kind == 1) { if ((src[from + q] | src[from + q + 1] << 8) < (src[from + q + 2] | src[from + q + 3] << 8)) c += 60; } else if ((src[from + q] | src[from + q + 1] << 8) < (src[from + q + 2] | src[from + q + 3] << 8)) c += 120; }
                            cost[k] += c; continue;
                        }
                        for (int q = a; q < b; q++) { int d = src[from + q] - refv[o + q]; c += d < 0 ? -d : d; } cost[k] += c;
                    }
                    p = from; basePos = outAt;
                }
                if (r == 0) break;
                int run = r - 1, L = len[run]; var w = ways[run]; int most = w[w.Length - 1], nlo = lo; float bv = cost[Best(cost)]; var nc = new float[cost.Length + most]; var nb = new ushort[nc.Length]; for (int k = 0; k < nc.Length; k++) nc[k] = Inf;
                int lb = Levels[m].Off, le = m + 1 < Levels.Count ? Levels[m].Off + Levels[m].Size : 0;
                for (int k = 0; k < cost.Length; k++)
                {
                    if (cost[k] > bv + give) continue; int e = basePos - (lo + k);
                    foreach (int d in w) { int x = lo + k + d; if (!Tail && (miss - x < restLo[run] - Slack || miss - x > restHi[run] + Slack)) continue; float v = cost[k]; if (!unc) v += (L + d) % 8 == 0 ? 0 : (L + d) % 4 == 0 ? 10 : 30; int a = Math.Max(lb, e - L - d), b = Math.Min(le, e); if (b > a) v += sum[b] - sum[a]; int j = k + d; if (v < nc[j]) { nc[j] = v; nb[j] = (ushort)d; } }
                }
                int c0 = Best(nc), f0 = Math.Max(0, c0 - Band), f1 = Math.Min(nc.Length - 1, c0 + Band); while (f0 < c0 && nc[f0] > nc[c0] + give) f0++; while (f1 > c0 && nc[f1] > nc[c0] + give) f1--;
                cost = new float[f1 - f0 + 1]; Array.Copy(nc, f0, cost, 0, cost.Length); back[run] = new ushort[cost.Length]; Array.Copy(nb, f0, back[run], 0, cost.Length); lo = nlo + f0; backLo[run] = lo; basePos -= L; p = at[run];
            }
            LastCost = cost[Best(cost)] / ((double)Total / (unc ? 1 : BB)); if (Tail) return 0; int y = miss; if (y < lo || y >= lo + cost.Length || cost[y - lo] >= Inf) { y = Best(cost) + lo; for (int k = 0; k < cost.Length; k++) if (cost[k] < Inf && Math.Abs(lo + k - miss) < Math.Abs(y - miss)) y = lo + k; } int all = y;
            for (int r = 0; r < R; r++) { int d = back[r][y - backLo[r]]; add[r] = d; y -= d; }
            return all;
        }

        /// <summary>
        /// The same skins also shorten long repeating patterns by a few bytes. Nothing marks the places, but behind each one
        /// all blocks are shifted. This finds the shift of every block for which the picture makes sense, and repeats the pattern there.
        /// </summary>
        public bool Slip(byte[] s, int lead)
        {
            int n = s.Length - lead, miss = Total - n, blocks = Total / BB, D = miss + 1, co = Kind == 2 ? 8 : 0; if (unc || miss < 1 || miss > 1500 || (long)blocks * D > 600000000) return false;
            var bad = new float[n]; fixed (byte* S0 = s)
            {
                byte* S = S0 + lead;
                for (int i = 0; i + BB <= n; i++)
                {
                    byte* c = S + i + co; int a = c[0] | c[1] << 8, b = c[2] | c[3] << 8; float v = a < b ? 14 : 0; v += (Math.Abs((a >> 11) - (b >> 11)) + Math.Abs((a >> 5 & 63) - (b >> 5 & 63)) * 0.5f + Math.Abs((a & 31) - (b & 31))) * 0.15f;
                    if (i >= BB) { byte* d = c - BB; int e = d[0] | d[1] << 8, f = d[2] | d[3] << 8; v += Math.Min(16, (Math.Abs((a >> 11) - (e >> 11)) + Math.Abs((a >> 5 & 63) - (e >> 5 & 63)) * 0.5f + Math.Abs((a & 31) - (e & 31)) + Math.Abs((b >> 11) - (f >> 11)) + Math.Abs((b >> 5 & 63) - (f >> 5 & 63)) * 0.5f + Math.Abs((b & 31) - (f & 31))) * 0.4f); } bad[i] = v;
                }
            }
            var cost = new float[D]; for (int d = 1; d < D; d++) cost[d] = 60 + d * 0.5f; var from = new ushort[(long)blocks * D];
            for (int k = 0; k < blocks; k++)
            {
                if ((k & 1023) == 0) Check(); float run = Inf; int at = 0; long row = (long)k * D;
                for (int d = 0; d < D; d++)
                {
                    float own = cost[d]; int src2 = d; if (k > 0 && run + d * 0.5f + 60 < own) { own = run + d * 0.5f + 60; src2 = at; } if (cost[d] - d * 0.5f < run) { run = cost[d] - d * 0.5f; at = d; }
                    from[row + d] = (ushort)src2; int i = k * BB - d; cost[d] = own + (i < 0 ? 0 : i + BB > n ? 40 : bad[i]);
                }
            }
            var shift = new int[blocks]; for (int k = blocks - 1, d = miss; k >= 0; k--) { shift[k] = d; d = from[(long)k * D + d]; }
            Out = new byte[Total]; Put = new bool[Total]; Runs = 0;
            for (int k = 0; k < blocks; k++)
            {
                int d = shift[k], was = k == 0 ? 0 : shift[k - 1];
                for (int j = 0; j < BB; j++) { int o = k * BB + j, i = o - d; if (i >= 0 && i < n && i >= o - j - was) Out[o] = s[lead + i]; else { Out[o] = o >= BB ? Out[o - BB] : i >= 0 && i < n ? s[lead + i] : (byte)0; Put[o] = true; } }
                if (d == was) continue; Runs++;
                // where in the block before the pattern was cut does not show; this block is read with the new shift, the bytes in between are a repetition
                int f = k * BB - d; bool odd = k > 0 && (f < 0 || f + BB > n || bad[f] > 9);
                for (int j = 0; j < BB; j++) { int i = f + j, o = k * BB + j; if (odd) { Out[o] = Out[o - BB]; Put[o] = true; } else if (i >= 0 && i < n) { Out[o] = s[lead + i]; Put[o] = false; } }
            }
            src = s; Exact = true; return true;
        }
        int head; public int Rate, Left;
        public static int Cut(int len, int rate) { return len <= 32 ? 0 : Math.Min(len, 65536) * rate / 256; }

        /// <summary>
        /// Settles the length of every run so that blocks (or channels) stay aligned: best path over the
        /// alignment after each run. Lengths that break the rule are possible but have to pay for it.
        /// </summary>
        int Choose(List<int> at, List<int> len, int[] add, bool[] amb, int miss)
        {
            int step = unc ? bpp : BB, R = at.Count; var best = new float[step]; for (int p = 1; p < step; p++) best[p] = Inf;
            var back = new sbyte[R, step]; var al = new float[step]; bool fine = step > 1;
            for (int r = 0; r < R; r++)
            {
                int from = at[r] + len[r], to = r + 1 < R ? at[r + 1] : n; var nb = new float[step];
                for (int p = 0; p < step; p++) { nb[p] = Inf; al[p] = fine ? Aligned(from, to, (from + p + (step << 8) - head) % step) : 0; }
                for (int p = 0; p < step; p++)
                {
                    if (best[p] >= Inf) continue;
                    for (int d = fine ? -2 : 0; d <= (fine ? 3 : 1); d++)
                    {
                        if (add[r] + d < 0 || d == 1 && !amb[r] && !fine) continue;
                        float pen = (d == 0 || d == 1 && amb[r] ? 0 : 60) + ((len[r] + add[r] + d) % 8 != 0 ? 1 : 0); int q = (p + add[r] + d) % step; float v = best[p] + pen + al[q];
                        if (v < nb[q]) { nb[q] = v; back[r, q] = (sbyte)d; }
                    }
                }
                best = nb;
            }
            int sum = 0; for (int r = R - 1, p = miss % step; r >= 0; r--) { int d = back[r, p]; p = ((p - add[r] - d) % step + step) % step; add[r] += d; sum += add[r]; }
            return sum;
        }
        float Aligned(int from, int to, int phase)
        {
            int step = unc ? bpp : BB; float c = 0; int p = from + (step - phase) % step;
            int co = Kind == 2 ? 8 : 0;
            for (; p + 2 * step <= to; p += step)
            {
                int a = src[p + co] | src[p + co + 1] << 8, b = src[p + co + 2] | src[p + co + 3] << 8, d = src[p + step + co] | src[p + step + co + 1] << 8;
                if (a < b) c += 30; c += Math.Abs((a >> 11) - (d >> 11)) + Math.Abs((a & 31) - (d & 31)) + Math.Abs((a >> 5 & 63) - (d >> 5 & 63)) * 0.5f;
            }
            return c;
        }

        /// <summary>
        /// Uncompressed images have no blocks to align. Here the runs are settled from the end of the data, level by
        /// level: each level has to look like the smaller one, which is already finished at that point.
        /// </summary>
        int ChooseSum(List<int> at, List<int> len, int[] add, bool[] amb, int miss, int low)
        {
            int R = at.Count, need = miss - low, m = Levels.Count - 1; const int D0 = -2, D1 = 3, Band = 400;
            var refv = new byte[Total]; Out = new byte[Total];
            var sum = new long[Total + 1];                                          // of refv, inside finished levels
            var cost = new float[] { 0 }; int lo = 0; var back = new sbyte[R][]; var backLo = new int[R];
            int basePos = Total, p = n;                                             // output position of byte p when no run is longer than the rule says
            for (int r = R; r >= 0; r--)
            {
                int start = r > 0 ? at[r - 1] + len[r - 1] : 0;
                while (p > start)
                {
                    int take = Math.Min(128, p - start), from = p - take, outAt = basePos - take, bx = Best(cost) + lo;
                    while (m > 0 && outAt - bx < Levels[m].Off)
                    {
                        Place(at, len, add, back, backLo, r, p, basePos, bx); Guide(m, refv); m--;
                        var l = Levels[m]; for (int q = l.Off; q < l.Off + l.Size; q++) sum[q + 1] = sum[q] + refv[q];
                        for (int q = l.Off + l.Size + 1; q <= l.Off + l.Size + Levels[m + 1].Size && q <= Total; q++) sum[q] = sum[l.Off + l.Size];
                    }
                    int end = m + 1 < Levels.Count ? Levels[m].Off + Levels[m].Size : 0, beg = Levels[m].Off;
                    for (int k = 0; k < cost.Length; k++)
                    {
                        if (cost[k] >= Inf) continue; int o = outAt - (lo + k); int c = 0;
                        int a = Math.Max(0, beg - o), b = Math.Min(take, end - o);
                        for (int q = a; q < b; q++) { int d = src[from + q] - refv[o + q]; c += d < 0 ? -d : d; }
                        cost[k] += c;
                    }
                    p = from; basePos = outAt;
                }
                if (r == 0) break;
                int run = r - 1, L = len[run] + add[run]; float bv = cost[Best(cost)]; var nc = new float[cost.Length + D1 - D0]; var nb = new sbyte[nc.Length]; int nlo = lo + D0;
                for (int k = 0; k < nc.Length; k++) nc[k] = Inf;
                int lb = Levels[m].Off, le = m + 1 < Levels.Count ? Levels[m].Off + Levels[m].Size : 0;
                for (int k = 0; k < cost.Length; k++)
                {
                    if (cost[k] > bv + 6000) continue; int e = basePos - (lo + k);
                    for (int d = D0; d <= D1; d++)
                    {
                        if (add[run] + d < 0) continue; float v = cost[k] + (d == 0 || d == 1 && amb[run] ? 0 : 300);
                        int a = Math.Max(lb, e - L - d), b = Math.Min(le, e); if (b > a) v += sum[b] - sum[a];
                        int j = k + d - D0; if (v < nc[j]) { nc[j] = v; nb[j] = (sbyte)d; }
                    }
                }
                int c0 = Best(nc), f0 = Math.Max(0, c0 - Band), f1 = Math.Min(nc.Length - 1, c0 + Band); while (f0 < c0 && nc[f0] > nc[c0] + 6000) f0++; while (f1 > c0 && nc[f1] > nc[c0] + 6000) f1--;
                cost = new float[f1 - f0 + 1]; Array.Copy(nc, f0, cost, 0, cost.Length); back[run] = new sbyte[cost.Length]; Array.Copy(nb, f0, back[run], 0, cost.Length);
                lo = nlo + f0; backLo[run] = lo; basePos -= L; p = at[run];
            }
            int x = need; if (x < lo || x >= lo + cost.Length || cost[x - lo] >= Inf) x = Best(cost) + lo;
            for (int r = 0, y = x; r < R; r++) { int d = back[r][y - backLo[r]]; add[r] += d; y -= d; }
            return need - x;
        }
        static int Best(float[] c) { int b = 0; for (int i = 1; i < c.Length; i++) if (c[i] < c[b]) b = i; return b; }

        /// <summary>Writes the best solution so far, from run r to the end.</summary>
        void Place(List<int> at, List<int> len, int[] add, sbyte[][] back, int[] backLo, int r, int p, int basePos, int x)
        {
            int o = basePos - x; Array.Clear(Out, Math.Max(0, o), Total - Math.Max(0, o));
            for (; ; r++)
            {
                int e = r < at.Count ? at[r] : n, a = Math.Max(0, -o), c = Math.Min(e - p, Total - o); if (c > a) Buffer.BlockCopy(src, p + a, Out, o + a, c - a);
                if (r >= at.Count) break;
                int d = back[r][x - backLo[r]]; o += e - p + len[r] + add[r] + d; x -= d; p = e + len[r];
            }
        }

        public bool Tail; public double LastCost; public int Slack, Wide = 1;
        /// <summary>Average colour of the block that would start at each stored byte.</summary>
        byte[] Averages()
        {
            var r = new byte[n * 3]; var w = new int[2, 256]; var half = new int[256];       // share of the second colour in sixths; black share of the 3 colour kind
            for (int b = 0; b < 256; b++) for (int k = 0; k < 4; k++) { int v = b >> k * 2 & 3; w[0, b] += v == 0 ? 0 : v == 1 ? 6 : v == 2 ? 2 : 4; w[1, b] += v == 0 ? 0 : v == 1 ? 6 : v == 2 ? 3 : 0; if (v == 3) half[b]++; }
            for (int i = 0; i + 8 <= n; i++)
            {
                int a = src[i] | src[i + 1] << 8, b = src[i + 2] | src[i + 3] << 8, t = Kind == 1 && a <= b ? 1 : 0, s = w[t, src[i + 4]] + w[t, src[i + 5]] + w[t, src[i + 6]] + w[t, src[i + 7]], black = t == 0 ? 0 : (half[src[i + 4]] + half[src[i + 5]] + half[src[i + 6]] + half[src[i + 7]]) * 6, f = 96 - s - black;
                r[i * 3] = (byte)(((a >> 11) * f + (b >> 11) * s) * 255 / 2976); r[i * 3 + 1] = (byte)(((a >> 5 & 63) * f + (b >> 5 & 63) * s) * 255 / 6048); r[i * 3 + 2] = (byte)(((a & 31) * f + (b & 31) * s) * 255 / 2976);
            }
            return r;
        }

        /// <summary>What level m - 1 should look like according to level m.</summary>
        void Guide(int m, byte[] refv)
        {
            Level s = Levels[m], b = Levels[m - 1];
            if (!unc)
            {
                byte[] im = Image(s); int bw = Math.Max(1, (b.W + 3) / 4), bh = Math.Max(1, (b.H + 3) / 4), co = Kind == 2 ? 8 : 0;
                for (int y = 0; y < bh; y++) for (int x = 0; x < bw; x++) for (int k = 0; k < 3; k++)
                        {
                            int x0 = Math.Min(s.W - 1, x * 2), x1 = Math.Min(s.W - 1, x * 2 + 1), y0 = Math.Min(s.H - 1, y * 2) * s.W, y1 = Math.Min(s.H - 1, y * 2 + 1) * s.W;
                            refv[b.Off + (y * bw + x) * BB + co + k] = (byte)(im[(y0 + x0) * 4 + k] + im[(y0 + x1) * 4 + k] + im[(y1 + x0) * 4 + k] + im[(y1 + x1) * 4 + k] >> 2);
                        }
                return;
            }
            for (int y = 0; y < b.H; y++) for (int x = 0; x < b.W; x++)
                {
                    int f = s.Off + (Math.Min(s.H - 1, y / 2) * s.W + Math.Min(s.W - 1, x / 2)) * bpp, t = b.Off + (y * b.W + x) * bpp;
                    for (int k = 0; k < bpp; k++) refv[t + k] = Out[f + k];
                }
        }
    }
}
