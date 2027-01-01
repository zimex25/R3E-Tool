// Small software renderer for the model preview.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;

namespace R3E
{
    public unsafe sealed class Scene
    {
        sealed class Tex { public byte[][] Px; public int[] W, H; public bool Alpha, Blend, Pane; }
        readonly Archive a; readonly Model m; readonly Tex[] tex;
        readonly float[][] world;
        public float[] Center = new float[3]; public float Radius = 1; public long Triangles;
        /// <summary>Part number + 1 for every pixel of the last finished picture (0 = background).</summary>
        public int[] PartAt = new int[0];
        double[] lastEye, lastFw, lastRt, lastUp; double lastFocal; int lastW, lastH; float[] lastZ;

        /// <summary>Moves the camera target sideways and up by a fraction of the viewing distance.</summary>
        public void Pan(float dx, float dy, float yaw, float pitch, float zoom)
        {
            double cy = Math.Cos(yaw), sy = Math.Sin(yaw), cp = Math.Cos(pitch), sp = Math.Sin(pitch), dist = Radius * 2.4 / zoom;
            double[] rt = { -cy, 0, sy }, up = { sy * sp, cp, cy * sp };
            for (int k = 0; k < 3; k++) Center[k] += (float)((rt[k] * dx + up[k] * dy) * dist);
        }

        /// <summary>Makes the surface under a pixel of the last picture the new camera target.</summary>
        public bool Focus(int x, int y)
        {
            if (lastZ == null || x < 0 || y < 0 || x >= lastW || y >= lastH) return false;
            double z = lastZ[y * lastW + x]; if (z > 1e30) return false;
            double a1 = (x + 0.5 - lastW * 0.5) / lastFocal * z, b1 = (lastH * 0.5 - y - 0.5) / lastFocal * z;
            for (int k = 0; k < 3; k++) Center[k] = (float)(lastEye[k] + lastFw[k] * z + lastRt[k] * a1 + lastUp[k] * b1);
            return true;
        }

        public Scene(Archive archive, Model model) : this(archive, model, false) { }

        /// <summary>Damaged textures that still have to be rebuilt, the ones on the largest surfaces first.</summary>
        public readonly List<Texture> Waiting = new List<Texture>();
        readonly Dictionary<Texture, List<int>> users = new Dictionary<Texture, List<int>>(); readonly int limit;

        /// <summary>later: damaged textures are only listed in Waiting; Sketch and Sharpen fill them in.</summary>
        public Scene(Archive archive, Model model, bool later)
        {
            a = archive; m = model; tex = new Tex[m.Materials.Count]; limit = a.Textures.Count < 80 ? 2048 : 512;      // tracks have hundreds of images, cars a few
            var size = new Dictionary<Texture, double>();
            foreach (var p in m.Parts)
            {
                Material mat = a.FindMaterial(m.Materials[p.Material]); var t = mat == null ? null : a.FindTexture(mat.ColorMap);
                if ((t == null || !t.Intact) && mat != null && mat.ColorMap != null)
                {   // without a livery the windows use the picture of the car itself
                    var k = System.Text.RegularExpressions.Regex.Match(mat.ColorMap, @"_\d+__\d+_(.+)$"); if (k.Success) t = a.FindTexture(k.Groups[1].Value);
                }
                if ((t == null || !t.Intact) && mat != null && mat.Blend && !mat.Glow && tex[p.Material] == null) tex[p.Material] = new Tex { Px = new[] { new byte[] { 70, 66, 60, 110 } }, W = new[] { 1 }, H = new[] { 1 }, Blend = true, Pane = true };      /* plain tinted glass */
                if (t == null || !t.Intact) continue; List<int> l; if (!users.TryGetValue(t, out l)) { users[t] = l = new List<int>(); size[t] = 0; }
                if (!l.Contains(p.Material)) l.Add(p.Material); var me = m.Meshes[p.Shape]; if (me != null && me.Sphere != null) size[t] += (double)me.Sphere[3] * me.Sphere[3] * Math.Sqrt(me.IndexCount);
            }
            foreach (var t in users.Keys.OrderByDescending(x => size[x]).ToList()) if (later && t.Cut && !a.Ready(t)) Waiting.Add(t); else Sharpen(t);
            world = m.Parts.Select(p => m.World(p.Node)).ToArray();
            // frame the bulk of the model: far-away sky or backdrop parts must not shrink everything else
            var c = new List<float[]>();
            for (int i = 0; i < m.Parts.Count; i++)
            {
                var me = m.Meshes[m.Parts[i].Shape]; if (me == null || !me.Intact) continue;
                float[] w = world[i], s = me.Sphere;
                c.Add(new[] { w[0] * s[0] + w[1] * s[1] + w[2] * s[2] + w[3], w[4] * s[0] + w[5] * s[1] + w[6] * s[2] + w[7], w[8] * s[0] + w[9] * s[1] + w[10] * s[2] + w[11], s[3] });
                Triangles += me.IndexCount / 3;
            }
            if (c.Count == 0) return;
            for (int k = 0; k < 3; k++) { var v = c.Select(q => q[k]).OrderBy(q => q).ToList(); Center[k] = v[v.Count / 2]; }
            var d = c.Select(q => (float)Math.Sqrt(Math.Pow(q[0] - Center[0], 2) + Math.Pow(q[1] - Center[1], 2) + Math.Pow(q[2] - Center[2], 2)) + q[3]).OrderBy(q => q).ToList();
            Radius = Math.Max(0.01f, d[(int)((d.Count - 1) * 0.9)]);
        }

