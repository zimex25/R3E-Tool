// Glasses: the glass of a gauge is a flat round disc. When most of it is lost, its place is still known: the needle turns in its middle and the ring stands around it.
using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        // car file | part | corners of a disc | picture width and height per metre | middle x y z, direction x y z, radius, picture place of the middle ; next disc
        static readonly string[] roundGlass = {
            @"nissan\nissan_300zx\cockpit|dialglass_1shape|24|1.9 2.1|-0.4455 0.7585 -0.1092 0 0.1183 0.9930 0.0403 0.418 0.216",
            @"nissan\nissan_300zx\cockpit|dialglass_2shape|24|2.5 2.8|-0.2612 0.7681 -0.1104 0 0.1183 0.9930 0.0303 0.418 0.216",
            @"nissan\nissan_300zx\cockpit|dialglass_3shape|24|3.05 3.45|-0.1485 0.7782 -0.1108 -0.3900 0.1134 0.9138 0.02535 0.087 0.216;-0.0880 0.7813 -0.0855 -0.3900 0.1134 0.9138 0.02535 0.253 0.216;-0.0275 0.7844 -0.0601 -0.3900 0.1134 0.9138 0.02535 0.418 0.216;0.0330 0.7875 -0.0348 -0.3900 0.1134 0.9138 0.02535 0.584 0.216;0.0935 0.7906 -0.0095 -0.3900 0.1134 0.9138 0.02535 0.748 0.216",
            @"fabcar_935\fabcar_935\cockpit|dialglass_1shape|40|4.0 4.4|-0.2284 0.7184 -0.3912 0 0.3700 0.9290 0.0301 0.518 0.369;-0.4070 0.7184 -0.3912 0 0.3700 0.9290 0.0301 0.518 0.369;-0.3177 0.7407 -0.3977 0 0.3700 0.9290 0.0444 0.210 0.217",
            @"fabcar_935\fabcar_935\cockpit|dialglass_2shape|40|3.6 3.6|-0.0688 0.7403 -0.3999 0 0.3700 0.9290 0.0406 0.814 0.147",
            @"fabcar_935\fabcar_935\cockpit|dialglass_3shape|40|3.3 3.5|0.2570 0.7112 -0.2151 -0.7370 0.3550 0.5770 0.0256 0.909 0.361;0.3044 0.7088 -0.1526 -0.7290 0.3800 0.5680 0.0256 0.731 0.374",
            @"ford\ford_mustang_gr_a\cockpit|dial_glassshape|28|UV|-0.2441 0.7001 -0.4342 0 0.0968 0.9953 0.0224 0 0;-0.3625 0.7450 -0.4400 0 0.0968 0.9953 0.0355 0 0;-0.4454 0.7471 -0.4392 0 0.0968 0.9953 0.0224 0 0;-0.4800 0.7000 -0.4342 0 0.0968 0.9953 0.0224 0 0;-0.2787 0.7471 -0.4392 0 0.0968 0.9953 0.0224 0 0" };

        /// <summary>The strap that holds the net of this car has a gap in the makers' own model. Its two ends are joined.</summary>
        void NetStrap()
        {
            if (!System.IO.Path.GetFullPath(Path).EndsWith("\\porsche_911gt3r2022\\cockpit_template.kluns.public", StringComparison.OrdinalIgnoreCase)) return; var m = Meshes.FirstOrDefault(z => z != null && Bare(z) == "safetynetshape" && z.Intact && z.VertexCount == 1288 && z.IndexCount == 1920 && z.NormalAt >= 0); if (m == null) return;
            byte* V = VertexData(m); int st = m.Stride; float* e = (float*)(V + 892L * st + m.PosAt), g = (float*)(V + 898L * st + m.PosAt); if (Gap(e[0] + 0.097, e[1] - 0.988, e[2] - 0.427) > 0.003 || Gap(g[0] + 0.164, g[1] - 1.054, g[2] - 0.476) > 0.003) return;
            var quads = new[] { new[] { 892, 893, 898, 899 }, new[] { 951, 949, 954, 952 }, new[] { 1053, 1055, 899, 952 }, new[] { 1057, 1056, 898, 954 } }; long vb = (long)m.VertexCount * st; var b = new NativeBuffer(vb + 4L * (m.IndexCount + 24)); NativeBuffer.Copy(V, b.Ptr, vb); NativeBuffer.Copy((byte*)IndexData(m), b.Ptr + vb, 4L * m.IndexCount); uint* o = (uint*)(b.Ptr + vb) + m.IndexCount;
            foreach (var q in quads) foreach (var t in new[] { new[] { q[0], q[1], q[2] }, new[] { q[2], q[1], q[3] } })
            {
                float* A = (float*)(V + (long)t[0] * st + m.PosAt), B = (float*)(V + (long)t[1] * st + m.PosAt), C = (float*)(V + (long)t[2] * st + m.PosAt), n = (float*)(V + (long)q[0] * st + m.NormalAt); double ux = B[0] - A[0], uy = B[1] - A[1], uz = B[2] - A[2], vx = C[0] - A[0], vy = C[1] - A[1], vz = C[2] - A[2];
                bool turn = ((uy * vz - uz * vy) * n[0] + (uz * vx - ux * vz) * n[1] + (ux * vy - uy * vx) * n[2] < 0) != StrapTurned(m, V); *o++ = (uint)t[0]; *o++ = (uint)t[turn ? 2 : 1]; *o++ = (uint)t[turn ? 1 : 2];
            }
            m.Own = b; m.IndexCount += 24;
        }
        /// <summary>Whether the triangles of this part are wound against their directions.</summary>
        bool StrapTurned(Mesh m, byte* V)
        {
            uint* I = IndexData(m); int against = 0, n = m.IndexCount / 3; for (int t = 0; t < n; t++) { float* A = (float*)(V + (long)I[3 * t] * m.Stride + m.PosAt), B = (float*)(V + (long)I[3 * t + 1] * m.Stride + m.PosAt), C = (float*)(V + (long)I[3 * t + 2] * m.Stride + m.PosAt), d = (float*)(V + (long)I[3 * t] * m.Stride + m.NormalAt); double ux = B[0] - A[0], uy = B[1] - A[1], uz = B[2] - A[2], vx = C[0] - A[0], vy = C[1] - A[1], vz = C[2] - A[2]; if ((uy * vz - uz * vy) * d[0] + (uz * vx - ux * vz) * d[1] + (ux * vy - uy * vx) * d[2] < 0) against++; } return 2 * against > n;
        }

        void Glasses()
        {
            string low = System.IO.Path.GetFullPath(Path).ToLowerInvariant(); var num = System.Globalization.CultureInfo.InvariantCulture;
            foreach (string line in roundGlass)
            {
                var q = line.Split('|'); if (!low.EndsWith("\\car_models\\" + q[0] + "_template.kluns.public")) continue;
                foreach (var m in Meshes.Where(z => z != null && Bare(z) == q[1] && z.PosAt >= 0 && z.NormalAt >= 0 && (z.Gaps > 0 || !z.Intact)).Distinct().ToList())
                {
                    int sides = int.Parse(q[2], num), st = m.Stride; var discs = q[4].Split(';').Select(d => d.Split(' ').Select(z => double.Parse(z, num)).ToArray()).ToList(); int N = discs.Count * (sides + 1), T = discs.Count * sides; long vb = (long)N * st;
                    var lost = new HashSet<int>(m.LostSet ?? new int[0]); byte* V = VertexData(m); Func<int, double[]> at = i => { float* f = (float*)(V + (long)i * st + m.PosAt); return new double[] { f[0], f[1], f[2] }; }; var good = !m.Intact || V == null ? new List<int>() : Enumerable.Range(0, m.VertexCount).Where(i => !lost.Contains(i)).ToList();
                    double su = 3, sv = 3; if (q[3] != "UV") { var z = q[3].Split(' '); su = double.Parse(z[0], num); sv = double.Parse(z[1], num); }
                    var own = new NativeBuffer(vb + 12L * T); for (long i = 0; i < vb; i++) own.Ptr[i] = 0; uint* o = (uint*)(own.Ptr + vb); double x0 = 1e9, y0 = 1e9, z0 = 1e9, x1 = -1e9, y1 = -1e9, z1 = -1e9;
                    for (int d = 0; d < discs.Count; d++)
                    {
                        var c = discs[d]; double nx = c[3], ny = c[4], nz = c[5], r = c[6], l = Math.Sqrt(nx * nx + nz * nz), hx = nz / l, hz = -nx / l, ux = ny * hz, uy = nz * hx - nx * hz, uz = -ny * hx;
                        // the picture lies on the glass as the points that are left say
                        int like = good.Count == 0 ? -1 : good.OrderBy(i => { var p = at(i); return Gap(p[0] - c[0], p[1] - c[1], p[2] - c[2]); }).First(); double u0 = c[7], w0 = c[8]; if (q[3] == "UV" && like >= 0 && m.UvAt >= 0) { float u, w; m.Uv(V + (long)like * st, out u, out w); var p = at(like); if (Gap(p[0] - c[0], p[1] - c[1], p[2] - c[2]) < 1.2 * r) { double h = (p[0] - c[0]) * hx + (p[2] - c[2]) * hz, v = (p[0] - c[0]) * ux + (p[1] - c[1]) * uy + (p[2] - c[2]) * uz; u0 = u - su * h; w0 = w + sv * v; } }
                        for (int k = 0; k <= sides; k++)
                        {
                            double a = 2 * Math.PI * k / sides, h = k == sides ? 0 : r * Math.Cos(a), v = k == sides ? 0 : r * Math.Sin(a); byte* to = own.Ptr + (long)(d * (sides + 1) + k) * st; if (like >= 0) NativeBuffer.Copy(V + (long)like * st, to, st); float* f = (float*)(to + m.PosAt); double X = c[0] + h * hx + v * ux, Y = c[1] + v * uy, Z = c[2] + h * hz + v * uz; f[0] = (float)X; f[1] = (float)Y; f[2] = (float)Z; f = (float*)(to + m.NormalAt); f[0] = (float)nx; f[1] = (float)ny; f[2] = (float)nz;
                            if (m.UvAt >= 0) { double u = u0 + su * h, w = w0 - sv * v; if (m.UvHalf) { ushort* e = (ushort*)(to + m.UvAt); e[0] = ToHalf((float)u); e[1] = ToHalf((float)(1 - w)); } else { f = (float*)(to + m.UvAt); f[0] = (float)u; f[1] = (float)(1 - w); } }
                            x0 = Math.Min(x0, X); y0 = Math.Min(y0, Y); z0 = Math.Min(z0, Z); x1 = Math.Max(x1, X); y1 = Math.Max(y1, Y); z1 = Math.Max(z1, Z); if (k < sides) { *o++ = (uint)(d * (sides + 1) + k); *o++ = (uint)(d * (sides + 1) + (k + 1) % sides); *o++ = (uint)(d * (sides + 1) + sides); }
                        }
                    }
                    if (m.Own != null) m.Own.Dispose(); m.Own = own; m.VertexCount = N; m.IndexCount = 3 * T; m.Harm = null; m.Rebuilt = null; m.LostSet = null; m.Shaky = null; m.Exact = true; m.Intact = true; m.Problem = null; m.Gaps = Math.Max(1, m.Gaps); m.Guessed = m.LostTriangles = 0; m.Stored = T; m.Sphere = new[] { (float)(x0 + x1) / 2, (float)(y0 + y1) / 2, (float)(z0 + z1) / 2, (float)Gap(x1 - x0, y1 - y0, z1 - z0) / 2 }; m.Note = "damaged in the game file; round gauge glass made again at the middle of its needle";
                }
            }
        }
    }
}
