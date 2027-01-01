// Reader for RaceRoom .kluns / .kluns.public archives (read-only, never writes to the game).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace R3E
{
    public sealed class TexRef { public string Param, Path; }

    public sealed class Material
    {
        public string Name;
        internal string NameTail = "";
        public List<TexRef> Textures = new List<TexRef>();
        public bool AlphaTest;          // cut-out transparency (fences, trees)
        public bool Blend;              // soft transparency (grid lines, skid marks, glass)
        internal void Drawing(string technique)
        {
            if (technique.Contains("alpha_test")) AlphaTest = true;
            if (technique.Contains("road_decal") || technique.Contains("blended")) Blend = true;
        }
        /// <summary>Which picture of a skin belongs on this material; car shaders are told apart by their texture arguments.</summary>
        internal string SkinSlot()
        {
            string n = (Name ?? "").ToLowerInvariant(); n = n.Substring(n.LastIndexOf('/') + 1); Func<string, bool> has = p => Textures.Any(t => t.Param == p);
            if (has("window_exterior_color_damage_map")) return "winext";
            if (has("damage_mask_map")) return Regex.IsMatch(n, "int(erior|_)|cockpit|inner|inside") ? "winint" : "winext";
            if (has("car_color_damage_mask")) return "body";
            // painted parts that keep no pictures of their own (body of the VW ID R, mirror holders in cockpits) wear the livery
            if (Textures.Count == 0 && Regex.IsMatch(n, @"^(body|carpaint)_material(_\d+)?$")) return "body";
            if (has("reflectivity_map")) return "wheelblurcol";
            if (Textures.Any(t => t.Param.Contains("color") && !t.Param.Contains("livery")) || !has("roughness_l_intensity_a_map")) return null;
            if (n.Contains("helmet")) return "helmet"; if (Regex.IsMatch(n, "driver|suit")) return "suit";
            if (Regex.IsMatch(n, "tire|tyre")) return "tire"; return Regex.IsMatch(n, "rim|wheel") && !n.Contains("steering") ? "wheel" : null;
        }
        /// <summary>Flames, lamp glow and spinning-wheel discs: not part of the car body.</summary>
        internal bool Effect { get { return Name != null && Name.IndexOf("backfire", StringComparison.OrdinalIgnoreCase) >= 0 || Textures.Any(t => t.Param == "reflectivity_map" || t.Param.StartsWith("car_lights_", StringComparison.Ordinal)); } }
        /// <summary>Light that is added to the picture: black is invisible.</summary>
        public bool Glow { get { return Name != null && Name.IndexOf("backfire", StringComparison.OrdinalIgnoreCase) >= 0 || Textures.Any(t => t.Param.StartsWith("car_lights_", StringComparison.Ordinal)) && !Textures.Any(t => t.Param.StartsWith("color", StringComparison.Ordinal)); } }
        internal void CarLook()
        {   // these shaders have names of their own instead of the usual transparency marks
            string slot = SkinSlot();
            if (slot == "winext" || slot == "winint" || Effect || Textures.Any(t => t.Param == "dial_galss_environment_map")) Blend = true; else if (Textures.Any(t => t.Param == "color_rgb_transparency_a_map")) AlphaTest = true;
        }
        static readonly Regex NotColor = new Regex("normal|rough|spec|mask|alpha|reflect|damage|dirt|emissive|noise", RegexOptions.IgnoreCase);

        /// <summary>Wide ground of some tracks: the layers are only grey patterns and the colour is in the overview picture, which has its own texture coordinates.</summary>
        public string Overview { get { if (!Textures.Any(x => x.Param.StartsWith("color_detail", StringComparison.Ordinal) && (x.Path.Contains("/detailmap_") || x.Path.Contains("_grey.")))) return null; var t = Textures.FirstOrDefault(x => x.Param.StartsWith("shade_r_terraintype", StringComparison.Ordinal)); return t == null ? null : t.Path; } }
        public string ColorMap
        {
            get
            {
                if (Overview != null) return Overview;
                // a mirror shows what is behind the car in the game; outside of it only its tinted glass is left
                var mirror = Textures.FirstOrDefault(x => x.Param == "car_cockpit_mirror_dirt_map"); if (mirror != null && !Textures.Any(x => x.Param.StartsWith("color", StringComparison.Ordinal))) return mirror.Path;
                if (Glow) { var g = Textures.FirstOrDefault(x => x.Param.StartsWith("car_lights_", StringComparison.Ordinal) && x.Param.Contains("emissive")); if (g != null) return g.Path; }
                // ground blends up to four layers; a single exported map has to pick one, and grass covers the most
                var t = Textures.FirstOrDefault(x => x.Param.StartsWith("color", StringComparison.Ordinal) && !x.Param.StartsWith("color_detail", StringComparison.Ordinal))
                     ?? Textures.FirstOrDefault(x => x.Param.StartsWith("color_detail", StringComparison.Ordinal) && x.Path.Contains("grass"))
                     ?? Textures.FirstOrDefault(x => x.Param == "color_detail_3_map")
                     ?? Textures.FirstOrDefault(x => x.Param.Contains("color") && !NotColor.IsMatch(x.Param))
                     ?? Textures.FirstOrDefault(x => !NotColor.IsMatch(x.Param));
                return t == null ? null : t.Path;
            }
        }
        /// <summary>Brightness = roughness, alpha = how strongly the surface reflects.</summary>
        public string RoughMap { get { var t = Textures.FirstOrDefault(x => x.Param == "roughness_l_intensity_a_map"); return t == null ? null : t.Path; } }
        public string NormalMap
        {
            get { var t = Textures.FirstOrDefault(x => x.Param.Contains("normal")); return t == null ? null : t.Path; }
        }
    }

    public sealed class Texture
    {
        public int Index; public long Offset; public long Size;
        public string Name;             // original path, null when it cannot be determined
        internal string NameTail;       // last part of the path, when only that is stored
        public bool Intact; public string Problem;
        public DdsInfo Info;
        public string FileName;         // unique, safe, without extension

        // images that are cut in the file and rebuilt when they are needed
        public bool Cut { get { return DataLen >= 0 && DataAt > 0; } }
        public string Note = ""; public double Quality;
        internal readonly object Gate = new object(); internal byte[] Own, Header; internal DdsInfo Sure;
        internal Archive From;          // the skin archive this texture comes from, when it was added to a car
        internal string StoreName; internal long DataAt; internal int DataLen = -1, HeadZeros, TailZeros, Lost, RateLo, RateHi; internal double Raw;      // Lost 3: zero runs are only shortened
        public string Status { get { return !Intact ? Problem : Note.Length > 0 ? Note : Cut ? "cut, rebuilt on use" : "ok"; } }
    }

    /// <summary>Texture list of a skin, in the fixed order the game expects.</summary>
    public sealed class SkinPart { public string Class; public List<string> Paths = new List<string>(); }

    public sealed class Mesh
    {
        public int Index; public string Name, Decl;
        public string NameTail = "";
        public long VertexOffset, IndexOffset;
        public int Stride, VertexCount, IndexCount;
        public int PosAt = -1, NormalAt = -1, UvAt = -1; internal int Uv2At = -1, BoneAt = -1;     // two bone numbers (16 bit), then the weight of the first
        public bool UvHalf;             // texture coordinates stored as 16-bit floats
        public bool Intact; public string Problem;
        public bool Helper;             // shadow-only geometry, left out of exported models
        public float[] Sphere;
        internal float[] Hint;          // the bounding ball stored with a part that could not be read: where it should be
        internal Archive Home;       // the file it comes from, when it was joined to another one
        internal Damage Harm; internal NativeBuffer Own;      // repaired geometry: vertices, then indices
        internal int[] Units = new int[0], Floats = new int[0];
        internal HashSet<int> Shaky;     // points that were lost, moved or estimated
        internal HashSet<int> Rim;       // whole points beside a hole
        internal HashSet<long> Listed;  // triangles the file itself lists
        internal bool Exact;            // taken from an undamaged copy
        internal int[] LostSet;         // points the file lost, as found when it was read
        internal int Across = -1;       // stored triangles that contradict their points, before anything was guessed
        internal bool Unsure;          // there is a second sensible way to put the stored pieces together
        internal bool[] Rebuilt;        // points made by the repair: their bone numbers cannot be trusted
        public int Gaps, Guessed, LostTriangles; public string Note = ""; internal int Stored; internal bool Whole;      // Whole: as many triangles as the file lists, all from certain sources      // Stored: triangles the file lists for a damaged part

        /// <summary>Texture coordinate with the origin at the top left (the game counts from the bottom).</summary>
        public unsafe void Uv(byte* vertex, out float u, out float v)
        {
            byte* p = vertex + UvAt;
            if (UvHalf) { u = Half(*(ushort*)p); v = Half(*(ushort*)(p + 2)); } else { u = *(float*)p; v = *(float*)(p + 4); }
            v = 1 - v;
        }
        static float Half(ushort h)
        {
            int e = h >> 10 & 31, m = h & 1023; double r = e == 0 ? m / 16777216.0 : e == 31 ? 0 : (1 + m / 1024.0) * Math.Pow(2, e - 15);
            return (float)((h & 0x8000) != 0 ? -r : r);
        }
    }

    public sealed class Node { public string Name; public float[] M; public int Parent, Child, Sibling; }
    public struct Part { public int Shape, Node, Material; }

    public sealed class Model
    {
        public string Name, FileName;
        public List<string> Materials = new List<string>(), Shapes = new List<string>();
        public List<Node> Nodes = new List<Node>();
        public List<Part> Parts = new List<Part>();
        public Mesh[] Meshes; internal long End; public bool Posed;

        /// <summary>Row-major object-to-world matrix (translation in elements 3, 7, 11).</summary>
        public float[] World(int node)
        {
            float[] m = Nodes[node].M;
            int guard = 0;
            for (int p = Nodes[node].Parent; p >= 0 && p < Nodes.Count && guard++ < 256; p = Nodes[p].Parent) m = Mul(Nodes[p].M, m);
            return m;
        }
        static float[] Mul(float[] a, float[] b)
        {
            var r = new float[16];
            for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++)
                    r[i * 4 + j] = a[i * 4] * b[j] + a[i * 4 + 1] * b[4 + j] + a[i * 4 + 2] * b[8 + j] + a[i * 4 + 3] * b[12 + j];
            return r;
        }
    }

    public unsafe sealed partial class Archive : IDisposable
    {
        public readonly string Path;
        public NativeBuffer Data;
        public readonly List<Texture> Textures = new List<Texture>();
        public readonly List<Mesh> Meshes = new List<Mesh>();
        public readonly List<Model> Models = new List<Model>();
        public readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>(StringComparer.Ordinal);
        public readonly List<SkinPart> Skin = new List<SkinPart>();
        public readonly Dictionary<string, Texture> TextureByName = new Dictionary<string, Texture>(StringComparer.Ordinal);

        static readonly Regex Technique = new Regex(@"(/|_\d+)_technique_.*$");
        static readonly Regex TexExt = new Regex(@"\.(psd|tga|dds|png|tif|tiff|jpg|bmp|hdr|exr)\d*$", RegexOptions.IgnoreCase);
        static readonly Regex DeclItem = new Regex(@"(p|n|tx|t|bn|bi|bw|c)(\d)(f16x|f|ub|s|h)(\d?)");
        static readonly Encoding Latin = Encoding.GetEncoding(28591);
        readonly List<int> marks = new List<int>();     // where each material starts in the list of new texture names
        static readonly Regex PassName = new Regex(@"^(.+_material)_\d+$");
        readonly HashSet<string> passes = new HashSet<string>(StringComparer.Ordinal), normalNames = new HashSet<string>(StringComparer.Ordinal);
        byte* P; long N;

        public Archive(string path) { Path = path; }

        /// <summary>Loads an archive into memory, decompressing .public files.</summary>
        public static NativeBuffer Load(string path)
        {
            var raw = NativeBuffer.FromFile(path);
            if (!path.EndsWith(".public", StringComparison.OrdinalIgnoreCase)) return raw;
            using (raw)
            {
                if (raw.Length < 10 || *(uint*)(raw.Ptr + 4) != 0xFD2FB528) throw new InvalidDataException("Not a zstd .kluns.public file: " + path);
                long size = *(uint*)raw.Ptr;
                var dst = new NativeBuffer(size);
                try
                {
                    long got = ZstdDecoder.Decode(raw.Ptr + 4, raw.Length - 4, dst.Ptr, size);
                    if (got != size) throw new InvalidDataException("Unpacked " + got + " bytes, expected " + size);
                    return dst;
                }
                catch { dst.Dispose(); throw; }
            }
        }

        public static Archive Open(string path)
        {
            var a = new Archive(path);
            Limits.Calm(); a.Data = Load(path);
            try { a.Scan(); return a; } catch { a.Dispose(); throw; }
        }

        public void Dispose() { if (skin != null) { skin.Dispose(); skin = null; } foreach (var x in lent) x.Dispose(); lent.Clear(); foreach (var x in joined) x.Dispose(); joined.Clear(); if (Data != null) { Data.Dispose(); Data = null; } foreach (var m in Meshes) if (m.Own != null) { m.Own.Dispose(); m.Own = null; } }

        int I32(long o) { return *(int*)(P + o); }
        float F32(long o) { return *(float*)(P + o); }
        bool At(long o, string s)
        {
            if (o < 0 || o + s.Length > N) return false;
            for (int i = 0; i < s.Length; i++) if (P[o + i] != (byte)s[i]) return false;
            return true;
        }

        /// <summary>Reads a length-prefixed printable string at o, or returns null.</summary>
        string Str(long o, int min, int max)
        {
            if (o < 0 || o + 4 > N) return null;
            int n = I32(o);
            if (n < min || n > max || o + 4 + n > N) return null;
            for (int i = 0; i < n; i++) { byte c = P[o + 4 + i]; if (c < 32 || c == 127) return null; }
            return n == 0 ? "" : Latin.GetString(Data.Slice(o + 4, n));
        }

        void Scan()
        {
            P = Data.Ptr; N = Data.Length;
            var pendTex = new List<Texture>(); var refs = new List<string>(); var seenRef = new HashSet<string>(StringComparer.Ordinal);
            var pendMesh = new List<Mesh>(); var seenShape = new Dictionary<string, Mesh>(StringComparer.Ordinal);
            Material cur = null; string objName = null; var unnamed = new List<Material>();
            long i = 0;
            while (i < N - 8)
            {
                // the start of some records is cut off, leaving the end of a material name without its length
                if (P[i] == 'n' && P[i + 1] == 'i' && At(i, "nique_"))
                {
                    long from = i, to = i; while (from > 0 && i - from < 500 && NameChar(P[from - 1])) from--; while (to < N && to - i < 500 && NameChar(P[to])) to++;
                    string frag = Latin.GetString(Data.Slice(from, (int)(to - from)));
                    cur = new Material { NameTail = Technique.IsMatch(frag) ? Technique.Replace(frag, "") : "" };
                    cur.Drawing(frag.Substring(frag.IndexOf("nique_", StringComparison.Ordinal)));
                    unnamed.Add(cur); marks.Add(refs.Count); i = to; continue;
                }
                // in some skins the length in front of the object name is cut off
                if (P[i] == 'o' && At(i, "object*"))
                {
                    string on = Str(i + 7, 1, 1000); long q = on == null ? 0 : i + 11 + on.Length + 9; string cls = on == null ? null : Str(q, 3, 80);
                    if (cls != null && cls.EndsWith("Texture", StringComparison.Ordinal))
                    {
                        objName = on; i = q + 4 + cls.Length; string again = Str(i, 1, 1000); if (again != null) i += 4 + again.Length; continue;
                    }
                }
                // every record we need has a string length with two zero high bytes in front of the text
                if (P[i + 2] != 0 || P[i + 3] != 0 || (P[i] | P[i + 1]) == 0) { i++; continue; }
                byte first = P[i + 4];
                int len = P[i] | P[i + 1] << 8;
                if (first == '*' && len == 8 && At(i + 4, "*object*"))
                {
                    string on = Str(i + 12, 1, 1000);
                    if (on != null)
                    {
                        long q = i + 16 + on.Length + 9;
                        string cls = Str(q, 3, 80);
                        objName = cls != null && cls.EndsWith("Texture", StringComparison.Ordinal) ? on : null;
                        i = cls != null ? q + 4 + cls.Length : i + 16 + on.Length;
                        // the name is repeated after the class; do not mistake it for a reference
                        if (cls != null && cls.EndsWith("Texture", StringComparison.Ordinal)) { string again = Str(i, 1, 1000); if (again != null) i += 4 + again.Length; }
                        continue;
                    }
                }
                if (first == 'c' && len == 16 && At(i + 4, "compiled_texture"))
                {
                    if (refs.Count > 0 && objName == null) NameTextures(pendTex, refs, i);
                    cur = null;
                    var t = ReadTexture(i + 4);
                    string tail = TailBefore(i), full = tail.Length > 4 && i - 8 - tail.Length >= 0 && I32(i - 8 - tail.Length) == tail.Length ? tail : null;
                    if (objName != null) { t.Name = objName; TextureByName[objName] = t; seenRef.Add(objName); objName = null; }
                    else if (full != null) { t.Name = full; TextureByName[full] = t; seenRef.Add(full); }
                    else { if (TexExt.IsMatch(tail)) t.NameTail = tail; pendTex.Add(t); }
                    i = t.Cut ? t.DataAt + t.DataLen : t.Intact ? t.Offset + t.Size : i + 33 + 4;
                    continue;
                }
                if (first == 'g' && len > 12 && len < 80 && At(i + 4, "game::CarSkin"))
                {
                    string cls = Str(i, 12, 80); if (cls != null) { Skin.Add(new SkinPart { Class = cls.Substring(6) }); i += 4 + len; continue; }
                }
                if (first == '/' && len > 2 && len < 1000)
                {
                    if (i >= 2 && P[i - 1] == 1 && P[i - 2] == 1)
                    {
                        long end; var mo = TryModel(i - 2, out end);
                        if (mo != null)
                        {
                            AttachMeshes(mo, pendMesh, seenShape);
                            mo.End = end; Models.Add(mo); i = end; continue;
                        }
                    }
                    string s = Str(i, 3, 999);
                    if (s == null) { i++; continue; }
                    long after = i + 4 + len;
                    if (s.StartsWith("/vdecl/", StringComparison.Ordinal))
                    {
                        var m = TryMesh(s, after);
                        if (m != null && !m.Intact) { long e = NextRecord(m); if (e > 0) { RepairMesh(m, e); torn.Add(new KeyValuePair<Mesh, long>(m, e)); tornMiss.Add(lastMiss); after = e; } }
                        if (m != null)
                        {
                            if (P[i - 1] == 1)
                            {
                                string tail = TailBefore(i - 1);
                                if (tail.IndexOf("shape", StringComparison.OrdinalIgnoreCase) < 0) { }
                                else if (i - 9 - tail.Length >= 0 && I32(i - 9 - tail.Length) == tail.Length) { m.Name = tail; seenShape[tail] = m; }
                                else m.NameTail = tail;
                            }
                            if (m.Name == null) pendMesh.Add(m);
                            if (m.Intact && m.Own == null) after = m.IndexOffset + 4L * m.IndexCount + 16;
                        }
                    }
                    else if (Technique.IsMatch(s))
                    {
                        string name = Technique.Replace(s, "");
                        if (cur != null && cur.Name == null && !Materials.ContainsKey(name)) { cur.Name = name; Materials[name] = cur; unnamed.Remove(cur); }
                        int tp = s.IndexOf("_technique_", StringComparison.Ordinal);
                        if (tp > name.Length + 1) passes.Add(s.Substring(0, tp));
                        if (cur == null || cur.Name != name) marks.Add(refs.Count);
                        if (!Materials.TryGetValue(name, out cur)) Materials[name] = cur = new Material { Name = name };
                        cur.Drawing(s.Substring(tp));
                    }
                    else if (TexExt.IsMatch(s))
                    {
                        if (Skin.Count > 0) { Skin[Skin.Count - 1].Paths.Add(s); i = after; continue; }
                        string param = ParamBefore(i);
                        if (param != null)
                        {
                            if (cur == null) { unnamed.Add(cur = new Material()); marks.Add(refs.Count); }
                            if (!cur.Textures.Any(x => x.Param == param)) cur.Textures.Add(new TexRef { Param = param, Path = s });
                        }
                        if (seenRef.Add(s)) refs.Add(s);
                    }
                    i = after; continue;
                }
                i++;
            }
            if (Skin.Count > 0) NameSkin(pendTex);
            NameTextures(pendTex, refs, N);
            ResolveTails(unnamed);
            Finish();
        }

        /// <summary>
        /// Finds the only candidate sharing the longest ending with a cut-off name. The text in front of a cut
        /// name can be leftover binary data that happens to be printable, so it is ignored.
        /// </summary>
        static string BestEnding(string cut, IEnumerable<string> candidates, int min)
        {
            string best = null; int len = 0; bool tie = false;
            foreach (string c in candidates)
            {
                int n = 0; while (n < cut.Length && n < c.Length && cut[cut.Length - 1 - n] == c[c.Length - 1 - n]) n++;
                if (n > len) { len = n; best = c; tie = false; } else if (n == len && c != best) tie = true;
            }
            return len >= min && !tie ? best : null;
        }

        static bool NameChar(byte c) { return c >= (byte)'a' && c <= (byte)'z' || c >= (byte)'A' && c <= (byte)'Z' || c >= (byte)'0' && c <= (byte)'9' || c == (byte)'_' || c == (byte)'/' || c == (byte)'-' || c == (byte)'.'; }

        /// <summary>Completes partial names, but only when exactly one full name in the archive ends that way.</summary>
        void ResolveTails(List<Material> unnamed)
        {
            var mats = Models.SelectMany(m => m.Materials).Where(n => !Materials.ContainsKey(n) && !passes.Contains(n)).Distinct().ToList();
            foreach (var u in unnamed)
            {
                if (u.Name != null || u.NameTail.Length < 4) continue;
                string hit = BestEnding(u.NameTail, mats.Where(n => !Materials.ContainsKey(n)), 10);
                if (hit != null) { u.Name = hit; Materials[hit] = u; }
            }
            var paths = Materials.Values.Concat(unnamed).SelectMany(m => m.Textures).Select(r => r.Path).Distinct().ToList();
            foreach (var t in Textures)
            {
                if (t.Name != null || t.NameTail == null) continue;
                string hit = BestEnding(t.NameTail, paths.Where(n => !TextureByName.ContainsKey(n)), 9);
                if (hit != null) { t.Name = hit; TextureByName[hit] = t; }
            }
        }

        /// <summary>A texture argument is stored as name, empty semantic, two flag bytes, then the texture path.</summary>
        string ParamBefore(long o)
        {
            if (o < 10 || P[o - 1] != 1 || I32(o - 5) != 0) return null;
            if (P[o - 6] != 0)
            {   // other layout: "<material>/<argument>" in full or cut, then a zero word
                string full = TailBefore(o - 1); int slash = full.LastIndexOf('/');
                string own = full.Length > 0 ? StringEndingAt(o - 6 - full.Length) : null;
                if (own != null) return own;
                return slash < 0 || slash + 1 >= full.Length ? null : full.Substring(slash + 1);
            }
            return StringEndingAt(o - 6);
        }

        /// <summary>The length-prefixed string whose last character is right before position end.</summary>
        string StringEndingAt(long end)
        {
            for (int n = 2; n < 80 && end - n - 4 >= 0; n++)
                if (I32(end - n - 4) == n) return Str(end - n - 4, 2, 80);
            return null;
        }

        /// <summary>Printable text that ends right before the zero word in front of position o.</summary>
        internal string TailBefore(long o)
        {
            if (o < 8 || I32(o - 4) != 0) return "";
            long e = o - 4, s = e;
            while (s > 0 && e - s < 1000 && P[s - 1] >= 32 && P[s - 1] < 127) s--;
            return Latin.GetString(Data.Slice(s, (int)(e - s)));
        }

        /// <summary>
        /// Textures carry no name of their own in packed archives. They are written right before the material
        /// that first uses them, sorted by path, so names are only assigned when the counts agree exactly.
        /// </summary>
        void NameTextures(List<Texture> pending, List<string> refs, long at)
        {
            // the name written directly in front of the next texture is not a reference
            string own = at < N ? TailBefore(at) : "";
            if (own.Length > 4) refs.Remove(own);
            if (pending.Count == 0) { refs.Clear(); marks.Clear(); return; }
            foreach (var t in pending.Where(x => x.NameTail != null))
            {
                string hit = BestEnding(t.NameTail, refs.Where(r => !TextureByName.ContainsKey(r)), 9);
                if (hit != null) { t.Name = hit; TextureByName[hit] = t; }
            }
            var open = pending.Where(t => t.Name == null).ToList();
            if (open.Count > 0)
            {
                // the whole group first, then the only run of complete materials with the right number of new names
                var edges = marks.Where(x => x > 0 && x < refs.Count).Concat(new[] { 0, refs.Count }).Distinct().OrderBy(x => x).ToList();
                List<string> pick = null; int found = 0;
                var left = refs.Where(r => !TextureByName.ContainsKey(r)).ToList();
                if (left.Count == open.Count) { pick = left; found = 1; }
                else
                    foreach (int x in edges) foreach (int y in edges)
                        {
                            if (y <= x) continue;
                            var run = refs.GetRange(x, y - x).Where(r => !TextureByName.ContainsKey(r)).ToList();
                            if (run.Count == open.Count && (pick == null || !pick.SequenceEqual(run))) { pick = run; found++; }
                        }
                if (found != 1) unsure.Add(new Nameless { Open = open, Refs = new List<string>(refs) });
                if (found == 1)
                {
                    pick.Sort(StringComparer.Ordinal);
                    for (int q = 0; q < pick.Count; q++) { open[q].Name = pick[q]; TextureByName[pick[q]] = open[q]; }
                }
            }
            marks.Clear();
            pending.Clear(); refs.Clear();
        }

        Texture ReadTexture(long o)
        {
            var t = new Texture { Index = Textures.Count, Offset = o + 33, Size = *(uint*)(P + o + 29) };
            Textures.Add(t);
            if (!At(t.Offset, "DDS |") && FindCut(t) > 0) t.Intact = true;
            else if (!At(t.Offset, "DDS |")) t.Problem = "image header is not in the file";
            else if (t.Offset + t.Size > N) t.Problem = "data is cut off";
            else
            {
                t.Info = DdsInfo.Parse(Data.Slice(t.Offset, 128));
                long want = t.Info.ExpectedSize;
                if (want < 0) { t.Intact = true; }        // unusual pixel format: still a complete DDS blob
                else if (want != t.Size) t.Problem = "data does not match its header";
                else t.Intact = true;
                if (t.Intact && !BoundaryOk(t.Offset + 128, t.Offset + t.Size)) { t.Intact = false; t.Problem = "data is incomplete"; }
            }
            return t;
        }

        /// <summary>If bytes were missing, the computed range would run into the records that follow the image.</summary>
        bool BoundaryOk(long from, long to)
        {
            for (long o = from; o < to - 12; o++)
            {
                byte c = P[o];
                if (c == 'c' && P[o + 1] == 'o' && At(o, "compiled_texture")) return false;
                if (c == '_' && P[o + 1] == 't' && At(o, "_technique_")) return false;
            }
            return true;
        }

        Mesh TryMesh(string decl, long o)
        {
            if (o + 20 > N) return null;
            int stride = I32(o), prim = I32(o + 4), vc = I32(o + 8), ic = I32(o + 12), tc = I32(o + 16);
            if (prim != 4 || stride < 12 || stride > 512 || vc < 1 || tc < 1 || tc > 50000000 || ic != tc * 3) return null;
            var m = new Mesh { Index = Meshes.Count, Decl = decl, Stride = stride, VertexCount = vc, IndexCount = ic, VertexOffset = o + 20 };
            m.IndexOffset = m.VertexOffset + (long)vc * stride;
            Meshes.Add(m);
            int at = 0; var units = new List<int>(); var floats = new List<int>();
            string layout = decl.Substring(7); int sl = layout.IndexOf('/'); if (sl >= 0) layout = layout.Substring(0, sl);
            foreach (Match d in DeclItem.Matches(layout))
            {
                string k = d.Groups[1].Value; int c = d.Groups[4].Value == "" ? 1 : int.Parse(d.Groups[4].Value);
                if (d.Groups[3].Value == "f")
                {
                    if (c == 3 && (k == "n" || k == "t" || k == "bn" || k == "bi")) units.Add(at);
                    for (int f = 0; f < c; f++) floats.Add(at + 4 * f);
                }
                if (k == "bi" && c == 2 && d.Groups[3].Value == "s" && layout.Contains("bi0s2bw0f")) m.BoneAt = at;
                if (d.Groups[2].Value == "0") { if (k == "p") m.PosAt = at; else if (k == "n") m.NormalAt = at; else if (k == "tx") { m.UvAt = at; m.UvHalf = d.Groups[3].Value == "f16x"; } } else if (d.Groups[2].Value == "1" && k == "tx" && d.Groups[3].Value == "f" && d.Groups[4].Value == "2") m.Uv2At = at;
                at += c * (d.Groups[3].Value == "f" ? 4 : d.Groups[3].Value == "ub" ? 1 : 2);
            }
            if (at > stride || m.PosAt < 0) { m.PosAt = 0; m.NormalAt = m.UvAt = -1; } else { m.Units = units.ToArray(); m.Floats = floats.ToArray(); }
            m.Problem = CheckMesh(m);
            m.Intact = m.Problem == null;
            return m;
        }

        /// <summary>Start of the record behind a mesh whose length cannot be trusted.</summary>
        long NextRecord(Mesh m)
        {
            long end = Math.Min(N - 8, m.IndexOffset + 4L * m.IndexCount + 400);
            for (long i = m.VertexOffset + 64; i < end; i++)
            {
                if (P[i + 2] != 0 || P[i + 3] != 0 || P[i + 1] > 3 || P[i + 1] == 0 && P[i] < 8) continue;
                string s = Str(i, 8, 999); if (s == null || !RecordText(i + 4, s.Length)) continue;
                long e = P[i - 1] == 1 ? i - 1 : i; if (P[e - 1] == 1 && !s.StartsWith("/vdecl/", StringComparison.Ordinal)) e--;
                string tail = TailBefore(e); if (tail.Length > 4 && I32(e - 8 - tail.Length) == tail.Length) e -= 8 + tail.Length; else if (I32(e - 4) == 0) e -= 4;
                return e;
            }
            return -1;
        }

        /// <summary>Skins store their textures part by part (last part first), sorted by path inside each part.</summary>
        void NameSkin(List<Texture> pending)
        {
            if (Textures.All(t => t.Cut && t.Lost == 0)) { TextureByName.Clear(); foreach (var t in Textures) t.Name = null; pending.Clear(); pending.AddRange(Textures); }
            var names = new List<string>(); var seen = new HashSet<string>(TextureByName.Keys, StringComparer.Ordinal);
            foreach (var g in Enumerable.Reverse(Skin)) { var own = g.Paths.Where(seen.Add).ToList(); own.Sort(StringComparer.Ordinal); names.AddRange(own); }
            if (names.Count != pending.Count) return;
            for (int k = 0; k < names.Count; k++) { pending[k].Name = names[k]; TextureByName[names[k]] = pending[k]; }
            pending.Clear();
        }

        string CheckMesh(Mesh m)
        {
            long end = m.IndexOffset + 4L * m.IndexCount;
            if (end + 16 > N) return "data is cut off";
            uint* ix = (uint*)(P + m.IndexOffset);
            for (int k = 0; k < m.IndexCount; k++) if (ix[k] >= m.VertexCount) return "geometry is incomplete in the game file";
            m.Sphere = new[] { F32(end), F32(end + 4), F32(end + 8), F32(end + 12) };
            double r = m.Sphere[3];
            if (!(r >= 0) || r > 1e7) return "bounding volume is invalid";
            double lim = (r * 1.02 + 0.02) * (r * 1.02 + 0.02);
            byte* v = P + m.VertexOffset + m.PosAt;
            for (int k = 0; k < m.VertexCount; k++, v += m.Stride)
            {
                float* p = (float*)v;
                double dx = p[0] - m.Sphere[0], dy = p[1] - m.Sphere[1], dz = p[2] - m.Sphere[2];
                if (!(dx * dx + dy * dy + dz * dz <= lim)) return "some vertices are missing or damaged in the game file";
            }
            return null;
        }

        Model TryModel(long o, out long end)
        {
            end = 0;
            var m = new Model();
            if (!List(ref o, m.Materials) || m.Materials.Count == 0) return null;
            if (!List(ref o, m.Shapes) || m.Shapes.Count == 0) return null;
            while (o + 80 < N && P[o] == 1)
            {
                var n = new Node { M = new float[16] };
                for (int k = 0; k < 16; k++) n.M[k] = F32(o + 1 + 4 * k);
                // rounding leaves values such as 0.99999994 in car files
                if (!(Math.Abs(n.M[12]) + Math.Abs(n.M[13]) + Math.Abs(n.M[14]) + Math.Abs(n.M[15] - 1) < 1e-3)) return null;
                o += 65;
                n.Name = Str(o, 0, 500); if (n.Name == null || o + 20 + n.Name.Length > N) return null;
                o += 4 + n.Name.Length;
                n.Parent = I32(o); n.Child = I32(o + 4); n.Sibling = I32(o + 8); o += 12;
                m.Nodes.Add(n);
            }
            if (m.Nodes.Count == 0 || o >= N || P[o] != 0) return null;
            o++;
            while (o + 13 <= N && P[o] == 1)
            {
                var p = new Part { Shape = I32(o + 1), Node = I32(o + 5), Material = I32(o + 9) };
                if (p.Shape < 0 || p.Shape >= m.Shapes.Count || p.Node < 0 || p.Node >= m.Nodes.Count || p.Material < 0 || p.Material >= m.Materials.Count) return null;
                m.Parts.Add(p); o += 13;
            }
            end = o;
            return m;
        }

        bool List(ref long o, List<string> r)
        {
            while (o + 6 < N && P[o] == 1)
            {
                if (P[o + 1] != 1) return false;
                string s = Str(o + 2, 2, 999); if (s == null) return false;
                r.Add(s); o += 6 + s.Length;
            }
            if (o >= N || P[o] != 0) return false;
            o++;
            return true;
        }

        static void Assign(Mesh q, string name, Dictionary<string, Mesh> seen) { q.Name = name; seen[name] = q; }

        /// <summary>
        /// Unrelated shapes sit among the meshes and no names are stored: finds the one run whose vertex layouts
        /// suit the materials. Returns -1 when that is not clear, so nothing gets a doubtful name.
        /// </summary>
        int FitRun(Model m, List<Mesh> pending, List<string> fresh, Dictionary<string, Mesh> seen)
        {
            var known = new Dictionary<string, Dictionary<string, int>>(); var want = new Dictionary<string, Material>();
            foreach (var mo in Models.Concat(new[] { m }))
                foreach (var p in mo.Parts)
                {
                    var mat = FindMaterial(mo.Materials[p.Material]); if (mat == null || IsPass(mo.Materials[p.Material])) continue;
                    Mesh me; if (mo == m) want[mo.Shapes[p.Shape]] = mat;
                    if (!seen.TryGetValue(mo.Shapes[p.Shape], out me)) continue;
                    string key = Kind(mat); Dictionary<string, int> d; int c;
                    if (!known.TryGetValue(key, out d)) known[key] = d = new Dictionary<string, int>();
                    d.TryGetValue(me.Decl, out c); d[me.Decl] = c + 1;
                }
            int best = -1, top = -1, total = 0; bool tie = false;
            for (int e = 0; e + fresh.Count <= pending.Count; e++)
            {
                int ok = 0; total = 0;
                for (int i = 0; i < fresh.Count; i++)
                {
                    Material mat; if (!want.TryGetValue(fresh[i], out mat)) continue;
                    total++; Dictionary<string, int> d; string decl = pending[e + i].Decl;
                    if (known.TryGetValue(Kind(mat), out d) ? d.ContainsKey(decl) : (mat.NormalMap != null) == decl.Contains("t0f3bn") && fresh[i].StartsWith("/animation/", StringComparison.Ordinal) == decl.Contains("bw0f")) ok++;
                }
                if (ok > top) { top = ok; best = e; tie = false; } else if (ok == top) tie = true;
            }
            return total >= fresh.Count * 0.8 && total > 0 && !tie && top >= total * 0.95 ? best : -1;
        }
        static string Kind(Material m)
        {
            string n = m.Name.Substring(m.Name.LastIndexOf('/') + 1); int k = n.IndexOf("_texture_", StringComparison.Ordinal);
            return (k > 0 ? n.Substring(0, k) : n) + ":" + string.Join(",", m.Textures.Select(t => t.Param).OrderBy(x => x, StringComparer.Ordinal));
        }

        static int Ending(string a, string b)
        {
            int n = 0; while (n < a.Length && n < b.Length && a[a.Length - 1 - n] == b[b.Length - 1 - n]) n++;
            return n;
        }

        void AttachMeshes(Model m, List<Mesh> pending, Dictionary<string, Mesh> seen)
        {
            // Meshes without a full name are stored sorted by name, right before the first model that uses them.
            var fresh = m.Shapes.Where(s => !seen.ContainsKey(s)).Distinct().ToList();
            fresh.Sort(StringComparer.Ordinal);
            int n = pending.Count, k = fresh.Count;
            if (n == k) for (int i = 0; i < n; i++) Assign(pending[i], fresh[i], seen);
            else if (n > k && k > 0 && pending.All(x => x.NameTail.Length < 8))
            {
                int at = FitRun(m, pending, fresh, seen);
                if (at >= 0) for (int i = 0; i < k; i++) Assign(pending[at + i], fresh[i], seen);
            }
            else if (n > 0 && k > 0)
            {   // some are missing on either side: best order-preserving match of what is left of the names
                var score = new int[n + 1, k + 1];
                for (int i = n - 1; i >= 0; i--) for (int j = k - 1; j >= 0; j--)
                    {
                        int c = Ending(pending[i].NameTail, fresh[j]);
                        score[i, j] = Math.Max(Math.Max(score[i + 1, j], score[i, j + 1]), c >= 8 ? score[i + 1, j + 1] + c : 0);
                    }
                for (int i = 0, j = 0; i < n && j < k; )
                {
                    if (score[i, j] == score[i + 1, j]) i++;
                    else if (score[i, j] == score[i, j + 1]) j++;
                    else Assign(pending[i++], fresh[j++], seen);
                }
            }            pending.Clear();
            m.Meshes = m.Shapes.Select(s => { Mesh x; return seen.TryGetValue(s, out x) ? x : null; }).ToArray();
        }

        /// <summary>
        /// The engine draws every object again for shadows, velocity and depth. Those passes are stored as
        /// extra parts with materials "name_1", "name_2"...; keep one copy of the geometry.
        /// </summary>
        bool IsPass(string material)
        {
            if (passes.Contains(material)) return true;
            var x = PassName.Match(material);
            return x.Success && Materials.ContainsKey(x.Groups[1].Value);
        }

        void DropPasses(Model m)
        {
            // shapes that store nothing but positions are invisible shadow and depth copies
            var visible = m.Parts.Where(p => m.Meshes[p.Shape] == null || m.Meshes[p.Shape].UvAt >= 0 || m.Meshes[p.Shape].NormalAt >= 0).ToList();
            if (visible.Any(p => m.Meshes[p.Shape] != null))
            {
                foreach (var p in m.Parts) { var me = m.Meshes[p.Shape]; if (me != null && me.UvAt < 0 && me.NormalAt < 0) me.Helper = true; }
                m.Parts = visible;
            }
            var main = new HashSet<long>();
            foreach (var p in m.Parts) if (!IsPass(m.Materials[p.Material])) main.Add((long)p.Shape << 32 | (uint)p.Node);
            m.Parts = m.Parts.Where(p => !IsPass(m.Materials[p.Material]) || main.Add((long)p.Shape << 32 | (uint)p.Node)).ToList();
        }
        void Finish()
        {
            foreach (var m in Models) DropPasses(m);
            string place = Path.ToLowerInvariant(); if (place.Contains("\\car_models\\") || place.Contains("car_template")) foreach (var m in Materials.Values) m.CarLook();
            foreach (var m in Materials.Values) foreach (var r in m.Textures) if (r.Param.Contains("normal")) normalNames.Add(r.Path);
            foreach (string n in TextureByName.Keys) if (BaseName(n).EndsWith("_n", StringComparison.Ordinal)) normalNames.Add(n);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in Textures)
            {
                string b = t.Name == null ? "texture_" + t.Index.ToString("0000") : Safe(BaseName(t.Name));
                t.FileName = Unique(used, b);
            }
            used.Clear();
            foreach (var m in Models)
            {
                m.Name = ModelName(m);
                m.FileName = Unique(used, Safe(m.Name));
            }
            SettleRate(); if (rawOpen) return; HealAll(); if (Environment.GetEnvironmentVariable("NOSTRAIGHT") == null) Straighten(); if (Environment.GetEnvironmentVariable("NOWHEELS") == null) try { WholeWheels(); } catch (Exception) { } if (Environment.GetEnvironmentVariable("NOSTRAPS") == null) try { Straps(); } catch (Exception) { } if (Environment.GetEnvironmentVariable("NOQUADS") == null) try { Quads(); } catch (Exception) { } if (Environment.GetEnvironmentVariable("NORESCUE") == null) try { Rescue(); } catch (Exception) { } try { Compare(); } catch (Exception) { } if (oldWay) return; PoseDrivers(); SplitLevels(); try { Seats(); } catch (Exception) { } try { Sweep(); } catch (Exception) { } try { StandIns(false); } catch (Exception) { } try { Glasses(); NetStrap(); } catch (Exception) { } var kept = Before(); if (Environment.GetEnvironmentVariable("NOPATCH") == null) try { Patches(); } catch (Exception) { } if (Environment.GetEnvironmentVariable("NOSPIKE") == null) try { Spikes(); } catch (Exception) { } if (Environment.GetEnvironmentVariable("NOMEND") == null) MendAll(); if (!noKnit) try { Wipers(); } catch (Exception e) { if (Cover.Log != null) Cover.Log("wipers " + e); } Refill(); try { StandIns(true); } catch (Exception) { } if (!noKnit) try { Revive(); } catch (Exception) { } if (plain != null) { plain.Dispose(); plain = null; } CloseHoles(); Smears(kept); Floating(); if (Environment.GetEnvironmentVariable("NONEEDLE") == null) foreach (var m in Meshes) try { Needles(m); Bridge(m); } catch (InvalidOperationException) { } if (!noKnit) try { MisreadEnd(); } catch (Exception) { } boxes.Clear();
            foreach (var mo in Models) foreach (var p in mo.Parts) { var me = mo.Meshes[p.Shape]; if (me == null || me.Uv2At < 0) continue; var mat = FindMaterial(mo.Materials[p.Material]); if (mat != null && mat.Overview != null) { me.UvAt = me.Uv2At; me.UvHalf = false; } }
        }

        static string BaseName(string s)
        {
            s = s.Substring(s.LastIndexOf('/') + 1);
            int d = s.LastIndexOf('.');
            return d > 0 ? s.Substring(0, d) : s;
        }

        static string ModelName(Model m)
        {
            string s = m.Materials[0];
            int k = s.IndexOf("/one_model", StringComparison.Ordinal);
            if (k > 0) s = s.Substring(0, k);
            else { k = s.LastIndexOf('/'); if (k > 0) s = s.Substring(0, k); }
            var bits = s.Trim('/').Split('/');
            return string.Join("_", bits.Skip(Math.Max(0, bits.Length - 2)));
        }

        static string Unique(HashSet<string> used, string b)
        {
            string r = b; int n = 2;
            while (!used.Add(r)) r = b + "_" + n++;
            return r;
        }

        public static string Safe(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s) sb.Append(c < 32 || c > 126 || "\\/:*?\"<>|".IndexOf(c) >= 0 ? '_' : c);
            string r = sb.ToString().Trim(' ', '.');
            if (r.Length > 90) r = r.Substring(0, 90);
            if (r.Length == 0) r = "unnamed";
            if (Regex.IsMatch(r, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase)) r = "_" + r;
            return r;
        }

        /// <summary>Material by name; a part that only lists an extra pass "name_3" uses the surface of "name".</summary>
        public Material FindMaterial(string name)
        {
            Material m;
            if (Materials.TryGetValue(name, out m)) return m;
            var x = PassName.Match(name);
            if (x.Success && Materials.TryGetValue(x.Groups[1].Value, out m)) return m; foreach (var a in joined) if ((m = a.FindMaterial(name)) != null) return m; return null;
        }

        /// <summary>Pixels of a texture; normal maps packed as alpha + green are rebuilt as ordinary RGB normals.</summary>
        public byte[] Pixels(Texture t, int mip, out int w, out int h)
        {
            if (t.From != null && t.From != this) return t.From.Pixels(t, mip, out w, out h);
            byte[] own = Rebuilt(t);
            byte[] px = t.Info.Decode((o, n) => { if (own == null) return Data.Slice(t.Offset + o, n); var r = new byte[n]; Buffer.BlockCopy(own, (int)o, r, 0, n); return r; }, mip, out w, out h);
            if (t.Info.Format != "DXT5" || t.Name == null || !normalNames.Contains(t.Name)) return px;
            int step = Math.Max(1, w * h / 4096) * 4;
            for (int i = 0; i < px.Length; i += step) if (px[i] < 230 || px[i + 2] < 230) return px;
            for (int i = 0; i < px.Length; i += 4)
            {
                double x = px[i + 3] / 127.5 - 1, y = px[i + 1] / 127.5 - 1;      // green already points up, as in glTF and Blender
                px[i + 2] = px[i + 3]; px[i + 3] = 255;
                px[i] = (byte)(127.5 + 127.5 * Math.Sqrt(Math.Max(0, 1 - x * x - y * y)));
            }
            return px;
        }

        public Texture FindTexture(string path)
        {
            Texture t;
            return path != null && TextureByName.TryGetValue(path, out t) ? t : null;
        }
    }
}