        void Use(Texture t, Func<int, Shot> level, int levels)
        {
            var sets = new Tex[2];      // light that is added needs its own opacity
            foreach (int k in users[t])
            {
                var mat = a.FindMaterial(m.Materials[k]); int g = mat.Glow ? 1 : 0; var x = sets[g];
                if (x == null) { sets[g] = x = new Tex { Px = new byte[levels][], W = new int[levels], H = new int[levels] }; for (int q = 0; q < levels; q++) { var s = level(q); x.Px[q] = g == 1 ? (byte[])s.Px.Clone() : s.Px; x.W[q] = s.W; x.H[q] = s.H; if (g == 1) Pictures.Glow(x.Px[q], s.W, s.H); } }
                tex[k] = new Tex { Px = x.Px, W = x.W, H = x.H, Alpha = mat.AlphaTest, Blend = mat.Blend || mat.Glow, Pane = mat.Blend && !mat.Glow };
            }
        }

        /// <summary>Shows a damaged texture in a small version, which takes a moment instead of up to a minute.</summary>
        public bool Sketch(Texture t) { int edge = Math.Max(t.Info.Width, t.Info.Height) >= 4096 ? 2048 : Math.Max(t.Info.Width, t.Info.Height) >= 2048 ? 1024 : 512; var l = a.Sketch(t, edge); if (l == null && edge > 512) l = a.Sketch(t, 512); if (l == null) return false; Use(t, q => l[q], l.Count); return true; }

        public bool Quick(Texture t) { return a.Quick(t); }
        /// <summary>Shows a texture as good as it gets.</summary>
        public void Sharpen(Texture t)
        {
            if (t.Cut) try { a.Rebuilt(t); } catch (InvalidOperationException) { return; } if (!t.Info.CanDecode) return;
            int mip = 0; while (mip + 1 < t.Info.Mips && Math.Max(t.Info.Width, t.Info.Height) >> mip > (limit == 2048 && t.FileName.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0 && t.FileName.EndsWith("col", StringComparison.OrdinalIgnoreCase) ? 4096 : limit)) mip++; var got = new Dictionary<int, Shot>();
            Use(t, q => { Shot s; if (!got.TryGetValue(q, out s)) { got[q] = s = new Shot(); s.Px = a.Pixels(t, mip + q, out s.W, out s.H); } return s; }, t.Info.Mips - mip); if (t.Cut) a.Forget(t);
        }

