// What a material looks like outside the game: shared by all model formats.
using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace R3E
{
    /// <summary>Picture files of one material, relative to the model file; null = none.</summary>
    public sealed class Look
    {
        public string Name, Color, Opacity, Normal, Emissive, Rough, Shine; public bool Glass, Soft, Cut;
        /// <summary>Equal for materials that are the same in everything that is exported.</summary>
        public string Key { get { return string.Join("|", Name, Color, Opacity, Normal, Emissive, Rough, Shine, Glass, Soft, Cut); } }
    }

    /// <summary>The pictures of one export. Some materials need a picture of their own: light that is added, or a separate opacity.</summary>
    public sealed class Pictures
    {
        readonly Archive a; readonly bool png, dds; readonly HashSet<Texture> glow = new HashSet<Texture>(), see = new HashSet<Texture>(), plain = new HashSet<Texture>(), rough = new HashSet<Texture>();
        readonly HashSet<string> written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public Pictures(Archive a, IEnumerable<Model> models, bool png, bool dds)
        {
            this.a = a; this.png = png; this.dds = dds;
            foreach (string n in models.SelectMany(m => m.Parts.Select(p => m.Materials[p.Material])).Distinct())
            {
                var mat = a.FindMaterial(n); if (mat == null) continue; var s = a.FindTexture(mat.RoughMap); if (s != null && !mat.Glow) rough.Add(s); var t = a.FindTexture(mat.ColorMap); if (t == null) continue;
                if (mat.Glow) glow.Add(t); else if (mat.Blend || mat.AlphaTest) see.Add(t); else plain.Add(t);
            }
        }

        /// <summary>Pictures from an earlier export are used too when this one writes no pictures.</summary>
        public string Old;
        bool Has(string file) { lock (written) return written.Contains(file) || !png && !dds && Old != null && System.IO.File.Exists(Path.Combine(Old, file)); }
        string File(string name) { return Has(name + ".png") ? "textures/" + name + ".png" : Has(name + ".dds") ? "textures/" + name + ".dds" : null; }

        public void Write(Texture t, string dir)
        {
            bool canPng = t.Info.CanDecode;
            if (dds || !canPng)
            {
                using (var f = System.IO.File.Create(Path.Combine(dir, t.FileName + ".dds"))) { byte[] own = a.Rebuilt(t); if (own != null) f.Write(own, 0, own.Length); else (t.From ?? a).Data.CopyTo(f, t.Offset, t.Size); } lock (written) written.Add(t.FileName + ".dds");
            }
            if (!png || !canPng) return;
            int w, h; byte[] px = a.Pixels(t, 0, out w, out h); int clear = 0; for (int i = 3; i < px.Length; i += 4) if (px[i] < 250) clear++;
            // a few clear dots in a picture without transparency are no window into the car
            bool stray = clear > 0 && t.Info.Format == "DXT1" && clear < px.Length / 4 * 0.01; if (stray) { Patch(px, w, h); clear = 0; }
            // on solid paint, tyres and rims the fourth channel is a gloss mask; Blender and others would take it for see-through (FBX)
            bool solid = clear > 0 && plain.Contains(t), only = solid && !see.Contains(t);
            Save(dir, t.FileName, px, w, h, clear == 0 || only);
            if (solid && !only) Save(dir, t.FileName + "_solid", px, w, h, true);
            if (only && !rough.Contains(t) && Varies(px)) Save(dir, t.FileName + "_mask", Alpha(px), w, h, true);
            if (see.Contains(t) && clear > px.Length / 4 / 2000) Save(dir, t.FileName + "_opacity", Alpha(px), w, h, false);
            if (rough.Contains(t)) Save(dir, t.FileName + "_shine", Alpha(px), w, h, true);
            if (glow.Contains(t)) { Glow(px, w, h); Save(dir, t.FileName + "_glow", px, w, h, false); Save(dir, t.FileName + "_glow_opacity", Alpha(px), w, h, false); }
        }
        void Save(string dir, string name, byte[] px, int w, int h, bool opaque) { using (var b = DdsInfo.ToBitmap(px, w, h, opaque)) b.Save(Path.Combine(dir, name + ".png"), ImageFormat.Png); lock (written) written.Add(name + ".png"); }

        /// <summary>Programs read opacity from the brightness or from the alpha of a picture: here both are the same.</summary>
        static byte[] Alpha(byte[] px) { var r = new byte[px.Length]; for (int i = 0; i < px.Length; i += 4) r[i] = r[i + 1] = r[i + 2] = r[i + 3] = px[i + 3]; return r; }

        static bool Varies(byte[] px) { for (int i = 7; i < px.Length; i += 4) if (px[i] != px[3]) return true; return false; }

        static void Patch(byte[] px, int w, int h)
        {
            var src = (byte[])px.Clone();
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                {
                    int o = (y * w + x) * 4; if (src[o + 3] >= 250) continue; int b = 0, g = 0, r = 0, n = 0;
                    for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++) { int X = x + dx, Y = y + dy; if (X < 0 || Y < 0 || X >= w || Y >= h) continue; int q = (Y * w + X) * 4; if (src[q + 3] < 250) continue; b += src[q]; g += src[q + 1]; r += src[q + 2]; n++; }
                    if (n > 0) { px[o] = (byte)(b / n); px[o + 1] = (byte)(g / n); px[o + 2] = (byte)(r / n); } px[o + 3] = 255;
                }
        }

        /// <summary>
        /// Flames and lamp glow are light that the game adds to the picture, so black means nothing there. This turns
        /// brightness into opacity. Flames are a strip of frames; the model shows the first one, so the strongest goes there.
        /// </summary>
        public static void Glow(byte[] px, int w, int h)
        {
            int frame = h >= w * 4 ? w / 4 : h; if (frame > 0 && h % frame == 0 && h / frame > 1)
            {
                int best = 0; long most = -1; for (int f = 0; f < h / frame; f++) { long s = 0; for (int i = f * frame * w * 4; i < (f + 1) * frame * w * 4; i += 4) s += px[i] + px[i + 1] + px[i + 2]; if (s > most) { most = s; best = f; } }
                int shift = best * frame * w * 4; if (shift > 0) { var c = (byte[])px.Clone(); Buffer.BlockCopy(c, shift, px, 0, px.Length - shift); Buffer.BlockCopy(c, 0, px, px.Length - shift, shift); }
            }
            var hist = new int[256]; for (int i = 0; i < px.Length; i += 4) hist[Math.Max(px[i], Math.Max(px[i + 1], px[i + 2]))]++;
            int top = 255; for (int left = px.Length / 4 / 2000; top > 24 && (left -= hist[top]) >= 0; top--) { }
            for (int i = 0; i < px.Length; i += 4) { int m = Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])); if (m > 0) for (int k = 0; k < 3; k++) px[i + k] = (byte)(px[i + k] * 255 / m); px[i + 3] = (byte)Math.Min(255, m * 255 / top); }
        }

        static string Short(string s) { int k = s.LastIndexOf('/'); return k < 0 ? s : s.Substring(k + 1); }
        public Look Of(string material)
        {
            var r = new Look { Name = Short(material) }; var mat = a.FindMaterial(material); if (mat == null) return r; if (mat.Name != null) r.Name = Short(mat.Name); var t = a.FindTexture(mat.ColorMap); if (t != null && !t.Intact) t = null;
            if (mat.Glow) { r.Soft = true; if (t != null) { r.Color = r.Emissive = File(t.FileName + "_glow") ?? File(t.FileName); r.Opacity = File(t.FileName + "_glow_opacity"); } r.Glass = r.Color == null; return r; }
            if (t != null) { bool open = mat.Blend || mat.AlphaTest; r.Color = (open ? null : File(t.FileName + "_solid")) ?? File(t.FileName); if (open) r.Opacity = File(t.FileName + "_opacity"); }
            r.Soft = mat.Blend; r.Cut = mat.AlphaTest && !mat.Blend; r.Glass = mat.Blend && t == null;
            var n = a.FindTexture(mat.NormalMap); if (n != null && n.Intact) r.Normal = File(n.FileName);
            var s = a.FindTexture(mat.RoughMap); if (s != null && s.Intact) { r.Rough = File(s.FileName); r.Shine = File(s.FileName + "_shine"); } return r;
        }
    }
}
