// Rims: a livery brings one wheel picture, and it must land on a rim it was drawn for.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        /// <summary>What was done to make the wheels match the livery; null when nothing was needed.</summary>
        public string WheelNote { get; private set; }

        sealed class Kept { public List<Part> Parts; public int Nodes, Shapes, Materials; public Mesh[] Meshes; }
        readonly Dictionary<Model, Kept> wheelsKept = new Dictionary<Model, Kept>();
        readonly List<Archive> lent = new List<Archive>();
        readonly Dictionary<Texture, Tuple<float[], int, int>> edgeCache = new Dictionary<Texture, Tuple<float[], int, int>>();
        readonly Dictionary<string, double> fitCache = new Dictionary<string, double>();
        static readonly Regex SetName = new Regex(@"_wheels_(\d+)_lod(\d+)$", RegexOptions.IgnoreCase), LevelName = new Regex(@"_lod(\d+)$", RegexOptions.IgnoreCase);
        static readonly Regex RimInside = new Regex(@"^(lf|rf|lr|rr)_riminside(_(\d+))?$", RegexOptions.IgnoreCase);
        const double Fits = 1.25, Misfits = 1.15;

        /// <summary>Puts back the wheels and pictures of the car file itself.</summary>
        void RestoreWheels()
        {
            foreach (var kv in wheelsKept)
            {
                var m = kv.Key; var k = kv.Value; m.Parts = k.Parts; m.Meshes = k.Meshes;
                m.Nodes.RemoveRange(k.Nodes, m.Nodes.Count - k.Nodes); m.Shapes.RemoveRange(k.Shapes, m.Shapes.Count - k.Shapes); m.Materials.RemoveRange(k.Materials, m.Materials.Count - k.Materials);
            }
            wheelsKept.Clear(); foreach (var x in lent) x.Dispose(); lent.Clear(); WheelNote = null; lock (fitCache) fitCache.Clear(); lock (edgeCache) edgeCache.Clear();
        }

        /// <summary>
        /// Some cars carry several sets of rims (models named ..._wheels_1_LOD0 and so on) besides the rims of the car itself,
        /// and every livery brings the picture of only one of them. In the game the livery shows the set its picture was drawn for;
        /// shown on another rim the picture falls apart into stripes. A few cars (the Alpine A110 Cup) even carry the rim of
        /// a sister car whose liveries have the picture that belongs to it. Which picture belongs to which rim is measured:
        /// the outlines of the pieces of a rim's texture map lie on the edges drawn in its own picture, and nowhere special in another.
        /// </summary>
        void FitWheels()
        {
            try
            {
                var rims = new List<Tuple<Model, int, Material>>();
                foreach (var m in Models) for (int i = 0; i < m.Parts.Count; i++)
                    {
                        var mat = FindMaterial(m.Materials[m.Parts[i].Material]); var me = m.Meshes[m.Parts[i].Shape];
                        if (mat != null && me != null && me.Intact && me.UvAt >= 0 && mat.SkinSlot() == "wheel") rims.Add(Tuple.Create(m, i, mat));
                    }
                if (rims.Count == 0) return;
                Func<Tuple<Model, int, Material>, double> fit = r => { var t = FindTexture(r.Item3.ColorMap); var m = r.Item1; return t == null ? -1 : Fit(m.Meshes[m.Parts[r.Item2].Shape], t, this); };
                var notes = new List<string>();
                // the most detailed model of the car decides (small rims of far detail levels are measured badly); the other levels follow it
                Func<Model, int> levelOf = mo => { var x = LevelName.Match(mo.FileName ?? ""); return x.Success ? int.Parse(x.Groups[1].Value) : -1; };
                var bases = rims.GroupBy(r => r.Item1).Where(g => !SetName.IsMatch(g.Key.FileName ?? "") && levelOf(g.Key) >= 0).OrderBy(g => levelOf(g.Key)).ToList();
                var sets = rims.GroupBy(r => r.Item1).Where(g => SetName.IsMatch(g.Key.FileName ?? "")).ToList();
                Model main = bases.Count == 0 ? null : bases[0].Key;
                if (main != null && sets.Count > 0)
                {
                    var own = bases[0].Select(fit).Where(f => f >= 0).ToList(); int lev = levelOf(main);
                    if (own.Count > 0 && own.Average() < Misfits)
                    {
                        int bestSet = -1, bestGap = int.MaxValue; double bestFit = 0;
                        foreach (var w in sets)
                        {
                            var s = SetName.Match(w.Key.FileName); int gap = Math.Abs(int.Parse(s.Groups[2].Value) - lev);    // the same detail level, or the nearest one there is
                            var f = w.Select(fit).Where(q => q >= 0).ToList(); if (f.Count == 0) continue; double a = f.Average(); if (a < Fits || a < own.Average() + 0.15) continue;
                            if (gap < bestGap || gap == bestGap && a > bestFit + 0.05) { bestSet = int.Parse(s.Groups[1].Value); bestFit = a; bestGap = gap; }
                        }
                        if (bestSet >= 0)
                            foreach (var g in bases)
                            {
                                int l = levelOf(g.Key); var pick = sets.Where(w => int.Parse(SetName.Match(w.Key.FileName).Groups[1].Value) == bestSet).OrderBy(w => Math.Abs(int.Parse(SetName.Match(w.Key.FileName).Groups[2].Value) - l)).FirstOrDefault();
                                if (pick == null) continue; var b = g.Key; Swap(b, pick.Key, bestSet, g.Select(r => b.Parts[r.Item2].Node)); notes.Add(b.FileName + " shows the rims of " + pick.Key.FileName);
                            }
                    }
                }
                // rims that no picture of this car fits: a car that is known to carry the very same rim may have it
                var still = rims.Where(r => wheelsKept.ContainsKey(r.Item1) == false && !SetName.IsMatch(r.Item1.FileName ?? "")).Where(r => { double f = fit(r); return f >= 0 && f < Misfits; }).ToList();
                foreach (var g in still.GroupBy(r => r.Item3))
                {
                    if (main == null || !g.Any(r => r.Item1 == main)) continue;
                    var probe = g.First(r => r.Item1 == main); var me = probe.Item1.Meshes[probe.Item1.Parts[probe.Item2].Shape]; double now = fit(probe);
                    Texture pick = null; double pickFit = 0; Archive from = null;
                    foreach (var o in SisterWheels(g.Select(r => r.Item1.Meshes[r.Item1.Parts[r.Item2].Shape])).ToList())
                    {
                        double f = Fit(me, o.Item2, o.Item1);
                        if (f >= Fits && f > now + 0.2 && f > pickFit) { if (from != null) from.Dispose(); pick = o.Item2; pickFit = f; from = o.Item1; } else o.Item1.Dispose();
                    }
                    if (pick == null) continue;
                    lent.Add(from); var used = new HashSet<string>(Textures.Select(t => t.FileName), StringComparer.OrdinalIgnoreCase);
                    if (!TextureByName.ContainsKey(pick.Name)) { pick.From = from; pick.Index = Textures.Count; pick.FileName = Unique(used, pick.FileName); Textures.Add(pick); TextureByName[pick.Name] = pick; }
                    var tr = new TexRef { Param = "color_livery", Path = pick.Name }; g.Key.Textures.Insert(0, tr); skinRefs.Add(new KeyValuePair<Material, TexRef>(g.Key, tr));
                    notes.Add("the rims wear " + pick.FileName + ", the picture drawn for them (the livery's own wheel picture belongs to another rim)");
                }
                WheelNote = notes.Count == 0 ? null : string.Join("; ", notes);
            }
            catch (Exception) { }      // the wheels stay as they are in the file
        }

        static readonly Regex WheelNode = new Regex(@"^(l|r)(f|r)(_.*wheel.*)$", RegexOptions.IgnoreCase), MatTail = new Regex(@"_\d+$");

        /// <summary>
        /// The four wheels of a car are the same shape, placed by moving it. When one of them lost triangles in the file and the
        /// wheel behind or in front of it on the same side is whole and the same (same picture, nearly the same points, the same
        /// size to a few millimetres), the whole one is shown in its place (the front rims of the Accord's Enkei NT03 set).
        /// </summary>
        void WholeWheels()
        {
            int used = 0;
            foreach (var m in Models)
            {
                Func<int, string> bare = node => { string s = m.Nodes[node].Name ?? ""; return s.Substring(s.LastIndexOf('/') + 1); };
                Func<int, string> mat = k => MatTail.Replace(m.Materials[k].Substring(m.Materials[k].LastIndexOf('/') + 1), "");
                for (int i = 0; i < m.Parts.Count; i++)
                {
                    var p = m.Parts[i]; var me = m.Meshes[p.Shape]; if (me == null || !me.Intact || string.IsNullOrEmpty(me.Note) || !Regex.IsMatch(me.Note, "gap|lost|left out|fitted|restored") || me.BoneAt >= 0) continue;
                    var w = WheelNode.Match(bare(p.Node)); if (!w.Success) continue; if (!IsTranslation(m.World(p.Node))) continue;
                    string partner = w.Groups[1].Value + (w.Groups[2].Value.ToLowerInvariant() == "f" ? "r" : "f") + w.Groups[3].Value;
                    float[] box = Box(me); if (box == null) continue;
                    for (int j = 0; j < m.Parts.Count; j++)
                    {
                        var q = m.Parts[j]; var he = m.Meshes[q.Shape]; if (he == null || he == me || !he.Intact || he.Stride != me.Stride || he.Decl != me.Decl) continue;
                        if (!string.Equals(bare(q.Node), partner, StringComparison.OrdinalIgnoreCase) || mat(q.Material) != mat(p.Material) || !IsTranslation(m.World(q.Node))) continue;
                        if (he.IndexCount <= me.IndexCount || Math.Abs(he.VertexCount - me.VertexCount) > Math.Max(3, me.VertexCount / 200)) continue;
                        if (he.Note != null && Regex.IsMatch(he.Note, "lost|left out|estimated")) continue;
                        float[] hb = Box(he); if (hb == null || Enumerable.Range(0, 6).Any(k => Math.Abs(hb[k] - box[k]) > 0.003f)) continue;
                        m.Parts[i] = new Part { Node = p.Node, Material = p.Material, Shape = q.Shape }; me.Note += "; shown as the whole " + partner + ", the same wheel"; used++; break;
                    }
                }
            }
        }
        static bool IsTranslation(float[] w) { return Math.Abs(w[0] - 1) < 1e-3 && Math.Abs(w[5] - 1) < 1e-3 && Math.Abs(w[10] - 1) < 1e-3 && Math.Abs(w[1]) + Math.Abs(w[2]) + Math.Abs(w[4]) + Math.Abs(w[6]) + Math.Abs(w[8]) + Math.Abs(w[9]) < 1e-3; }
        float[] Box(Mesh me)
        {
            if (me.PosAt < 0) return null; byte* V = VertexData(me); var b = new[] { float.MaxValue, float.MaxValue, float.MaxValue, float.MinValue, float.MinValue, float.MinValue }; int n = 0;
            for (int i = 0; i < me.VertexCount; i++) { float* f = (float*)(V + (long)i * me.Stride + me.PosAt); if (f[0] == 0 && f[1] == 0 && f[2] == 0 || float.IsNaN(f[0] + f[1] + f[2]) || Math.Abs(f[0]) + Math.Abs(f[1]) + Math.Abs(f[2]) > 100) continue; n++; for (int k = 0; k < 3; k++) { b[k] = Math.Min(b[k], f[k]); b[k + 3] = Math.Max(b[k + 3], f[k]); } }
            return n < 8 ? null : b;
        }

        /// <summary>Takes the wheels of base model b out and puts the rims and tyres of set model w (number n) in.</summary>
        void Swap(Model b, Model w, int n, IEnumerable<int> wheelNodes)
        {
            var k = new Kept { Parts = b.Parts, Nodes = b.Nodes.Count, Shapes = b.Shapes.Count, Materials = b.Materials.Count, Meshes = b.Meshes }; wheelsKept[b] = k;
            var drop = new HashSet<int>(wheelNodes); Func<int, string> bare = node => { string s = b.Nodes[node].Name ?? ""; return s.Substring(s.LastIndexOf('/') + 1); };
            // the inner rims come in one version per set (lf_riminside_2 belongs to set 2): only the one of this set stays
            bool hasOwn = b.Parts.Any(p => { var x = RimInside.Match(bare(p.Node)); return x.Success && x.Groups[3].Value == n.ToString(); });
            var parts = b.Parts.Where(p => { if (drop.Contains(p.Node)) return false; var x = RimInside.Match(bare(p.Node)); return !(hasOwn && x.Success && x.Groups[3].Value != n.ToString()); }).ToList();
            var meshes = new List<Mesh>(b.Meshes);
            foreach (var p in w.Parts)
            {
                var me = w.Meshes[p.Shape]; if (me == null) continue;
                b.Nodes.Add(new Node { Name = w.Nodes[p.Node].Name, M = w.World(p.Node), Parent = -1, Child = -1, Sibling = -1 });
                b.Shapes.Add(w.Shapes[p.Shape]); meshes.Add(me); b.Materials.Add(w.Materials[p.Material]);
                parts.Add(new Part { Node = b.Nodes.Count - 1, Shape = meshes.Count - 1, Material = b.Materials.Count - 1 });
            }
            b.Meshes = meshes.ToArray(); b.Parts = parts;
        }

        /// <summary>
        /// The wheel picture of the first livery of every other car that carries the same rim as one of these meshes,
        /// by the list of shapes that are stored the same in several files (the Alpine A110 Cup has the rim of the A110 GT4).
        /// </summary>
        IEnumerable<Tuple<Archive, Texture>> SisterWheels(IEnumerable<Mesh> rims)
        {
            string full = System.IO.Path.GetFullPath(Path), low = full.ToLowerInvariant(); int cut = low.LastIndexOf("\\car_models\\", StringComparison.Ordinal); if (cut < 0) yield break;
            string root = full.Substring(0, cut + 12), here = full.Substring(cut + 12); var list = BrotherList(); var cars = new List<string>();
            foreach (var me in rims) { List<Kin> l; if (list.TryGetValue(here + "|" + me.VertexOffset, out l)) foreach (var k in l) if (!string.Equals(k.Key, here, StringComparison.OrdinalIgnoreCase) && !cars.Contains(k.Key, StringComparer.OrdinalIgnoreCase)) cars.Add(k.Key); }
            foreach (var rel in cars)
            {
                string file = System.IO.Path.Combine(root, rel); if (!File.Exists(file)) continue;
                var skins = SkinFiles(file); if (skins.Count == 0) continue;
                Archive s = null; Texture t = null;
                try
                {
                    s = Open(skins[0]); string path = null;
                    foreach (var g in s.Skin) { var p = g.Paths; int at = g.Class == "CarSkinTireTextures" ? 2 : 0; int i = at + Array.IndexOf(Slots, "wheel"); if (g.Class != "CarSkinTireTextures" && i < p.Count) path = p[i]; }
                    if (path != null && !path.EndsWith("missing.psd", StringComparison.Ordinal)) t = s.FindTexture(path);
                }
                catch (Exception) { t = null; }
                if (t == null || !t.Intact) { if (s != null) s.Dispose(); continue; }
                yield return Tuple.Create(s, t);
            }
        }

        /// <summary>How well picture t (kept in archive owner) fits the texture map of mesh me: about 1 for a picture of something else, 1.3 and more for its own.</summary>
        double Fit(Mesh me, Texture t, Archive owner)
        {
            string key = me.VertexOffset + "|" + (t.Name ?? "") + "|" + owner.Path; double got; lock (fitCache) if (fitCache.TryGetValue(key, out got)) return got;
            float[] d; int w, h; if (!Edges(t, owner, out d, out w, out h)) return -1;
            double all = 0; foreach (float v in d) all += v; all /= d.Length; if (all <= 0) return -1;
            byte* V = VertexData(me); uint* ix = IndexData(me); int n3 = me.IndexCount - me.IndexCount % 3, N = me.VertexCount;
            var count = new Dictionary<long, int>();
            for (int i = 0; i < n3; i += 3) for (int k = 0; k < 3; k++) { uint p = ix[i + k], q = ix[i + (k + 1) % 3]; if (p >= N || q >= N || p == q) continue; long key2 = p < q ? (long)p << 32 | q : (long)q << 32 | p; int c; count.TryGetValue(key2, out c); count[key2] = c + 1; }
            double sum = 0; long n = 0;
            foreach (var kv in count)
            {
                if (kv.Value != 1) continue; int p = (int)(kv.Key >> 32), q = (int)(kv.Key & 0xffffffff);
                float u0, v0, u1, v1; me.Uv(V + (long)p * me.Stride, out u0, out v0); me.Uv(V + (long)q * me.Stride, out u1, out v1);
                if (float.IsNaN(u0 + v0 + u1 + v1) || Math.Abs(u0) > 64 || Math.Abs(v0) > 64 || Math.Abs(u1) > 64 || Math.Abs(v1) > 64) continue;
                double len = Math.Sqrt((u1 - u0) * (u1 - u0) * w * w + (v1 - v0) * (v1 - v0) * h * h); if (len > w) continue;
                int steps = Math.Max(1, (int)len);
                for (int s = 0; s <= steps; s++)
                {
                    double f = (double)s / steps, u = u0 + (u1 - u0) * f, v = v0 + (v1 - v0) * f; u -= Math.Floor(u); v -= Math.Floor(v);
                    sum += d[Math.Min(h - 1, (int)(v * h)) * w + Math.Min(w - 1, (int)(u * w))]; n++;
                }
            }
            got = n < 200 ? -1 : sum / n / all; lock (fitCache) fitCache[key] = got; return got;
        }

        /// <summary>Strength of the edges in a small copy of a picture, widened by one pixel.</summary>
        bool Edges(Texture t, Archive owner, out float[] d, out int w, out int h)
        {
            d = null; w = h = 0; Tuple<float[], int, int> c;
            lock (edgeCache) if (edgeCache.TryGetValue(t, out c)) { d = c.Item1; w = c.Item2; h = c.Item3; return true; }
            if (t.Info == null || !t.Info.CanDecode) return false;
            int lv = 0; while (lv + 1 < t.Info.Mips && Math.Max(t.Info.Width, t.Info.Height) >> lv > 256) lv++;
            byte[] px; try { px = owner.Pixels(t, lv, out w, out h); } catch (Exception) { return false; }
            if (px == null || w < 16 || h < 16) return false;
            var L = new float[w * h]; for (int i = 0; i < L.Length; i++) L[i] = px[4 * i] * 0.11f + px[4 * i + 1] * 0.59f + px[4 * i + 2] * 0.3f;
            var g = new float[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                {
                    float gx = L[y * w + (x + 1) % w] - L[y * w + (x + w - 1) % w], gy = L[((y + 1) % h) * w + x] - L[((y + h - 1) % h) * w + x];
                    g[y * w + x] = (float)Math.Sqrt(gx * gx + gy * gy);
                }
            d = new float[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                {
                    float m = 0; for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) m = Math.Max(m, g[((y + dy + h) % h) * w + (x + dx + w) % w]); d[y * w + x] = m;
                }
            lock (edgeCache) edgeCache[t] = Tuple.Create(d, w, h); return true;
        }
    }
}