        /// <summary>Renders in game space; right-handed, Y up.</summary>
        public Bitmap Render(int w, int h, float yaw, float pitch, float zoom, float panX, float panY, Func<bool> stop)
        {
            var px = new byte[w * h * 4]; var zb = new float[w * h]; var ids = new int[w * h]; rear = new bool[w * h];
            for (int i = 0; i < zb.Length; i++) { zb[i] = float.MaxValue; px[i * 4] = 46; px[i * 4 + 1] = 40; px[i * 4 + 2] = 36; px[i * 4 + 3] = 255; }
            double cy = Math.Cos(yaw), sy = Math.Sin(yaw), cp = Math.Cos(pitch), sp = Math.Sin(pitch);
            double[] fw = { sy * cp, -sp, cy * cp }, rt = { -cy, 0, sy }, up = { sy * sp, cp, cy * sp };
            double dist = Radius * 2.4 / zoom, focal = Math.Min(w, h) * 1.1, near = dist * 0.002;
            var eye = new double[3];
            for (int k = 0; k < 3; k++) eye[k] = Center[k] + rt[k] * panX * dist + up[k] * panY * dist - fw[k] * dist;
            // parts are collected until there is enough work for several threads, then drawn in horizontal strips
            var batch = new List<int>(); int held = 0;
            for (int turn = 0; turn < 2; turn++)
            {
                for (int pi = 0; pi < m.Parts.Count; pi++)
                {
                    var mt = tex[m.Parts[pi].Material]; if ((mt != null && mt.Blend) != (turn == 1)) continue;     // see-through surfaces last
                    var me = m.Meshes[m.Parts[pi].Shape]; if (me == null || !me.Intact) continue; batch.Add(pi); held += me.VertexCount;
                    if (held > 120000) { if (stop != null && stop()) return null; Draw(batch, held, px, zb, ids, w, h, eye, fw, rt, up, focal, (float)near); batch.Clear(); held = 0; }
                }
                if (stop != null && stop()) return null; Draw(batch, held, px, zb, ids, w, h, eye, fw, rt, up, focal, (float)near); batch.Clear(); held = 0;
            }
            PartAt = ids; lastEye = eye; lastFw = fw; lastRt = rt; lastUp = up; lastFocal = focal; lastW = w; lastH = h; lastZ = zb;
            return DdsInfo.ToBitmap(px, w, h, true);
        }

