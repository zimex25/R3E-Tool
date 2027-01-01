// Writers: DDS / PNG textures, GLB and OBJ models, text report.
using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace R3E
{
    public sealed class ExportOptions
    {
        public bool Png = true, Dds = false, Fbx = true, Glb = false, Obj = false;
        public bool AnyModel { get { return Fbx || Glb || Obj; } }
        public string OutDir;
        public string Skin;         // livery for cars: null = the first one, "none", or a name
        public Action<string> Log = s => { };
        public Action<int, int> Progress = (a, b) => { };
        public CancellationToken Cancel = CancellationToken.None;
    }

    public sealed class ExportResult
    {
        public int Textures, TexturesSkipped, TexturesRebuilt, Models, MeshesSkipped, MeshesRepaired, Failed;
        public string Folder;
        public override string ToString()
        {
            string s = Textures + " textures" + (TexturesRebuilt > 0 ? " (" + TexturesRebuilt + " rebuilt)" : "") + ", " + Models + " model files" + (MeshesRepaired > 0 ? " (" + MeshesRepaired + " meshes repaired)" : "");
            if (TexturesSkipped > 0) s += ", " + TexturesSkipped + " unreadable textures skipped";
            if (MeshesSkipped > 0) s += ", " + MeshesSkipped + " unreadable meshes skipped";
            if (Failed > 0) s += ", " + Failed + " FAILED";
            return s;
        }
    }

    public unsafe static partial class Exporter
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string F(float v) { return float.IsNaN(v) || float.IsInfinity(v) ? "0" : v.ToString("R", Inv); }

        /// <summary>Folder for one archive: keeps car and skin archives with equal file names apart.</summary>
        public static string FolderFor(string archive, string outDir)
        {
            string name = Path.GetFileName(archive);
            foreach (string e in new[] { ".public", ".kluns" }) if (name.EndsWith(e, StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - e.Length);
            string dir = Path.GetDirectoryName(Path.GetFullPath(archive)) ?? "";
            int k = dir.IndexOf("\\TargetData\\Pc\\base", StringComparison.OrdinalIgnoreCase);
            string rel = k < 0 ? "" : dir.Substring(k + 19).Trim('\\');
            return Path.Combine(outDir, rel, Archive.Safe(name));
        }

        /// <summary>The folder for this archive with the livery it wears, so that several liveries can be kept side by side.</summary>
        static string FolderFor(Archive a, string outDir) { string f = FolderFor(a.Path, outDir); return a.SkinName == null ? f : Path.Combine(f, "livery_" + Archive.Safe(a.SkinName)); }

        /// <summary>Picks the livery file for a car: null = first, otherwise by name. Returns null when there is none.</summary>
        public static string ChooseSkin(string archive, string want)
        {
            if ("none".Equals(want, StringComparison.OrdinalIgnoreCase)) return null;
            var all = Archive.SkinFiles(archive); if (want == null || all.Count == 0) return all.FirstOrDefault();
            string hit = all.FirstOrDefault(f => Archive.SkinTitle(f).Equals(want, StringComparison.OrdinalIgnoreCase));
            if (hit == null) throw new FileNotFoundException("This car has no livery \"" + want + "\". Available: " + string.Join(", ", all.Select(Archive.SkinTitle)));
            return hit;
        }

        public static void GuardOutput(string archive, string outDir)
        {
            string a = Path.GetFullPath(archive), o = Path.GetFullPath(outDir).TrimEnd('\\') + "\\";
            int k = a.IndexOf("\\TargetData\\", StringComparison.OrdinalIgnoreCase);
            if (k > 0 && o.StartsWith(a.Substring(0, k) + "\\", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Choose an output folder outside the game folder, so game files can never be changed.");
        }

        public static ExportResult ExportAll(Archive a, ExportOptions o) 
        {
            if (a.SkinName == null) { string s = ChooseSkin(a.Path, o.Skin); if (s != null) { a.UseSkin(s); o.Log("Livery: " + a.SkinName); } }
            if (a.WheelNote != null) o.Log("Wheels: " + a.WheelNote);
            return Export(a, a.Textures, a.Models, true, o);
        }

        public static ExportResult Export(Archive a, IEnumerable<Texture> textures, IEnumerable<Model> models, bool everything, ExportOptions o)
        {
            GuardOutput(a.Path, o.OutDir);
            var res = new ExportResult { Folder = FolderFor(a, o.OutDir) };
            Directory.CreateDirectory(res.Folder);
            var modelList = o.AnyModel ? models.ToList() : new List<Model>();
            var tex = new HashSet<Texture>(o.Png || o.Dds ? textures : new Texture[0]);
            // a model is useless without its textures
            if (!everything && (o.Png || o.Dds))
                foreach (var m in modelList) foreach (var t in TexturesOf(a, m)) tex.Add(t);
            // Windows refuses paths of 260 characters or more: in a deep output folder, long texture names are shortened
            // (the start of the name stays, a short code from the full name keeps it unique); the models use the new name
            int room = Math.Max(24, 259 - Path.Combine(res.Folder, "textures").Length - 1 - 40);
            foreach (var t in a.Textures)
            {
                if (t.FileName == null || t.FileName.Length <= room) continue; uint h = 2166136261; foreach (char c in t.FileName) h = (h ^ c) * 16777619;
                t.FileName = t.FileName.Substring(0, room - 9) + "_" + h.ToString("x8");
            }
            var pics = new Pictures(a, modelList, o.Png, o.Dds) { Old = Path.Combine(res.Folder, "textures") };
            var good = tex.Where(t => t.Intact).ToList();
            res.TexturesSkipped = tex.Count - good.Count;
            int total = good.Count + modelList.Count, done = 0;
            object gate = new object();
            if (good.Count > 0) Directory.CreateDirectory(Path.Combine(res.Folder, "textures"));
            var po = new ParallelOptions { MaxDegreeOfParallelism = Limits.Threads, CancellationToken = o.Cancel };
            Parallel.ForEach(good, po, t =>
            {
                string err = null; if (t.Cut) o.Log("Rebuilding " + t.FileName + " ...");
                try { ZeroFill.While(() => o.Cancel.IsCancellationRequested, () => pics.Write(t, Path.Combine(res.Folder, "textures"))); }
                catch (OperationCanceledException) { return; }       // the loop itself reports the stop
                catch (Exception e) { err = e.Message; }
                if (everything) a.Forget(t);
                lock (gate)
                {
                    if (err == null) { res.Textures++; if (t.Cut) res.TexturesRebuilt++; } else { res.Failed++; o.Log("FAILED texture " + t.FileName + ": " + err); }
                    o.Progress(++done, total);
                }
            });
            var placed = new HashSet<Mesh>();
            foreach (var m in modelList)
            {
                o.Cancel.ThrowIfCancellationRequested();
                try { if (WriteModel(a, m, res.Folder, pics, o)) res.Models++; }
                catch (Exception e) { res.Failed++; o.Log("FAILED model " + m.FileName + ": " + e.Message); }
                o.Progress(++done, total);
            }
            foreach (var m in a.Models) foreach (var p in m.Parts) if (m.Meshes[p.Shape] != null) placed.Add(m.Meshes[p.Shape]);
            if (everything && o.AnyModel)
            {
                res.MeshesSkipped = a.Meshes.Count(m => !m.Intact && !m.Helper); res.MeshesRepaired = a.Meshes.Count(m => m.Intact && m.Gaps > 0);
                var loose = Loose(a, placed);
                if (loose != null && WriteModel(a, loose, res.Folder, pics, o)) { res.Models++; o.Log(loose.Parts.Count + " meshes have no placement data and went to " + loose.FileName); }
            }
            if (modelList.Count > 0) WriteMaterials(a, modelList, pics, res.Folder); if (everything) WriteReport(a, res);
            return res;
        }

        public static Model Loose(Archive a, HashSet<Mesh> placed)
        {
            var rest = a.Meshes.Where(x => x.Intact && !x.Helper && !(x.Note ?? "").Contains("shown as the whole") && !placed.Contains(x)).ToList();
            if (rest.Count == 0) return null;
            var m = new Model { Name = "meshes_without_placement", FileName = "meshes_without_placement", Meshes = rest.ToArray() };
            m.Materials.Add("unknown_material");
            for (int i = 0; i < rest.Count; i++)
            {
                string n = rest[i].Name == null ? "mesh_" + rest[i].Index.ToString("0000") : rest[i].Name;
                m.Shapes.Add(n);
                m.Nodes.Add(new Node { Name = n, Parent = -1, Child = -1, Sibling = -1, M = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 } });
                m.Parts.Add(new Part { Shape = i, Node = i, Material = 0 });
            }
            return m;
        }

        static IEnumerable<Texture> TexturesOf(Archive a, Model m)
        {
            foreach (string n in m.Materials)
            {
                Material mat;
                if ((mat = a.FindMaterial(n)) == null) continue;
                foreach (var r in mat.Textures) { var t = a.FindTexture(r.Path); if (t != null) yield return t; }
            }
        }

        static bool WriteModel(Archive a, Model m, string dir, Pictures pics, ExportOptions o)
        {
            if (!m.Parts.Any(p => m.Meshes[p.Shape] != null && m.Meshes[p.Shape].Intact)) { o.Log("No complete geometry in " + m.FileName + ", skipped"); return false; }
            string d = dir;         // next to the "textures" folder: links that go up a folder are refused by some programs
            if (o.Fbx) WriteFbx(a, m, Path.Combine(d, m.FileName + ".fbx"), pics, o);
            if (o.Glb) WriteGlb(a, m, Path.Combine(d, m.FileName + ".glb"), pics);
            if (o.Obj) WriteObj(a, m, Path.Combine(d, m.FileName + ".obj"), pics, o);
            return true;
        }

        static string Esc(string s)
        {
            var b = new StringBuilder("\"");
            foreach (char c in s) { if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c < 32) b.Append(' '); else if (c > 126) b.AppendFormat("\\u{0:x4}", (int)c); else b.Append(c); }
            return b.Append('"').ToString();
        }
        static string Short(string s) { int k = s.LastIndexOf('/'); return k < 0 ? s : s.Substring(k + 1); }

        sealed class Geo { public Mesh M; public long Off; public int First; public Joined J; }

        /// <summary>
        /// Points of a part joined as far as the GLB format allows: one point for all corners with the same place, direction and texture place.
        /// Directions that differ a little at one place are made equal, so that programs can also join the points along the seams of the texture.
        /// </summary>
        sealed class Joined
        {
            public float[] Pos, Nor, Uv; public int[] Index; public int Count;
            public Joined(Archive a, Mesh m)
            {
                var s = new Surface(a, m); int n = s.Corner.Count; Index = new int[n]; byte* v = a.VertexData(m); bool hasN = m.NormalAt >= 0, hasT = m.UvAt >= 0; var pos = new List<float>(); var nor = new List<float>(); var uv = new List<float>();
                var dir = new Vec[n]; var at = new List<int>[s.First.Count]; for (int i = 0; i < n; i++) { if (at[s.Corner[i]] == null) at[s.Corner[i]] = new List<int>(6); at[s.Corner[i]].Add(i); if (!hasN) continue; float* f = (float*)(v + (long)s.Source[i] * m.Stride + m.NormalAt); var d = new Vec(f[0], f[1], f[2]); float l = d.Length; dir[i] = l > 1e-6f && l < 1e6f ? new Vec(d.X / l, d.Y / l, d.Z / l) : new Vec(0, 1, 0); }
                for (int q = 0; q < at.Length; q++)
                {
                    var l = at[q]; if (l == null) continue; var first = new List<Vec>(); var sum = new List<Vec>(); var group = new int[l.Count];
                    for (int k = 0; k < l.Count; k++) { int g = -1; if (!hasN) g = first.Count > 0 ? 0 : -1; else for (int e = 0; e < first.Count && g < 0; e++) if (Vec.Dot(first[e], dir[l[k]]) > 0.94f) g = e; if (g < 0) { g = first.Count; first.Add(dir[l[k]]); sum.Add(new Vec(0, 0, 0)); } sum[g] = sum[g] + dir[l[k]]; group[k] = g; }
                    var made = new List<KeyValuePair<int, int>>(); float* p = (float*)(v + (long)s.First[q] * m.Stride + m.PosAt);
                    for (int k = 0; k < l.Count; k++)
                    {
                        float tu = 0, tv = 0; if (hasT) { m.Uv(v + (long)s.Source[l[k]] * m.Stride, out tu, out tv); tu = Fin(tu); tv = Fin(tv); } int to = -1;
                        foreach (var z in made) if (z.Key == group[k] && (!hasT || Math.Abs(uv[2 * z.Value] - tu) < 1e-5f && Math.Abs(uv[2 * z.Value + 1] - tv) < 1e-5f)) { to = z.Value; break; }
                        if (to < 0) { to = Count++; made.Add(new KeyValuePair<int, int>(group[k], to)); pos.Add(p[0]); pos.Add(p[1]); pos.Add(p[2]); if (hasN) { var d = sum[group[k]]; float len = d.Length; if (!(len > 1e-6f)) { d = first[group[k]]; len = 1; } nor.Add(d.X / len); nor.Add(d.Y / len); nor.Add(d.Z / len); } if (hasT) { uv.Add(tu); uv.Add(tv); } }
                        Index[l[k]] = to;
                    }
                }
                Pos = pos.ToArray(); Nor = nor.ToArray(); Uv = uv.ToArray();
            }
        }

        // Game space is right-handed, Y up, with counter-clockwise front faces: the same as glTF and OBJ.
        static void WriteGlb(Archive a, Model m, string path, Pictures pics)
        {
            var geos = new List<Geo>(); var geoOf = new Dictionary<Mesh, Geo>();
            var acc = new List<string>(); var views = new List<string>(); long bin = 0;
            foreach (var p in m.Parts)
            {
                var me = m.Meshes[p.Shape];
                if (me == null || !me.Intact || geoOf.ContainsKey(me)) continue;
                var joined = new Joined(a, me); if (joined.Count == 0) continue; int points = joined.Count, corners = joined.Index.Length; var g = new Geo { M = me, Off = bin, First = acc.Count, J = joined }; geos.Add(g); geoOf[me] = g;
                float* mn = stackalloc float[3], mx = stackalloc float[3];
                for (int k = 0; k < 3; k++) { mn[k] = float.MaxValue; mx[k] = float.MinValue; }
                for (int i = 0; i < points; i++)
                {
                    for (int k = 0; k < 3; k++) { float q = joined.Pos[3 * i + k]; if (q < mn[k]) mn[k] = q; if (q > mx[k]) mx[k] = q; }
                }
                Action<long, int, int, string> add = (bytes, target, type, extra) =>
                {
                    views.Add("{\"buffer\":0,\"byteOffset\":" + bin + ",\"byteLength\":" + bytes + ",\"target\":" + target + "}");
                    acc.Add("{\"bufferView\":" + (views.Count - 1) + ",\"componentType\":" + type + "," + extra + "}");
                    bin += bytes;
                };
                string box = "\"count\":" + points + ",\"type\":\"VEC3\",\"min\":[" + F(mn[0]) + "," + F(mn[1]) + "," + F(mn[2]) + "],\"max\":[" + F(mx[0]) + "," + F(mx[1]) + "," + F(mx[2]) + "]";
                add(12L * points, 34962, 5126, box);
                add(4L * corners, 34963, 5125, "\"count\":" + corners + ",\"type\":\"SCALAR\"");
                if (me.NormalAt >= 0) add(12L * points, 34962, 5126, "\"count\":" + points + ",\"type\":\"VEC3\"");
                if (me.UvAt >= 0) add(8L * points, 34962, 5126, "\"count\":" + points + ",\"type\":\"VEC2\"");
            }
            if (bin > uint.MaxValue - (64 << 20)) throw new InvalidDataException("Model is too large for one GLB file");

            var images = new List<string>(); var imageOf = new Dictionary<string, int>(); var mats = new List<string>(); var matOf = new Dictionary<int, int>();
            Func<string, int> image = file =>
            {
                if (file == null || !file.EndsWith(".png")) return -1; int ix; if (imageOf.TryGetValue(file, out ix)) return ix;
                images.Add("{\"uri\":" + Esc("textures/" + Uri.EscapeDataString(file.Substring(9))) + "}"); return imageOf[file] = images.Count - 1;
            };
            var meshes = new List<string>(); var meshOf = new Dictionary<string, int>(); var nodes = new List<string>();
            foreach (var p in m.Parts)
            {
                Geo g; var me = m.Meshes[p.Shape];
                if (me == null || !geoOf.TryGetValue(me, out g)) continue;
                int mi;
                if (!matOf.TryGetValue(p.Material, out mi))
                {
                    var look = pics.Of(m.Materials[p.Material]); int c = image(look.Color), n = image(look.Normal), e = image(look.Emissive), ro = image(look.Rough);
                    string js = "{\"name\":" + Esc(look.Name) + ",\"pbrMetallicRoughness\":{\"metallicFactor\":0,\"roughnessFactor\":" + (ro >= 0 ? "1,\"metallicRoughnessTexture\":{\"index\":" + ro + "}" : "0.8");
                    js += c >= 0 ? ",\"baseColorTexture\":{\"index\":" + c + "}}" : look.Soft ? ",\"baseColorFactor\":[0.1,0.1,0.12,0.35]}" : ",\"baseColorFactor\":[0.6,0.6,0.6,1]}";
                    if (n >= 0) js += ",\"normalTexture\":{\"index\":" + n + "}"; if (e >= 0) js += ",\"emissiveTexture\":{\"index\":" + e + "},\"emissiveFactor\":[1,1,1]";
                    if (look.Soft) js += ",\"alphaMode\":\"BLEND\"" + (e >= 0 ? ",\"doubleSided\":true" : ""); else if (look.Cut) js += ",\"alphaMode\":\"MASK\",\"alphaCutoff\":0.4,\"doubleSided\":true";
                    js += "}"; mi = mats.IndexOf(js); if (mi < 0) { mats.Add(js); mi = mats.Count - 1; } matOf[p.Material] = mi;
                }
                string key = me.Index + ":" + mi; int gi;
                if (!meshOf.TryGetValue(key, out gi))
                {
                    int at = g.First + 2; string attr = "\"POSITION\":" + g.First;
                    if (me.NormalAt >= 0) attr += ",\"NORMAL\":" + at++;
                    if (me.UvAt >= 0) attr += ",\"TEXCOORD_0\":" + at++;
                    meshes.Add("{\"name\":" + Esc(Short(m.Shapes[p.Shape])) + ",\"primitives\":[{\"attributes\":{" + attr + "},\"indices\":" + (g.First + 1) + ",\"material\":" + mi + "}]}");
                    meshOf[key] = gi = meshes.Count - 1;
                }
                float[] w = m.World(p.Node);
                var col = new StringBuilder();
                for (int c = 0; c < 4; c++) for (int r = 0; r < 4; r++)
                    {
                        float q = w[r * 4 + c];
                        if (col.Length > 0) col.Append(','); col.Append(q == 0 ? "0" : F(q));
                    }
                nodes.Add("{\"name\":" + Esc(Short(m.Shapes[p.Shape])) + ",\"mesh\":" + gi + ",\"matrix\":[" + col + "]}");
            }
            var j = new StringBuilder("{\"asset\":{\"version\":\"2.0\",\"generator\":\"R3E Tool\"},\"scene\":0,\"scenes\":[{\"nodes\":[");
            j.Append(string.Join(",", Enumerable.Range(0, nodes.Count))).Append("]}],\"nodes\":[").Append(string.Join(",", nodes));
            j.Append("],\"meshes\":[").Append(string.Join(",", meshes)).Append("],\"materials\":[").Append(string.Join(",", mats));
            j.Append("],\"accessors\":[").Append(string.Join(",", acc)).Append("],\"bufferViews\":[").Append(string.Join(",", views)).Append("]");
            if (images.Count > 0)
            {
                j.Append(",\"samplers\":[{\"magFilter\":9729,\"minFilter\":9987,\"wrapS\":10497,\"wrapT\":10497}],\"images\":[").Append(string.Join(",", images));
                j.Append("],\"textures\":[").Append(string.Join(",", Enumerable.Range(0, images.Count).Select(i => "{\"sampler\":0,\"source\":" + i + "}"))).Append("]");
            }
            j.Append(",\"buffers\":[{\"byteLength\":" + bin + "}]}");
            while (j.Length % 4 != 0) j.Append(' ');
            byte[] json = Encoding.ASCII.GetBytes(j.ToString());
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(0x46546C67); bw.Write(2); bw.Write((uint)(28 + json.Length + bin));
                bw.Write(json.Length); bw.Write(0x4E4F534A); bw.Write(json);
                bw.Write((uint)bin); bw.Write(0x004E4942);
                foreach (var g in geos)
                {
                    foreach (float f in g.J.Pos) bw.Write(f); foreach (int i in g.J.Index) bw.Write(i); foreach (float f in g.J.Nor) bw.Write(f); foreach (float f in g.J.Uv) bw.Write(f);
                }
            }
        }
        static float Fin(float f) { return float.IsNaN(f) || float.IsInfinity(f) ? 0 : f; }

        static void WriteObj(Archive a, Model m, string path, Pictures pics, ExportOptions o)
        {
            string mtl = Path.ChangeExtension(path, ".mtl");
            var matName = new Dictionary<int, string>(); var used = new HashSet<string>(); var same = new Dictionary<string, string>();
            using (var w = new StreamWriter(mtl, false, new UTF8Encoding(false)))
                foreach (int k in m.Parts.Select(p => p.Material).Distinct())
                {
                    var look = pics.Of(m.Materials[k]); string n; if (same.TryGetValue(look.Key, out n)) { matName[k] = n; continue; } n = look.Name.Replace(' ', '_'); string b = n; int c = 2; while (!used.Add(n)) n = b + "_" + c++; matName[k] = same[look.Key] = n;
                    w.WriteLine("newmtl " + n); w.WriteLine(look.Glass ? "Kd 0.1 0.1 0.12" : "Kd 0.8 0.8 0.8"); w.WriteLine(look.Shine != null ? "Ks 0.5 0.5 0.5" : "Ks 0.1 0.1 0.1"); w.WriteLine("Ns 20"); if (look.Glass) w.WriteLine("d 0.35"); if (look.Emissive != null) w.WriteLine("Ke 1 1 1");
                    if (look.Color != null) w.WriteLine("map_Kd " + look.Color); if (look.Opacity != null) w.WriteLine("map_d " + look.Opacity); if (look.Emissive != null) w.WriteLine("map_Ke " + look.Emissive); if (look.Normal != null) w.WriteLine("norm " + look.Normal); if (look.Shine != null) w.WriteLine("map_Ks " + look.Shine); if (look.Rough != null) w.WriteLine("map_Pr " + look.Rough);
                    w.WriteLine();
                }
            using (var w = new StreamWriter(path, false, new UTF8Encoding(false), 1 << 20))
            {
                w.WriteLine("# exported by R3E Tool"); w.WriteLine("mtllib " + Path.GetFileName(mtl));
                long vb = 1, tb = 1, nb = 1; int num = 0;
                foreach (var p in m.Parts)
                {
                    o.Cancel.ThrowIfCancellationRequested();
                    var me = m.Meshes[p.Shape]; if (me == null || !me.Intact) continue;
                    float[] x = m.World(p.Node);
                    w.WriteLine("o " + Short(m.Shapes[p.Shape]).Replace(' ', '_') + "_" + num++);
                    byte* v = a.VertexData(me);
                    var s = new Surface(a, me);
                    foreach (int i in s.First)
                    {
                        float* f = (float*)(v + (long)i * me.Stride + me.PosAt);
                        w.WriteLine("v " + F(x[0] * f[0] + x[1] * f[1] + x[2] * f[2] + x[3]) + " " + F(x[4] * f[0] + x[5] * f[1] + x[6] * f[2] + x[7]) + " " + F(x[8] * f[0] + x[9] * f[1] + x[10] * f[2] + x[11]));
                    }
                    var num2 = new Dictionary<int, int>(); foreach (int i in s.Source) if (!num2.ContainsKey(i)) num2[i] = num2.Count;
                    if (me.UvAt >= 0) foreach (int i in num2.Keys) { float tu, tv; me.Uv(v + (long)i * me.Stride, out tu, out tv); w.WriteLine("vt " + F(Fin(tu)) + " " + F(Fin(1 - tv))); }
                    if (me.NormalAt >= 0) foreach (int i in num2.Keys)
                        {
                            float* f = (float*)(v + (long)i * me.Stride + me.NormalAt); double X = x[0] * f[0] + x[1] * f[1] + x[2] * f[2], Y = x[4] * f[0] + x[5] * f[1] + x[6] * f[2], Z = x[8] * f[0] + x[9] * f[1] + x[10] * f[2], l = Math.Sqrt(X * X + Y * Y + Z * Z); if (!(l > 1e-6) || l > 1e6) { X = Z = 0; Y = l = 1; }
                            w.WriteLine("vn " + F((float)(X / l)) + " " + F((float)(Y / l)) + " " + F((float)(Z / l)));
                        }
                    w.WriteLine("usemtl " + matName[p.Material]);
                    for (int i = 0; i + 2 < s.Corner.Count; i += 3)
                    {
                        w.Write("f");
                        for (int k = 0; k < 3; k++)
                        {
                            int q = num2[s.Source[i + k]]; w.Write(" " + (vb + s.Corner[i + k]));
                            if (me.UvAt >= 0 || me.NormalAt >= 0) w.Write("/" + (me.UvAt >= 0 ? (tb + q).ToString(Inv) : "")); if (me.NormalAt >= 0) w.Write("/" + (nb + q));
                        }
                        w.WriteLine();
                    }
                    vb += s.First.Count; if (me.UvAt >= 0) tb += num2.Count; if (me.NormalAt >= 0) nb += num2.Count;
                }
            }
        }

        /// <summary>Every material with the pictures it uses and the parts it is on.</summary>
        static void WriteMaterials(Archive a, List<Model> models, Pictures pics, string dir)
        {
            using (var w = new StreamWriter(Path.Combine(dir, "materials.txt"), false, new UTF8Encoding(false)))
                foreach (var m in models)
                {
                    w.WriteLine(m.FileName); w.WriteLine();
                    foreach (var g in m.Parts.Where(p => m.Meshes[p.Shape] != null && m.Meshes[p.Shape].Intact).GroupBy(p => pics.Of(m.Materials[p.Material]).Key))
                    {
                        string full = m.Materials[g.First().Material]; var look = pics.Of(full); var mat = a.FindMaterial(full); w.WriteLine("  " + look.Name + (look.Glass ? "   (glass, no picture)" : look.Soft ? "   (see-through)" : look.Cut ? "   (cut out)" : ""));
                        if (mat != null) foreach (var r in mat.Textures) { var t = a.FindTexture(r.Path); w.WriteLine("      " + r.Param + " = " + (t == null ? r.Path + "   (not in this file)" : t.FileName)); }
                        w.WriteLine("      parts: " + string.Join(", ", g.Select(p => Short(m.Shapes[p.Shape])).Distinct())); w.WriteLine();
                    }
                }
        }

        public static void WriteReport(Archive a, ExportResult r)
        {
            using (var w = new StreamWriter(Path.Combine(r.Folder, "contents.txt"), false, new UTF8Encoding(false)))
            {
                w.WriteLine(Path.GetFileName(a.Path)); w.WriteLine(r); w.WriteLine();
                w.WriteLine("TEXTURES  (file | size | format | original path | status)");
                foreach (var t in a.Textures)
                    w.WriteLine("  " + t.FileName + " | " + (t.Info == null ? "?" : t.Info.Width + "x" + t.Info.Height + " | " + t.Info.Format) + " | " + (t.Name ?? "(name not stored)") + " | " + t.Status);
                w.WriteLine(); w.WriteLine("MODELS");
                foreach (var m in a.Models) w.WriteLine("  " + m.FileName + " | " + m.Parts.Count + " parts | " + m.Shapes.Count + " meshes | " + m.Materials.Count + " materials");
                var bad = a.Meshes.Where(m => !m.Intact && !m.Helper).ToList();
                if (bad.Count > 0) { w.WriteLine(); w.WriteLine("UNREADABLE MESHES (not exported)"); foreach (var m in bad) w.WriteLine("  mesh_" + m.Index.ToString("0000") + " " + m.Name + " | " + m.Problem); }
                var fixedUp = a.Meshes.Where(m => m.Intact && m.Gaps > 0).ToList();
                if (fixedUp.Count > 0) { w.WriteLine(); w.WriteLine("REPAIRED MESHES (estimated = the missing points were calculated from their neighbours)"); foreach (var m in fixedUp) w.WriteLine("  mesh_" + m.Index.ToString("0000") + " " + m.Name + " | " + m.Note); }
            }
        }
    }
}
