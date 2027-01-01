// The roof flag of the Lada Granta 16T no. 12 lost the data of its two ends. Its middle is whole and all its edges are straight lines,
// so the edges measured in the middle are carried on to the ends. Only the damaged rows are painted.
using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
    static class Flag
    {
        public const string Name = "lada_granta_16t_12__12_body_col";
        const int W = 4096, H = 2048;
        static readonly double[] White = { 255, 255, 255 }, Red = { 255, 0, 0 }, Blue = { 0, 0, 101 }, Dark = { 22, 22, 22 };
        // x of the left rim of the roof by row, and the row of the upper rim by x
        static readonly double[] rimY = { 680, 703, 730, 760, 800, 820, 850, 880, 910, 1210, 1240, 1270, 1300, 1320, 1335 }, rimX = { 1279, 1272, 1261.5, 1255, 1248, 1244, 1239, 1234, 1230, 1242, 1248, 1253, 1259, 1264, 1270 };
        static readonly double[] topX = { 1255, 1280, 1345, 1370, 1480, 1612 }, topY = { 690, 694, 700, 704, 711, 714 };

        static double Line(double[] x, double[] y, double at) { if (at <= x[0]) return y[0]; for (int i = 1; i < x.Length; i++) if (at <= x[i]) return y[i - 1] + (y[i] - y[i - 1]) * (at - x[i - 1]) / (x[i] - x[i - 1]); return y[y.Length - 1]; }

        static double[] Colour(double x, double y)
        {
            bool up = y < 1010; double a = up ? 1345 : 1343, b = up ? 1370 : 1369, c = up ? 1461 : 1459, d = up ? 1487 : 1485; const double k = 0.6222;
            if (x >= b && x < c) return Red; if (x >= a && x < d) return White;
            double w0, r0, r1, w1; bool left = x < a;
            if (up && left) { double t = k * (y - 850); w0 = 1261 + t; r0 = 1280.3 + t; r1 = 1307 + t; w1 = 1352.7 + t; }
            else if (up) { double t = -k * (y - 850); w0 = 1477.5 + t; r0 = 1493.7 + t; r1 = 1522.6 + t; w1 = 1568.3 + t; }
            else if (left) { double t = -k * (y - 1240); w0 = 1237.4 + t; r0 = 1282.5 + t; r1 = 1311.3 + t; w1 = 1328 + t; }
            else { double t = k * (y - 1240); w0 = 1500.5 + t; r0 = 1546.5 + t; r1 = 1574 + t; w1 = 1592.7 + t; }
            return x >= r0 && x < r1 ? Red : x >= w0 && x < w1 ? White : Blue;
        }

        public static bool Fix(byte[] dds)
        {
            const int off = 128; if (dds == null || dds.Length < off + W * H / 2) return false; Func<int, int, int> at = (x, y) => off + (y / 4 * (W / 4) + x / 4) * 8;
            var known = new Dictionary<int, double[][]>(); Func<int, int, double[]> get = (x, y) => { int o = at(x, y); double[][] p; if (!known.TryGetValue(o, out p)) known[o] = p = Open(dds, o); return p[(y & 3) * 4 + (x & 3)]; };
            if (Far(get(1380, 900), Red) > 60 || Far(get(1250, 900), Blue) > 60 || Far(get(1330, 850), White) > 60 || Far(get(1560, 1100), Blue) > 60) return false;
            var paint = new Dictionary<long, double[]>(); Action<int, int, double[]> set = (x, y, c) => paint[(long)y * W + x] = c;
            foreach (var rows in new[] { new[] { 688, 800 }, new[] { 1244, 1324 } })
                for (int y = rows[0]; y < rows[1]; y++)
                {
                    double rim = Line(rimY, rimX, y); bool up = y < 1000;
                    for (int x = 1232; x < 1612; x++)
                    {
                        var sum = new double[3]; int n = 0, flag = 0;
                        for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) { double X = x + (i + 0.5) / 4, Y = y + (j + 0.5) / 4; bool on = X >= rim && (!up || Y >= Line(topX, topY, X)); var c = on ? Colour(X, Y) : Dark; if (on) flag++; n++; for (int k = 0; k < 3; k++) sum[k] += c[k]; }
                        if (flag == 0) continue; set(x, y, sum.Select(v => v / n).ToArray());
                    }
                    for (int x = 1612; x < 1620; x++) if (!up || y >= 718) set(x, y, get(1624, y));
                    // the dark rubber beside the flag looks the same in a whole row
                    int e = (int)Math.Floor(rim); for (int x = e - 1; x >= e - 22; x--) set(x, y, get(1247 - (e - x), 1240)); if (up) for (int x = 1212; x < e - 22; x++) set(x, y, new double[3]);
                    else if (y >= 1248 && y < 1264 || y >= 1270 && y < 1276) for (int x = 1188; x < e - 22; x++) set(x, y, new double[3]);
                    if (up) for (int x = e; x < 1282; x++) if (y < Line(topX, topY, x)) set(x, y, Dark);
                }
            for (int y = 1358; y < 1364; y++) for (int x = 1356; x < 1490; x++) set(x, y, get(x, 1367));
            // back into the picture, block by block, then the smaller copies
            bool whole = false; int w = W, h = H, start = off; while (true)
            {
                foreach (var g in paint.GroupBy(q => { int x = (int)(q.Key % w), y = (int)(q.Key / w); return y / 4 * (w / 4) + x / 4; }))
                { int o = start + g.Key * 8; var p = Open(dds, o); foreach (var q in g) { int x = (int)(q.Key % w), y = (int)(q.Key / w); p[(y & 3) * 4 + (x & 3)] = q.Value; } Close(dds, o, p); }
                if (!whole) { whole = true; known.Clear(); for (int y = 680; y < 1372; y++) for (int x = 1184; x < 1640; x++) set(x, y, get(x, y)); }
                int next = start + w / 4 * (h / 4) * 8; if (w <= 64 || h <= 64 || next + w / 8 * (h / 8) * 8 > dds.Length) break; var small = new Dictionary<long, double[]>(); int W0 = w, S0 = start; var open = new Dictionary<int, double[][]>();
                foreach (long q in paint.Keys.Select(q => q / W0 / 2 * (W0 / 2) + q % W0 / 2).Distinct().ToList())
                { var sum = new double[3]; for (int i = 0; i < 4; i++) { int x = (int)(q % (W0 / 2)) * 2 + (i & 1), y = (int)(q / (W0 / 2)) * 2 + (i >> 1), o = S0 + (y / 4 * (W0 / 4) + x / 4) * 8; double[] c; if (!paint.TryGetValue((long)y * W0 + x, out c)) { double[][] p; if (!open.TryGetValue(o, out p)) open[o] = p = Open(dds, o); c = p[(y & 3) * 4 + (x & 3)]; } for (int k = 0; k < 3; k++) sum[k] += c[k] / 4; } small[q] = sum; }
                paint = small; start = next; w /= 2; h /= 2;
            }
            return true;
        }

        static double Far(double[] a, double[] b) { return Math.Abs(a[0] - b[0]) + Math.Abs(a[1] - b[1]) + Math.Abs(a[2] - b[2]); }
        static double[] Of(int c) { return new[] { (c >> 11) * 255.0 / 31, (c >> 5 & 63) * 255.0 / 63, (c & 31) * 255.0 / 31 }; }
        static int To(double[] c) { return (int)(c[0] * 31 / 255 + 0.5) << 11 | (int)(c[1] * 63 / 255 + 0.5) << 5 | (int)(c[2] * 31 / 255 + 0.5); }
        static double[][] Table(int a, int b) { var p = Of(a); var q = Of(b); Func<double, double[]> mix = t => new[] { p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t, p[2] + (q[2] - p[2]) * t }; return a > b ? new[] { p, q, mix(1 / 3.0), mix(2 / 3.0) } : new[] { p, q, mix(0.5), new double[3] }; }
        static double[][] Open(byte[] d, int o) { var t = Table(d[o] | d[o + 1] << 8, d[o + 2] | d[o + 3] << 8); uint bits = BitConverter.ToUInt32(d, o + 4); return Enumerable.Range(0, 16).Select(i => t[bits >> 2 * i & 3]).ToArray(); }
        static void Close(byte[] d, int o, double[][] px)
        {
            // every pair of colours in the block is tried as its two main colours, the best one is kept
            var all = px.Select(To).Distinct().ToList(); double top = 1e18; int A = all[0], B = all[0]; uint bits = 0;
            for (int i = 0; i < all.Count; i++) for (int j = i; j < all.Count; j++)
                {
                    int a = Math.Max(all[i], all[j]), b = Math.Min(all[i], all[j]); var t = Table(a, b); double sum = 0; uint z = 0; for (int k = 0; k < 16; k++) { double low = 1e18; int best = 0; for (int c = 0; c < (a > b ? 4 : 1); c++) { double u = t[c][0] - px[k][0], v = t[c][1] - px[k][1], w = t[c][2] - px[k][2], e = u * u + v * v + w * w; if (e < low) { low = e; best = c; } } sum += low; z |= (uint)best << 2 * k; }
                    if (sum < top) { top = sum; A = a; B = b; bits = z; }
                }
            d[o] = (byte)A; d[o + 1] = (byte)(A >> 8); d[o + 2] = (byte)B; d[o + 3] = (byte)(B >> 8); Buffer.BlockCopy(BitConverter.GetBytes(bits), 0, d, o + 4, 4);
        }
    }
}