        float[] sx = new float[0], syy, sz, lit; bool[] away, rear; static readonly ParallelOptions Threads = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(8, Environment.ProcessorCount / 2)) };
        sealed class Job { public bool Inward; public int Part, From; public Mesh Me; public Tex Tx; public float Top, Bottom, Hand; }

        void Draw(List<int> parts, int verts, byte[] px, float[] zb, int[] ids, int w, int h, double[] eye, double[] fw, double[] rt, double[] up, double focal, float near)
        {
            if (parts.Count == 0) return; if (sx.Length < verts) { sx = new float[verts]; syy = new float[verts]; sz = new float[verts]; lit = new float[verts]; away = new bool[verts]; }
            twoLayers = m.Parts.Any(p => { var g = m.Meshes[p.Shape]; return g != null && g.Intact && (g.Name ?? "").IndexOf("glass_outside", StringComparison.OrdinalIgnoreCase) >= 0; }); var jobs = new List<Job>(); int at = 0; foreach (int pi in parts) { var me = m.Meshes[m.Parts[pi].Shape]; jobs.Add(new Job { Inward = Inward(me), Part = pi, From = at, Me = me, Tx = me.UvAt >= 0 ? tex[m.Parts[pi].Material] : null }); at += me.VertexCount; }
            Parallel.ForEach(jobs, Threads, j => Place(j, w, h, eye, fw, rt, up, focal, near));
            int strips = Math.Max(1, Math.Min(h / 8, Threads.MaxDegreeOfParallelism * 3));
            Parallel.For(0, strips, Threads, s =>
            {
                int y0 = (int)((long)h * s / strips), y1 = (int)((long)h * (s + 1) / strips) - 1;
                foreach (var j in jobs)
                {
                    if (j.Bottom < y0 || j.Top > y1 + 1) continue; byte* vb = a.VertexData(j.Me); uint* ix = a.IndexData(j.Me); int f = j.From;
                    for (int i = 0; i + 2 < j.Me.IndexCount; i += 3) Tri(px, zb, ids, j.Part + 1, w, y0, y1, (int)ix[i], (int)ix[i + 1], (int)ix[i + 2], f, near, j.Hand, j.Tx, vb, j.Me, j.Inward);
                }
            });
        }

        bool twoLayers; readonly Dictionary<Mesh, bool> inwards = new Dictionary<Mesh, bool>();
        /// <summary>The inner layer of a window: its triangles look into the car and its directions out of it. Hidden by both, it would vanish in a zigzag line; it is drawn whole.</summary>
        bool Inward(Mesh me)
        {
            bool r; if (inwards.TryGetValue(me, out r)) return r; int with = 0, against = 0; if (me.NormalAt >= 0 && me.VertexCount < 200000)
            {
                byte* vb = a.VertexData(me); uint* ix = a.IndexData(me); for (int i = 0; i + 2 < me.IndexCount; i += 3)
                {
                    if (ix[i] >= me.VertexCount || ix[i + 1] >= me.VertexCount || ix[i + 2] >= me.VertexCount) continue; float* A = (float*)(vb + (long)ix[i] * me.Stride + me.PosAt), B = (float*)(vb + (long)ix[i + 1] * me.Stride + me.PosAt), C = (float*)(vb + (long)ix[i + 2] * me.Stride + me.PosAt), n = (float*)(vb + (long)ix[i] * me.Stride + me.NormalAt);
                    double ux = B[0] - A[0], uy = B[1] - A[1], uz = B[2] - A[2], wx = C[0] - A[0], wy = C[1] - A[1], wz = C[2] - A[2], d = (uy * wz - uz * wy) * n[0] + (uz * wx - ux * wz) * n[1] + (ux * wy - uy * wx) * n[2]; if (d > 0) with++; else if (d < 0) against++;
                }
            }
            inwards[me] = r = against > with; return r;
        }

        void Place(Job j, int w, int h, double[] eye, double[] fw, double[] rt, double[] up, double focal, float near)
        {
            var me = j.Me; float[] t = world[j.Part]; byte* vb = a.VertexData(me); float top = float.MaxValue, bottom = float.MinValue; j.Hand = t[0] * (t[5] * t[10] - t[6] * t[9]) - t[1] * (t[4] * t[10] - t[6] * t[8]) + t[2] * (t[4] * t[9] - t[5] * t[8]) < 0 ? -1 : 1;
            for (int i = 0, o = j.From; i < me.VertexCount; i++, o++)
            {
                float* f = (float*)(vb + (long)i * me.Stride + me.PosAt);
                double x = t[0] * f[0] + t[1] * f[1] + t[2] * f[2] + t[3] - eye[0], y = t[4] * f[0] + t[5] * f[1] + t[6] * f[2] + t[7] - eye[1], z = t[8] * f[0] + t[9] * f[1] + t[10] * f[2] + t[11] - eye[2];
                double d = x * fw[0] + y * fw[1] + z * fw[2];
                sz[o] = (float)d;
                if (d > near) { sx[o] = (float)(w * 0.5 + (x * rt[0] + y * rt[1] + z * rt[2]) * focal / d); float v = syy[o] = (float)(h * 0.5 - (x * up[0] + y * up[1] + z * up[2]) * focal / d); if (v < top) top = v; if (v > bottom) bottom = v; }
                if (me.NormalAt >= 0)
                {
                    float* n = (float*)(vb + (long)i * me.Stride + me.NormalAt);
                    double nx = t[0] * n[0] + t[1] * n[1] + t[2] * n[2], ny = t[4] * n[0] + t[5] * n[1] + t[6] * n[2], nz = t[8] * n[0] + t[9] * n[1] + t[10] * n[2];
                    double l = Math.Sqrt(nx * nx + ny * ny + nz * nz); lit[o] = l > 0 ? (float)(0.75 + 0.6 * Math.Abs((nx * 0.35 + ny * 0.8 - nz * 0.45) / l)) : 0.8f; away[o] = nx * x + ny * y + nz * z > 0;
                }
                else { lit[o] = 1.15f; away[o] = false; }
            }
            j.Top = top; j.Bottom = bottom;
        }

        /// <summary>Draws the rows r0..r1 of one triangle.</summary>
        void Tri(byte[] px, float[] zb, int[] ids, int id, int w, int r0, int r1, int va, int vb1, int vc, int from, float near, float hand, Tex t, byte* vb, Mesh me, bool inward)
        {
            int a = va + from, b = vb1 + from, c = vc + from; float y0 = syy[a], y1 = syy[b], y2 = syy[c];
            if (sz[a] <= near || sz[b] <= near || sz[c] <= near) return;
            float mny = Math.Min(y0, Math.Min(y1, y2)), mxy = Math.Max(y0, Math.Max(y1, y2)); if (!(mxy >= r0 && mny < r1 + 1)) return;
            float x0 = sx[a], x1 = sx[b], x2 = sx[c], mnx = Math.Min(x0, Math.Min(x1, x2)), mxx = Math.Max(x0, Math.Max(x1, x2)); if (!(mxx >= 0 && mnx < w)) return;
            float area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
            if (!(Math.Abs(area) > 1e-6f)) return;
            int ax = Math.Max(0, (int)mnx), bx = Math.Min(w - 1, (int)mxx + 1), ay = Math.Max(r0, (int)mny), by = Math.Min(r1, (int)mxy + 1);
            float bias = t != null && t.Blend ? 1.004f : 1f;      /* glass lying on a painted strip is seen over it, as in the game */
            // the game draws only the side of a surface that looks at the viewer; here the other side shows where nothing else is seen
            bool back = me.NormalAt >= 0 && (t == null || !t.Alpha && !t.Blend) && area * hand > 0 && (away[a] ? 1 : 0) + (away[b] ? 1 : 0) + (away[c] ? 1 : 0) >= 2;
            if (inward && twoLayers && t != null && t.Pane && area * hand > 0) return;   // the outer layer is a part of its own; the inner one is for the driver
            // glass from behind is not there at all: the writing on the inner layer would shine through the outer one upside down
            if (t != null && t.Pane && !inward && me.NormalAt >= 0 && area * hand > 0 && (away[a] ? 1 : 0) + (away[b] ? 1 : 0) + (away[c] ? 1 : 0) >= 2) return;
            float ia = 1 / area, z0 = 1 / sz[a], z1 = 1 / sz[b], z2 = 1 / sz[c], la = lit[a], lb = lit[b], lc = lit[c];
            float u0 = 0, v0 = 0, u1 = 0, v1 = 0, u2 = 0, v2 = 0; byte[] tpx = null; int tw = 0, th = 0; bool ready = false, soft = false;
            float d1 = (y2 - y0) * ia, e1 = (x2 - x0) * ia, d2 = -(y1 - y0) * ia, e2 = (x1 - x0) * ia;
            for (int y = ay; y <= by; y++)
            {
                // where this row lies inside the triangle
                float qy = y + 0.5f - y0, f1 = -e1 * qy, f2 = e2 * qy, lo = ax, hi = bx; Span(d1, f1, x0, ref lo, ref hi); Span(d2, f2, x0, ref lo, ref hi); Span(-d1 - d2, 1 - f1 - f2, x0, ref lo, ref hi);
                if (!(lo <= hi)) continue; int from1 = Math.Max(ax, (int)lo - 1), to = Math.Min(bx, (int)hi + 1);
                for (int x = from1; x <= to; x++)
                {
                    float qx = x + 0.5f - x0, w1 = d1 * qx + f1, w2 = d2 * qx + f2, w0 = 1 - w1 - w2;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    float iz = w0 * z0 + w1 * z1 + w2 * z2, z = 1 / iz; int o = y * w + x;
                    if (back ? !rear[o] && zb[o] < float.MaxValue || z >= zb[o] : z >= zb[o] * bias && !(rear[o] && !(t != null && t.Blend))) continue;
                    float l = w0 * la + w1 * lb + w2 * lc; int r = 165, g = 165, bl = 165;
                    if (t != null)
                    {
                        if (!ready)
                        {
                            ready = true; me.Uv(vb + (long)va * me.Stride, out u0, out v0); me.Uv(vb + (long)vb1 * me.Stride, out u1, out v1); me.Uv(vb + (long)vc * me.Stride, out u2, out v2);
                            // smaller copy of the texture for distant surfaces, otherwise they shimmer
                            double much = Math.Abs((double)(u1 - u0) * (v2 - v0) - (double)(u2 - u0) * (v1 - v0)) * t.W[0] * t.H[0] / Math.Abs(area); int lv = much > 1 ? (int)Math.Min(t.Px.Length - 1, 0.5 + 0.5 * Math.Log(much, 2)) : 0;
                            soft = much < 0.7; tpx = t.Px[lv]; tw = t.W[lv]; th = t.H[lv]; u0 *= z0; v0 *= z0; u1 *= z1; v1 *= z1; u2 *= z2; v2 *= z2;
                        }
                        float u = (w0 * u0 + w1 * u1 + w2 * u2) * z, v = (w0 * v0 + w1 * v1 + w2 * v2) * z;
                        u -= (float)Math.Floor(u); v -= (float)Math.Floor(v);
                        if (!(u >= 0 && v >= 0)) continue;
                        int tp = (Math.Min(th - 1, (int)(v * th)) * tw + Math.Min(tw - 1, (int)(u * tw))) * 4;
                        if (t.Alpha && tpx[tp + 3] < 100) continue;
                        if (t.Blend)
                        {
                            int al = tpx[tp + 3], q = o * 4; if (al < 4) continue;
                            for (int k = 0; k < 3; k++) px[q + k] = (byte)Math.Min(255, (px[q + k] * (255 - al) + tpx[tp + k] * l * al) / 255);
                            if (al > 100) ids[o] = id;
                            continue;
                        }
                        if (soft)
                        {   // a texture seen from close by: the pixels run into each other
                            float fx = u * tw - 0.5f, fy = v * th - 0.5f; int ix = (int)Math.Floor(fx), iy = (int)Math.Floor(fy); int ax1 = (int)((fx - ix) * 256), ay1 = (int)((fy - iy) * 256);
                            int xa = ix < 0 ? tw - 1 : ix, xb = ix + 1 >= tw ? 0 : ix + 1, ya = (iy < 0 ? th - 1 : iy) * tw, yb = (iy + 1 >= th ? 0 : iy + 1) * tw, p0 = (ya + xa) * 4, p1 = (ya + xb) * 4, p2 = (yb + xa) * 4, p3 = (yb + xb) * 4, c0 = (256 - ax1) * (256 - ay1), c1 = ax1 * (256 - ay1), c2 = (256 - ax1) * ay1, c3 = ax1 * ay1;
                            bl = tpx[p0] * c0 + tpx[p1] * c1 + tpx[p2] * c2 + tpx[p3] * c3 >> 16; g = tpx[p0 + 1] * c0 + tpx[p1 + 1] * c1 + tpx[p2 + 1] * c2 + tpx[p3 + 1] * c3 >> 16; r = tpx[p0 + 2] * c0 + tpx[p1 + 2] * c1 + tpx[p2 + 2] * c2 + tpx[p3 + 2] * c3 >> 16;
                        }
                        else { bl = tpx[tp]; g = tpx[tp + 1]; r = tpx[tp + 2]; }
                    }
                    zb[o] = z; rear[o] = back; ids[o] = id; o *= 4; px[o] = (byte)Math.Min(255, bl * l); px[o + 1] = (byte)Math.Min(255, g * l); px[o + 2] = (byte)Math.Min(255, r * l);
                }
            }
        }
        /// <summary>Narrows lo..hi to the pixels where d * (x + 0.5 - x0) + f is not negative.</summary>
        static void Span(float d, float f, float x0, ref float lo, ref float hi)
        {
            if (d > 0) { float x = x0 - 0.5f - f / d; if (x > lo) lo = x; } else if (d < 0) { float x = x0 - 0.5f - f / d; if (x < hi) hi = x; } else if (f < 0) hi = -1e9f;
        }
    }
}