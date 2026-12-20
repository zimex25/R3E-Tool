// DDS header parsing and decoding to 32-bit BGRA.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace R3E
{
    public sealed class DdsInfo
    {
        public int Width, Height, Mips, Faces, Depth;
        public uint Flags, FourCC;
        public int Bits; public uint R, G, B, A;

        public static DdsInfo Parse(byte[] h)
        {
            Func<int, uint> u = o => BitConverter.ToUInt32(h, o);
            uint caps2 = u(112);
            int faces = 1;
            if ((caps2 & 0x200) != 0) { faces = 0; for (int i = 10; i < 16; i++) if ((caps2 >> i & 1) != 0) faces++; if (faces == 0) faces = 6; }
            return new DdsInfo
            {
                Height = (int)u(12), Width = (int)u(16), Depth = (caps2 & 0x200000) != 0 ? Math.Max(1, (int)u(24)) : 1, Mips = Math.Max(1, (int)u(28)),
                Flags = u(80), FourCC = u(84), Bits = (int)u(88), R = u(92), G = u(96), B = u(100), A = u(104), Faces = faces
            };
        }

        /// <summary>Description of an image whose header is not stored. Pixel layout comes from the kept part, if any.</summary>
        public static DdsInfo Make(int kind, int w, int h, int mips, byte[] kept)
        {
            var i = kept != null ? Parse(kept) : new DdsInfo { Flags = 4, FourCC = kind == 1 ? 0x31545844u : 0x35545844u };
            i.Width = w; i.Height = h; i.Mips = mips; i.Depth = i.Faces = 1; return i;
        }

        /// <summary>A complete 128-byte file header.</summary>
        public byte[] ToHeader()
        {
            var r = new byte[128]; Action<int, uint> set = (o, v) => Buffer.BlockCopy(BitConverter.GetBytes(v), 0, r, o, 4);
            set(0, 0x20534444); set(4, 124); set(8, (uint)(0x1007 | (Mips > 1 ? 0x20000 : 0) | (IsFourCC ? 0x80000 : 8))); set(12, (uint)Height); set(16, (uint)Width);
            set(20, (uint)(IsFourCC ? Level(Width, Height) : (Width * Bits + 7) / 8)); set(28, (uint)Mips); set(76, 32); set(80, Flags); set(84, FourCC); set(88, (uint)Bits); set(92, R); set(96, G); set(100, B); set(104, A);
            set(108, Mips > 1 ? 0x401008u : 0x1000u); return r;
        }

        string Code { get { return Encoding.ASCII.GetString(BitConverter.GetBytes(FourCC)); } }
        bool IsFourCC { get { return (Flags & 4) != 0; } }

        public string Format
        {
            get
            {
                if (!IsFourCC) return (A != 0 && R != 0 ? "RGBA" : R != 0 && G == 0 ? "L" : R != 0 ? "RGB" : "A") + Bits;
                if (FourCC == 111) return "R16F"; if (FourCC == 112) return "RG16F"; if (FourCC == 113) return "RGBA16F";
                if (FourCC == 114) return "R32F"; if (FourCC == 116) return "RGBA32F"; if (FourCC == 36) return "RGBA16";
                return Code;
            }
        }

        int BlockBytes
        {
            get
            {
                if (!IsFourCC) return 0;
                switch (Code) { case "DXT1": case "ATI1": case "BC4U": return 8; case "DXT2": case "DXT3": case "DXT4": case "DXT5": case "ATI2": case "BC5U": return 16; }
                return 0;
            }
        }
        int PixelBits
        {
            get
            {
                if (!IsFourCC) return Bits;
                switch (FourCC) { case 111: return 16; case 112: case 114: return 32; case 113: case 36: return 64; case 116: return 128; }
                return 0;
            }
        }

        /// <summary>File size implied by the header, or -1 for formats we do not know.</summary>
        public long ExpectedSize
        {
            get
            {
                if (Width < 1 || Height < 1 || Width > 32768 || Height > 32768 || Mips > 16) return 0;
                if (BlockBytes == 0 && PixelBits == 0) return -1;
                long s = 0;
                for (int m = 0; m < Mips; m++) s += Level(Math.Max(1, Width >> m), Math.Max(1, Height >> m)) * Math.Max(1, Depth >> m);
                return 128 + s * Faces;
            }
        }
        long Level(int w, int h)
        {
            return BlockBytes > 0 ? (long)((w + 3) / 4) * ((h + 3) / 4) * BlockBytes : ((long)w * PixelBits + 7) / 8 * h;
        }

        public bool CanDecode { get { return BlockBytes > 0 || (!IsFourCC && (Bits == 8 || Bits == 16 || Bits == 24 || Bits == 32)); } }

        /// <summary>Decodes one mip level of the first face to BGRA. Cube maps give their first face.</summary>
        public byte[] Decode(Func<long, int, byte[]> read, int mip, out int w, out int h)
        {
            mip = Math.Min(mip, Mips - 1);
            long off = 128;
            for (int m = 0; m < mip; m++) off += Level(Math.Max(1, Width >> m), Math.Max(1, Height >> m)) * Math.Max(1, Depth >> m);
            w = Math.Max(1, Width >> mip); h = Math.Max(1, Height >> mip);
            byte[] src = read(off, (int)Level(w, h));
            var dst = new byte[w * h * 4];
            if (BlockBytes > 0) Blocks(src, dst, w, h); else Plain(src, dst, w, h);
            return dst;
        }

        static int Shift(uint mask) { int s = 0; if (mask == 0) return 0; while ((mask & 1) == 0) { mask >>= 1; s++; } return s; }
        static byte Chan(uint v, uint mask, byte none)
        {
            if (mask == 0) return none;
            int s = Shift(mask); uint max = mask >> s;
            return (byte)(((v & mask) >> s) * 255UL / max);
        }

        void Plain(byte[] s, byte[] d, int w, int h)
        {
            int bpp = Bits / 8, row = (w * Bits + 7) / 8;
            bool grey = R != 0 && G == 0 && B == 0, alphaOnly = R == 0 && G == 0 && B == 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int p = y * row + x * bpp, q = (y * w + x) * 4; uint v = 0;
                    for (int k = 0; k < bpp; k++) v |= (uint)s[p + k] << (8 * k);
                    if (alphaOnly) { byte a = A != 0 ? Chan(v, A, 255) : (byte)v; d[q] = d[q + 1] = d[q + 2] = a; d[q + 3] = 255; continue; }
                    byte r = Chan(v, R, 0);
                    d[q + 2] = r; d[q + 1] = grey ? r : Chan(v, G, 0); d[q] = grey ? r : Chan(v, B, 0); d[q + 3] = Chan(v, A, 255);
                }
        }

        void Blocks(byte[] s, byte[] d, int w, int h)
        {
            string code = Code; int size = BlockBytes, p = 0;
            var c = new int[16]; var a0 = new byte[8]; var alpha = new byte[16]; var second = new byte[16];
            for (int by = 0; by < h; by += 4)
                for (int bx = 0; bx < w; bx += 4, p += size)
                {
                    bool two = code == "ATI2" || code == "BC5U", one = code == "ATI1" || code == "BC4U";
                    if (one || two)
                    {
                        Alpha(s, p, a0, alpha); if (two) Alpha(s, p + 8, a0, second);
                        for (int i = 0; i < 16; i++)
                        {
                            int x = bx + (i & 3), y = by + (i >> 2); if (x >= w || y >= h) continue;
                            int q = (y * w + x) * 4;
                            if (one) { d[q] = d[q + 1] = d[q + 2] = alpha[i]; }
                            else
                            {   // ATI2 stores Y then X; rebuild Z
                                double ny = alpha[i] / 127.5 - 1, nx = second[i] / 127.5 - 1;
                                d[q + 2] = second[i]; d[q + 1] = alpha[i]; d[q] = (byte)(127.5 + 127.5 * Math.Sqrt(Math.Max(0, 1 - nx * nx - ny * ny)));
                            }
                            d[q + 3] = 255;
                        }
                        continue;
                    }
                    int cp = p;
                    bool dxt1 = code == "DXT1";
                    if (!dxt1)
                    {
                        if (code == "DXT5" || code == "DXT4") Alpha(s, p, a0, alpha);
                        else for (int i = 0; i < 16; i++) alpha[i] = (byte)((s[p + i / 2] >> (4 * (i & 1)) & 15) * 17);
                        cp += 8;
                    }
                    int c0 = s[cp] | s[cp + 1] << 8, c1 = s[cp + 2] | s[cp + 3] << 8;
                    Rgb(c0, c, 0); Rgb(c1, c, 4);
                    bool four = !dxt1 || c0 > c1;
                    for (int k = 0; k < 3; k++)
                    {
                        c[8 + k] = four ? (2 * c[k] + c[4 + k]) / 3 : (c[k] + c[4 + k]) / 2;
                        c[12 + k] = four ? (c[k] + 2 * c[4 + k]) / 3 : 0;
                    }
                    c[3] = c[7] = c[11] = 255; c[15] = four ? 255 : 0;
                    uint ix = BitConverter.ToUInt32(s, cp + 4);
                    for (int i = 0; i < 16; i++, ix >>= 2)
                    {
                        int x = bx + (i & 3), y = by + (i >> 2); if (x >= w || y >= h) continue;
                        int q = (y * w + x) * 4, e = (int)(ix & 3) * 4;
                        d[q] = (byte)c[e]; d[q + 1] = (byte)c[e + 1]; d[q + 2] = (byte)c[e + 2];
                        d[q + 3] = dxt1 ? (byte)c[e + 3] : alpha[i];
                    }
                }
        }
        static void Rgb(int v, int[] c, int at)
        {
            int r = v >> 11, g = v >> 5 & 63, b = v & 31;
            c[at] = b << 3 | b >> 2; c[at + 1] = g << 2 | g >> 4; c[at + 2] = r << 3 | r >> 2;
        }
        static void Alpha(byte[] s, int p, byte[] a, byte[] o)
        {
            a[0] = s[p]; a[1] = s[p + 1];
            if (a[0] > a[1]) for (int i = 1; i < 7; i++) a[i + 1] = (byte)(((7 - i) * a[0] + i * a[1]) / 7);
            else { for (int i = 1; i < 5; i++) a[i + 1] = (byte)(((5 - i) * a[0] + i * a[1]) / 5); a[6] = 0; a[7] = 255; }
            ulong bits = 0; for (int i = 0; i < 6; i++) bits |= (ulong)s[p + 2 + i] << (8 * i);
            for (int i = 0; i < 16; i++, bits >>= 3) o[i] = a[bits & 7];
        }

        public static Bitmap ToBitmap(byte[] bgra, int w, int h, bool opaque)
        {
            var bmp = new Bitmap(w, h, opaque ? PixelFormat.Format32bppRgb : PixelFormat.Format32bppArgb);
            var d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, bmp.PixelFormat);
            for (int y = 0; y < h; y++) Marshal.Copy(bgra, y * w * 4, new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), w * 4);
            bmp.UnlockBits(d);
            return bmp;
        }
    }
}
