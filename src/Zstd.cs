// Self-contained zstd frame decoder (RFC 8878), no dictionary support.
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace R3E
{
    /// <summary>Unmanaged buffer: game archives unpack to more than a .NET array can hold.</summary>
    public unsafe sealed class NativeBuffer : IDisposable
    {
        public byte* Ptr;
        public readonly long Length;
        const int Pad = 32;

        public NativeBuffer(long length)
        {
            Length = length;
            Ptr = (byte*)Marshal.AllocHGlobal(new IntPtr(length + Pad));
            for (int i = 0; i < Pad; i++) Ptr[length + i] = 0;
        }

        public static NativeBuffer FromFile(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16))
            {
                var buf = new NativeBuffer(fs.Length);
                try
                {
                    var tmp = new byte[1 << 20];
                    long pos = 0;
                    while (pos < buf.Length)
                    {
                        int n = fs.Read(tmp, 0, (int)Math.Min(tmp.Length, buf.Length - pos));
                        if (n <= 0) throw new EndOfStreamException("Unexpected end of " + path);
                        Marshal.Copy(tmp, 0, new IntPtr(buf.Ptr + pos), n);
                        pos += n;
                    }
                    return buf;
                }
                catch { buf.Dispose(); throw; }
            }
        }

        public static void Copy(byte* from, byte* to, long count)
        {
            long i = 0; for (; i + 8 <= count; i += 8) *(ulong*)(to + i) = *(ulong*)(from + i);
            for (; i < count; i++) to[i] = from[i];
        }

        public void CopyTo(Stream output, long offset, long count)
        {
            if (offset < 0 || count < 0 || offset + count > Length) throw new InvalidDataException("Range outside of archive");
            var tmp = new byte[(int)Math.Min(1 << 20, Math.Max(1, count))];
            while (count > 0)
            {
                int n = (int)Math.Min(tmp.Length, count);
                Marshal.Copy(new IntPtr(Ptr + offset), tmp, 0, n);
                output.Write(tmp, 0, n);
                offset += n; count -= n;
            }
        }

        public byte[] Slice(long offset, int count)
        {
            if (offset < 0 || count < 0 || offset + count > Length) throw new InvalidDataException("Range outside of archive");
            var r = new byte[count];
            Marshal.Copy(new IntPtr(Ptr + offset), r, 0, count);
            return r;
        }

        public void Dispose()
        {
            if (Ptr != null) { Marshal.FreeHGlobal(new IntPtr(Ptr)); Ptr = null; }
            GC.SuppressFinalize(this);
        }
        ~NativeBuffer() { if (Ptr != null) Marshal.FreeHGlobal(new IntPtr(Ptr)); }
    }

    public unsafe sealed class ZstdDecoder
    {
        sealed class Fse
        {
            public int Log;
            public byte[] Sym = new byte[512];
            public byte[] Bits = new byte[512];
            public ushort[] Base = new ushort[512];
        }

        /// <summary>Reads bits from the end of a buffer to its start; bits before the start read as zero.</summary>
        struct BackBits
        {
            byte* p; public long Pos;
            public void Init(byte* start, long len)
            {
                if (len <= 0 || start[len - 1] == 0) throw Bad("bitstream end mark");
                p = start;
                Pos = len * 8 - 8 + HighBit(start[len - 1]);
            }
            public uint Peek(int n)
            {
                if (n == 0) return 0;
                long q = Pos - n;
                if (q >= 0) return (uint)((*(ulong*)(p + (q >> 3)) >> (int)(q & 7)) & ((1UL << n) - 1));
                if (Pos <= 0) return 0;
                ulong v = *(ulong*)p & ((1UL << (int)Pos) - 1);
                return (uint)(v << (int)(-q));
            }
            public uint Read(int n) { uint v = Peek(n); Pos -= n; return v; }
        }

        static readonly int[] LLBase = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 18, 20, 22, 24, 28, 32, 40, 48, 64, 128, 256, 512, 1024, 2048, 4096, 8192, 16384, 32768, 65536 };
        static readonly int[] LLBits = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 3, 3, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
        static readonly int[] MLBase = { 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 37, 39, 41, 43, 47, 51, 59, 67, 83, 99, 131, 259, 515, 1027, 2051, 4099, 8195, 16387, 32771, 65539 };
        static readonly int[] MLBits = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 3, 3, 4, 4, 5, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
        static readonly short[] LLDef = { 4, 3, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 1, 1, 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 3, 2, 1, 1, 1, 1, 1, -1, -1, -1, -1 };
        static readonly short[] OFDef = { 1, 1, 1, 1, 1, 1, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, -1, -1, -1, -1, -1 };
        static readonly short[] MLDef = { 1, 4, 3, 2, 2, 2, 2, 2, 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, -1, -1, -1, -1, -1, -1, -1 };

        readonly Fse[] cur = { new Fse(), new Fse(), new Fse() };   // LL, OF, ML
        readonly bool[] have = new bool[3];
        readonly Fse weightTable = new Fse();
        readonly byte[] hufSym = new byte[1 << 12], hufLen = new byte[1 << 12];
        int hufLog;
        readonly byte[] lits = new byte[(1 << 17) + 32];
        readonly short[] norm = new short[256];
        readonly int[] next = new int[256];
        long rep0, rep1, rep2;

        static InvalidDataException Bad(string what) { return new InvalidDataException("Corrupt zstd data: " + what); }
        static int HighBit(uint v) { int r = -1; while (v != 0) { v >>= 1; r++; } return r; }

        /// <summary>Decodes all consecutive frames and returns the number of bytes written.</summary>
        public static long Decode(byte* src, long srcLen, byte* dst, long dstLen)
        {
            long used = 0, made = 0;
            while (srcLen - used >= 4)
            {
                uint magic = *(uint*)(src + used);
                if ((magic & 0xFFFFFFF0) == 0x184D2A50) { used += 8 + (long)*(uint*)(src + used + 4); continue; }
                long took;
                made += new ZstdDecoder().Run(src + used, srcLen - used, dst + made, dstLen - made, out took);
                used += took;
            }
            if (used != srcLen) throw Bad("trailing data");
            return made;
        }

        long Run(byte* src, long srcLen, byte* dst, long dstLen, out long took)
        {
            byte* p = src, end = src + srcLen;
            if (srcLen < 6 || *(uint*)p != 0xFD2FB528) throw Bad("magic");
            p += 4;
            int d = *p++;
            bool single = (d & 0x20) != 0;
            if (!single) p++;
            int dict = d & 3;
            p += dict == 3 ? 4 : dict;
            int f = d >> 6;
            p += f == 0 ? (single ? 1 : 0) : f == 1 ? 2 : f == 2 ? 4 : 8;
            rep0 = 1; rep1 = 4; rep2 = 8;
            long outPos = 0;
            while (true)
            {
                if (end - p < 3) throw Bad("block header");
                int h = p[0] | p[1] << 8 | p[2] << 16; p += 3;
                int type = (h >> 1) & 3, size = h >> 3;
                if (type == 3) throw Bad("block type");
                if ((type == 1 ? 1 : size) > end - p) throw Bad("block size");
                if (type != 2)
                {
                    if (size > dstLen - outPos) throw Bad("output size");
                    if (type == 0) { for (int i = 0; i < size; i++) dst[outPos + i] = p[i]; p += size; }
                    else { byte v = *p++; for (int i = 0; i < size; i++) dst[outPos + i] = v; }
                    outPos += size;
                }
                else { outPos = Block(p, size, dst, outPos, dstLen); p += size; }
                if ((h & 1) != 0) break;
            }
            took = p - src + ((d & 4) != 0 ? 4 : 0);
            return outPos;
        }

        long Block(byte* p, int size, byte* dst, long o, long dstLen)
        {
            byte* end = p + size;
            int nLit;
            p = Literals(p, end, out nLit);
            if (p >= end) throw Bad("sequence header");
            int nSeq = *p++;
            if (nSeq == 255) { nSeq = (p[0] | p[1] << 8) + 0x7F00; p += 2; }
            else if (nSeq >= 128) nSeq = ((nSeq - 128) << 8) + *p++;
            int lp = 0;
            fixed (byte* lit = lits)
            {
                if (nSeq > 0)
                {
                    int modes = *p++;
                    p = Table(0, modes >> 6 & 3, p, end, LLDef, 6, 9, 35);
                    p = Table(1, modes >> 4 & 3, p, end, OFDef, 5, 8, 31);
                    p = Table(2, modes >> 2 & 3, p, end, MLDef, 6, 9, 52);
                    Fse ll = cur[0], of = cur[1], ml = cur[2];
                    var br = new BackBits(); br.Init(p, end - p);
                    int sl = (int)br.Read(ll.Log), so = (int)br.Read(of.Log), sm = (int)br.Read(ml.Log);
                    for (int i = 0; i < nSeq; i++)
                    {
                        int oc = of.Sym[so], mc = ml.Sym[sm], lc = ll.Sym[sl];
                        long ov = (1L << oc) + br.Read(oc);
                        int mlen = MLBase[mc] + (int)br.Read(MLBits[mc]);
                        int llen = LLBase[lc] + (int)br.Read(LLBits[lc]);
                        long off;
                        if (ov > 3) { off = ov - 3; rep2 = rep1; rep1 = rep0; rep0 = off; }
                        else
                        {
                            int idx = (int)ov + (llen == 0 ? 1 : 0);
                            if (idx == 1) off = rep0;
                            else if (idx == 2) { off = rep1; rep1 = rep0; rep0 = off; }
                            else { off = idx == 3 ? rep2 : rep0 - 1; rep2 = rep1; rep1 = rep0; rep0 = off; }
                        }
                        if (i + 1 < nSeq)
                        {
                            sl = ll.Base[sl] + (int)br.Read(ll.Bits[sl]);
                            sm = ml.Base[sm] + (int)br.Read(ml.Bits[sm]);
                            so = of.Base[so] + (int)br.Read(of.Bits[so]);
                        }
                        if (br.Pos < 0) throw Bad("sequence bitstream");
                        if (llen > nLit - lp || llen + (long)mlen > dstLen - o) throw Bad("sequence length");
                        Copy(dst + o, lit + lp, llen); lp += llen; o += llen;
                        if (off <= 0 || off > o) throw Bad("match offset");
                        byte* t = dst + o, s = t - off;
                        if (off >= 8)
                        {
                            int k = mlen;
                            while (k >= 8) { *(ulong*)t = *(ulong*)s; t += 8; s += 8; k -= 8; }
                            while (k-- > 0) *t++ = *s++;
                        }
                        else for (int k = 0; k < mlen; k++) t[k] = s[k];
                        o += mlen;
                    }
                }
                int rest = nLit - lp;
                if (rest > dstLen - o) throw Bad("output size");
                Copy(dst + o, lit + lp, rest);
                return o + rest;
            }
        }

        static void Copy(byte* d, byte* s, int n)
        {
            while (n >= 8) { *(ulong*)d = *(ulong*)s; d += 8; s += 8; n -= 8; }
            while (n-- > 0) *d++ = *s++;
        }

        byte* Literals(byte* p, byte* end, out int n)
        {
            int type = p[0] & 3, sf = p[0] >> 2 & 3;
            if (type < 2)
            {
                if ((sf & 1) == 0) { n = p[0] >> 3; p += 1; }
                else if (sf == 1) { n = (p[0] | p[1] << 8) >> 4; p += 2; }
                else { n = (p[0] | p[1] << 8 | p[2] << 16) >> 4; p += 3; }
                if (n > 1 << 17 || (type == 0 ? n : 1) > end - p) throw Bad("literal size");
                if (type == 0) { for (int i = 0; i < n; i++) lits[i] = p[i]; return p + n; }
                byte v = *p++;
                for (int i = 0; i < n; i++) lits[i] = v;
                return p;
            }
            ulong h = *(ulong*)p;
            int bits = sf < 2 ? 10 : sf == 2 ? 14 : 18;
            int hs = sf < 2 ? 3 : sf == 2 ? 4 : 5;
            int mask = (1 << bits) - 1;
            n = (int)(h >> 4) & mask;
            int comp = (int)(h >> (4 + bits)) & mask;
            p += hs;
            if (comp > end - p || n > 1 << 17) throw Bad("literal size");
            byte* lend = p + comp;
            if (type == 2) p = HuffTable(p, lend);
            else if (hufLog == 0) throw Bad("missing huffman table");
            fixed (byte* o = lits)
            {
                if (sf == 0) Huff(p, lend - p, o, n);
                else
                {
                    int a = p[0] | p[1] << 8, b = p[2] | p[3] << 8, c = p[4] | p[5] << 8;
                    p += 6;
                    long last = lend - p - a - b - c;
                    int seg = (n + 3) / 4;
                    if (last <= 0 || seg * 3 > n) throw Bad("literal streams");
                    Huff(p, a, o, seg); p += a;
                    Huff(p, b, o + seg, seg); p += b;
                    Huff(p, c, o + seg * 2, seg); p += c;
                    Huff(p, last, o + seg * 3, n - seg * 3);
                }
            }
            return lend;
        }

        void Huff(byte* s, long len, byte* o, int n)
        {
            var br = new BackBits(); br.Init(s, len);
            int log = hufLog;
            fixed (byte* sym = hufSym, bl = hufLen)
                for (int i = 0; i < n; i++)
                {
                    uint k = br.Peek(log);
                    o[i] = sym[k];
                    br.Pos -= bl[k];
                }
            if (br.Pos != 0) throw Bad("huffman stream");
        }

        byte* HuffTable(byte* p, byte* end)
        {
            var w = new byte[256];
            int n = 0, hb = *p++;
            if (hb >= 128)
            {
                n = hb - 127;
                for (int i = 0; i < n; i++) w[i] = (byte)((i & 1) == 0 ? p[i / 2] >> 4 : p[i / 2] & 15);
                p += (n + 1) / 2;
            }
            else
            {
                byte* e = p + hb;
                if (e > end) throw Bad("huffman weights");
                byte* q = ReadFse(weightTable, p, e, 6, 255);
                var br = new BackBits(); br.Init(q, e - q);
                Fse t = weightTable;
                int s1 = (int)br.Read(t.Log), s2 = (int)br.Read(t.Log);
                while (true)
                {
                    if (n > 253) throw Bad("huffman weights");
                    w[n++] = t.Sym[s1];
                    s1 = t.Base[s1] + (int)br.Read(t.Bits[s1]);
                    if (br.Pos < 0) { w[n++] = t.Sym[s2]; break; }
                    w[n++] = t.Sym[s2];
                    s2 = t.Base[s2] + (int)br.Read(t.Bits[s2]);
                    if (br.Pos < 0) { w[n++] = t.Sym[s1]; break; }
                }
                p = e;
            }
            uint sum = 0;
            for (int i = 0; i < n; i++) if (w[i] > 0) sum += 1u << (w[i] - 1);
            if (sum == 0) throw Bad("huffman weights");
            int log = HighBit(sum) + 1;
            uint left = (1u << log) - sum;
            if (log > 11 || (left & (left - 1)) != 0) throw Bad("huffman weights");
            w[n++] = (byte)(HighBit(left) + 1);
            int pos = 0;
            for (int weight = 1; weight <= log; weight++)
                for (int s = 0; s < n; s++)
                    if (w[s] == weight)
                        for (int k = 1 << (weight - 1); k > 0; k--) { hufSym[pos] = (byte)s; hufLen[pos++] = (byte)(log + 1 - weight); }
            hufLog = log;
            return p;
        }

        byte* Table(int which, int mode, byte* p, byte* end, short[] def, int defLog, int maxLog, int maxSym)
        {
            Fse t = cur[which];
            if (mode == 0) { Array.Copy(def, norm, def.Length); Build(t, def.Length, defLog); }
            else if (mode == 1)
            {
                if (*p > maxSym) throw Bad("symbol");
                t.Log = 0; t.Sym[0] = *p++; t.Bits[0] = 0; t.Base[0] = 0;
            }
            else if (mode == 2) p = ReadFse(t, p, end, maxLog, maxSym);
            else if (!have[which]) throw Bad("repeat table");
            have[which] = true;
            return p;
        }

        byte* ReadFse(Fse t, byte* p, byte* end, int maxLog, int maxSym)
        {
            long bit = 0;
            int log = (p[0] & 15) + 5; bit = 4;
            if (log > maxLog) throw Bad("table log");
            int remaining = (1 << log) + 1, threshold = 1 << log, nb = log + 1, s = 0;
            bool prev0 = false;
            while (remaining > 1)
            {
                if (p + (bit >> 3) >= end) throw Bad("table");
                if (prev0)
                {
                    int r;
                    do
                    {
                        r = (int)(*(uint*)(p + (bit >> 3)) >> (int)(bit & 7)) & 3; bit += 2;
                        for (int k = 0; k < r; k++) { if (s > maxSym) throw Bad("table symbol"); norm[s++] = 0; }
                    } while (r == 3);
                }
                if (s > maxSym) throw Bad("table symbol");
                int v = (int)(*(uint*)(p + (bit >> 3)) >> (int)(bit & 7));
                int max = 2 * threshold - 1 - remaining, count;
                if ((v & (threshold - 1)) < max) { count = v & (threshold - 1); bit += nb - 1; }
                else { count = v & (2 * threshold - 1); if (count >= threshold) count -= max; bit += nb; }
                count--;
                remaining -= count < 0 ? -count : count;
                norm[s++] = (short)count;
                prev0 = count == 0;
                while (remaining < threshold && threshold > 1) { nb--; threshold >>= 1; }
            }
            if (remaining != 1) throw Bad("table sum");
            Build(t, s, log);
            return p + ((bit + 7) >> 3);
        }

        void Build(Fse t, int n, int log)
        {
            int size = 1 << log, high = size - 1;
            for (int s = 0; s < n; s++)
                if (norm[s] == -1) { t.Sym[high--] = (byte)s; next[s] = 1; } else next[s] = norm[s];
            int step = (size >> 1) + (size >> 3) + 3, pos = 0;
            for (int s = 0; s < n; s++)
                for (int i = 0; i < norm[s]; i++)
                {
                    t.Sym[pos] = (byte)s;
                    do pos = (pos + step) & (size - 1); while (pos > high);
                }
            for (int i = 0; i < size; i++)
            {
                int x = next[t.Sym[i]]++;
                int nb = log - HighBit((uint)x);
                t.Bits[i] = (byte)nb;
                t.Base[i] = (ushort)((x << nb) - size);
            }
            t.Log = log;
        }
    }
}
