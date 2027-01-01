// Civic: the left wiper of the Honda Civic WTCC is lost for the most part in both files of both cars. What is left are the ends of the blade
// (car) and the corners of the arm (cockpit). The blade is made like the right one, which is whole, and set to those ends.
using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        static readonly double[] civicEnds = { 0.0053, 0.8434, 0.0251, 0.0032, 0.8398, 0.0245, 0.0092, 0.8435, 0.0253, 0.0071, 0.8387, 0.0151, 0.0027, 0.8398, 0.0224, 0.0046, 0.8434, 0.0220, 0.0261, 0.1524, -0.0044, 0.0219, 0.1473, 0.0020, 0.0198, 0.1508, 0.0025 };
        // rings of the arm, four corners each, from the axle to the clip
        static readonly double[][] civicArm =
        {
            new[] { -0.0078, -0.0124, -0.0223, -0.0068, -0.0128, -0.0027, 0.0066, -0.0127, -0.0033, 0.0056, -0.0123, -0.0229 },
            new[] { -0.0169, -0.0040, -0.0216, -0.0158, -0.0045, 0.0001, 0.0142, -0.0043, -0.0013, 0.0131, -0.0039, -0.0229 },
            new[] { -0.0061, 0.0728, -0.0097, -0.0050, 0.0724, 0.0129, 0.0250, 0.0727, 0.0115, 0.0239, 0.0732, -0.0111 },
            new[] { -0.0037, 0.0737, -0.0096, -0.0026, 0.0733, 0.0113, 0.0221, 0.0735, 0.0102, 0.0211, 0.0740, -0.0107 },
            new[] { -0.0145, 0.2193, 0.0192, -0.0130, 0.2188, 0.0323, 0.0080, 0.2162, 0.0314, 0.0085, 0.2163, 0.0169 },
            new[] { 0.0085, 0.4091, 0.0347, 0.0089, 0.4091, 0.0390, 0.0155, 0.4075, 0.0383, 0.0152, 0.4076, 0.0342 },
            new[] { 0.0092, 0.4089, 0.0346, 0.0094, 0.4090, 0.0384, 0.0148, 0.4078, 0.0379, 0.0146, 0.4078, 0.0343 },
            new[] { 0.0107, 0.4168, 0.0351, 0.0109, 0.4168, 0.0389, 0.0163, 0.4152, 0.0383, 0.0161, 0.4152, 0.0347 },
            new[] { 0.0231, 0.4422, 0.0337, 0.0233, 0.4422, 0.0375, 0.0277, 0.4403, 0.0368, 0.0275, 0.4403, 0.0332 },
            new[] { 0.0222, 0.4866, 0.0341, 0.0224, 0.4866, 0.0379, 0.0266, 0.4867, 0.0367, 0.0264, 0.4867, 0.0331 },
        };
        static readonly double[][] civicClip =
        {
            new[] { 0.0197, 0.4443, 0.0281, 0.0201, 0.4444, 0.0354, 0.0300, 0.4445, 0.0317, 0.0285, 0.4445, 0.0254 },
            new[] { 0.0177, 0.5187, 0.0296, 0.0187, 0.5187, 0.0373, 0.0286, 0.5188, 0.0336, 0.0271, 0.5188, 0.0273 },
        };

        void CivicWiper()
        {
            string low = System.IO.Path.GetFullPath(Path).ToLowerInvariant(); if (!low.Contains("\\honda_civic_wtcc\\") && !low.Contains("\\honda_civic_wtcc_2015\\")) return; var m = Meshes.FirstOrDefault(z => z != null && (Bare(z) == "wiperlshape" || Bare(z) == "shadowwiperlshape") && z.Gaps > 0); var o = Meshes.FirstOrDefault(z => z != null && (Bare(z) == "wiperrshape" || Bare(z) == "shadowwiperrshape") && z.Intact && z.VertexCount == 255 && z.IndexCount == 504); if (m == null || o == null || o.PosAt < 0) return;
            var his = Plain(this, o); var spots = new Knit.V3[his.P.Length]; for (int i = 0; i < 9; i++) spots[i] = new Knit.V3(civicEnds[3 * i], civicEnds[3 * i + 1], civicEnds[3 * i + 2]); var A = Affine(his, spots, his.D, Enumerable.Range(0, 9).ToList(), 0); if (A == null) return; double far = Enumerable.Range(0, 9).Max(i => (Moved(A, his.P[i]) - spots[i]).Len); if (Cover.Log != null) Cover.Log("civic wiper: the ends fit to " + (1000 * far).ToString("0.0") + " mm, stretch " + string.Join(" ", A.Select(z => z.ToString("0.00")))); if (far > 0.004) return;
            var P = new List<Knit.V3>(); var like = new List<int>(); foreach (var t in AllOf(this, o)) { if (!t.All(v => v < 134 || v == 202 || v == 203)) continue; foreach (int v in t) { P.Add(Moved(A, his.P[v])); like.Add(v); } }
            Func<double[], int, Knit.V3> at = (r, k) => new Knit.V3(r[3 * (k & 3)], r[3 * (k & 3) + 1], r[3 * (k & 3) + 2]); Action<Knit.V3, Knit.V3, Knit.V3, Knit.V3> quad = (a, b, c, d) => { foreach (var p in new[] { a, b, c, a, c, d }) { int best = 150; double top = 1e9; for (int v = 150; v < 255; v++) { if (v == 202 || v == 203) continue; double z = Math.Abs(his.P[v].Y - p.Y * 1.6); if (z < top) { top = z; best = v; } } P.Add(p); like.Add(best); } };
            foreach (var body in new[] { civicArm, civicClip }) { for (int r = 0; r + 1 < body.Length; r++) for (int k = 0; k < 4; k++) quad(at(body[r], k), at(body[r + 1], k), at(body[r + 1], k + 1), at(body[r], k + 1)); quad(at(body[0], 0), at(body[0], 1), at(body[0], 2), at(body[0], 3)); var e = body[body.Length - 1]; quad(at(e, 3), at(e, 2), at(e, 1), at(e, 0)); }
            // the way the triangles of the right one are wound against their directions
            double way = o.NormalAt >= 0 ? Cover.Winding(his) : 1, det = A[0] * (A[5] * A[10] - A[6] * A[9]) - A[1] * (A[4] * A[10] - A[6] * A[8]) + A[2] * (A[4] * A[9] - A[5] * A[8]); int n = P.Count, st = o.Stride, blade = P.Count - 6 * 4 * (civicArm.Length - 1 + civicClip.Length - 1) - 24; long vb = (long)n * st; var buf = new NativeBuffer(vb + 4L * n); byte* V = VertexData(o); uint* ix = (uint*)(buf.Ptr + vb);
            for (int i = 0; i < n; i++) { byte* to = buf.Ptr + (long)i * st; NativeBuffer.Copy(V + (long)like[i] * st, to, st); float* f = (float*)(to + o.PosAt); f[0] = (float)P[i].X; f[1] = (float)P[i].Y; f[2] = (float)P[i].Z; }
            for (int t = 0; t < n; t += 3)
            {
                var face = Face(new[] { P[t], P[t + 1], P[t + 2] }); bool turn = t < blade && det < 0; double sign = t < blade ? way * (det < 0 ? -1 : 1) : 1; if (t >= blade) { var mid = new Knit.V3(0, 0, 0); foreach (int q in Enumerable.Range((t - blade) / 6 * 6 + blade, 6)) mid = mid + P[q]; mid = mid.By(1 / 6.0); double y = mid.Y; var rings = t < blade + 24 * (civicArm.Length - 1) + 12 ? civicArm : civicClip; var axis = new Knit.V3(0, 0, 0); double sum = 0; foreach (var r in rings) for (int k = 0; k < 4; k++) { double w = 1 / (0.0004 + (r[1] - y) * (r[1] - y)); axis = axis + at(r, k).By(w); sum += w; } axis = axis.By(1 / sum); var outward = mid - axis; double dot = face.X * outward.X + face.Y * outward.Y + face.Z * outward.Z; sign = dot >= 0 ? 1 : -1; turn = sign * way < 0; }
                var normal = face.By(sign); for (int k = 0; k < 3; k++) { ix[t + k] = (uint)(t + (turn && k > 0 ? 3 - k : k)); if (o.NormalAt >= 0) { float* f = (float*)(buf.Ptr + (long)(t + k) * st + o.NormalAt); f[0] = (float)normal.X; f[1] = (float)normal.Y; f[2] = (float)normal.Z; } }
            }
            double x0 = P.Min(p => p.X), x1 = P.Max(p => p.X), y0 = P.Min(p => p.Y), y1 = P.Max(p => p.Y), z0 = P.Min(p => p.Z), z1 = P.Max(p => p.Z); if (m.Own != null) m.Own.Dispose(); m.Own = buf; m.Stride = st; m.PosAt = o.PosAt; m.NormalAt = o.NormalAt; m.UvAt = o.UvAt; m.Uv2At = o.Uv2At; m.UvHalf = o.UvHalf; m.Units = o.Units; m.Floats = o.Floats; m.Decl = o.Decl; m.BoneAt = -1; m.VertexCount = m.IndexCount = n; m.LostSet = null; m.Shaky = null; m.Rebuilt = null; m.Harm = null; m.Intact = true; m.Problem = null; m.Whole = m.Exact = true; m.Guessed = m.LostTriangles = 0; m.Stored = n / 3; m.Sphere = new[] { (float)(x0 + x1) / 2, (float)(y0 + y1) / 2, (float)(z0 + z1) / 2, (float)Gap(x1 - x0, y1 - y0, z1 - z0) / 2 }; extra.Remove(m); copied.Add(m);
            m.Note = "most of it is lost in the game file; the blade is made like the right one, the arm from its own corners";
        }
    }
}