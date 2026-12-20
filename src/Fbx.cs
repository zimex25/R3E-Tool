// Binary FBX 7.4: metres, Y up, one connected surface per part, the game's own directions per corner.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace R3E
{
    /// <summary>One record of an FBX file: a name, values and records inside it.</summary>
    sealed class Fbx
    {
        readonly string name; readonly List<object> values = new List<object>(); readonly List<Fbx> inner = new List<Fbx>();
        public Fbx(string name, params object[] v) { this.name = name; values.AddRange(v); }
        public Fbx Add(string n, params object[] v) { var f = new Fbx(n, v); inner.Add(f); return f; }
        public Fbx Set(string n, params object[] v) { Add(n, v); return this; }
        /// <summary>A named property (record "P").</summary>
        public Fbx P(string n, string type, string label, string flags, params object[] v) { var all = new List<object> { n, type, label, flags }; all.AddRange(v); Add("P", all.ToArray()); return this; }

        static void Text(BinaryWriter w, string s) { byte[] b = Encoding.UTF8.GetBytes(s); w.Write((byte)'S'); w.Write(b.Length); w.Write(b); }
        static void Array<T>(BinaryWriter w, char code, T[] a, int size)
        {
            var raw = new byte[(long)a.Length * size]; Buffer.BlockCopy(a, 0, raw, 0, raw.Length); w.Write((byte)code); w.Write(a.Length);
            if (raw.Length < 256) { w.Write(0); w.Write(raw.Length); w.Write(raw); return; }
            using (var ms = new MemoryStream())
            {
                ms.WriteByte(0x78); ms.WriteByte(0x9C); using (var z = new DeflateStream(ms, CompressionLevel.Fastest, true)) z.Write(raw, 0, raw.Length);
                uint s1 = 1, s2 = 0; for (int i = 0; i < raw.Length;) { int end = Math.Min(raw.Length, i + 5000); for (; i < end; i++) { s1 += raw[i]; s2 += s1; } s1 %= 65521; s2 %= 65521; }
                ms.WriteByte((byte)(s2 >> 8)); ms.WriteByte((byte)s2); ms.WriteByte((byte)(s1 >> 8)); ms.WriteByte((byte)s1); w.Write(1); w.Write((int)ms.Length); w.Write(ms.GetBuffer(), 0, (int)ms.Length);
            }
        }
        static void Value(BinaryWriter w, object v)
        {
            if (v is string) Text(w, (string)v); else if (v is int) { w.Write((byte)'I'); w.Write((int)v); } else if (v is long) { w.Write((byte)'L'); w.Write((long)v); } else if (v is double) { w.Write((byte)'D'); w.Write((double)v); }
            else if (v is bool) { w.Write((byte)'C'); w.Write((byte)((bool)v ? 1 : 0)); } else if (v is double[]) Array(w, 'd', (double[])v, 8); else if (v is int[]) Array(w, 'i', (int[])v, 4);
            else if (v is byte[]) { w.Write((byte)'R'); w.Write(((byte[])v).Length); w.Write((byte[])v); } else throw new InvalidOperationException("FBX value " + v);
        }
        void Write(BinaryWriter w)
        {
            long start = w.BaseStream.Position; w.Write(0); w.Write(values.Count); w.Write(0); byte[] n = Encoding.ASCII.GetBytes(name); w.Write((byte)n.Length); w.Write(n);
            long at = w.BaseStream.Position; foreach (var v in values) Value(w, v); long size = w.BaseStream.Position - at;
            foreach (var f in inner) f.Write(w); if (inner.Count > 0 || values.Count == 0) w.Write(new byte[13]);
            long end = w.BaseStream.Position; if (end > uint.MaxValue) throw new InvalidDataException("Model is too large for one FBX file");
            w.BaseStream.Position = start; w.Write((uint)end); w.Write(values.Count); w.Write((uint)size); w.BaseStream.Position = end;
        }
        static readonly byte[] Foot = { 0xFA, 0xBC, 0xAB, 0x09, 0xD0, 0xC8, 0xD4, 0x66, 0xB1, 0x76, 0xFB, 0x83, 0x1C, 0xF7, 0x26, 0x7E };
        static readonly byte[] FootEnd = { 0xF8, 0x5A, 0x8C, 0x6A, 0xDE, 0xF5, 0xD9, 0x7E, 0xEC, 0xE9, 0x0C, 0xE3, 0x75, 0x8F, 0x29, 0x0B };
        public static readonly byte[] FileId = { 0x28, 0xB3, 0x2A, 0xEB, 0xB6, 0x24, 0xCC, 0xC2, 0xBF, 0xC8, 0xB0, 0x2A, 0xA9, 0x2B, 0xFC, 0xF1 };
        public static void Save(string path, IEnumerable<Fbx> records)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 20)) using (var w = new BinaryWriter(fs))
            {
                w.Write(Encoding.ASCII.GetBytes("Kaydara FBX Binary  ")); w.Write(new byte[] { 0, 0x1A, 0 }); w.Write(7400);
                foreach (var r in records) r.Write(w); w.Write(new byte[13]);
                w.Write(Foot); w.Write(0); int pad = (int)(16 - fs.Position % 16); w.Write(new byte[pad]); w.Write(7400); w.Write(new byte[120]); w.Write(FootEnd);
            }
        }
    }

    public unsafe static partial class Exporter
    {
        /// <summary>Splits a placement into move, turn (degrees) and size; false when it holds more than that.</summary>
        static bool Split(float[] w, double[] move, double[] turn, double[] size)
        {
            double[,] r = new double[3, 3]; for (int c = 0; c < 3; c++) { double l = Math.Sqrt((double)w[c] * w[c] + (double)w[4 + c] * w[4 + c] + (double)w[8 + c] * w[8 + c]); if (!(l > 1e-9)) return false; size[c] = Math.Abs(l - 1) < 1e-5 ? 1 : l; for (int k = 0; k < 3; k++) r[k, c] = w[4 * k + c] / l; move[c] = w[4 * c + 3]; }
            double det = r[0, 0] * (r[1, 1] * r[2, 2] - r[1, 2] * r[2, 1]) - r[0, 1] * (r[1, 0] * r[2, 2] - r[1, 2] * r[2, 0]) + r[0, 2] * (r[1, 0] * r[2, 1] - r[1, 1] * r[2, 0]); if (Math.Abs(det - 1) > 1e-3) return false;
            double sy = -r[2, 0], ry = Math.Asin(Math.Max(-1, Math.Min(1, sy))), rx, rz; if (Math.Abs(sy) < 0.999999) { rx = Math.Atan2(r[2, 1], r[2, 2]); rz = Math.Atan2(r[1, 0], r[0, 0]); } else { rz = 0; rx = Math.Atan2(sy * r[0, 1], r[1, 1]); }
            turn[0] = rx * 180 / Math.PI; turn[1] = ry * 180 / Math.PI; turn[2] = rz * 180 / Math.PI; for (int k = 0; k < 3; k++) if (Math.Abs(turn[k]) < 1e-9) turn[k] = 0; return true;
        }

        /// <summary>Corners of a mesh joined where they share a place. Triangles without area are left out: they disturb the shading.</summary>
        sealed class Surface
        {
            public List<int> First = new List<int>(); public List<int> Corner = new List<int>(), Source = new List<int>();      // place of a point; place and point of every corner
            public Surface(Archive a, Mesh m)
            {
                byte* v = a.VertexData(m); uint* ix = a.IndexData(m); var at = new Dictionary<string, int>(); var place = new int[m.VertexCount]; for (int i = 0; i < place.Length; i++) place[i] = -1; var seen = new HashSet<string>(); var key = new Dictionary<long, List<int>>();
                Func<int, int> find = i =>
                {
                    if (place[i] >= 0) return place[i]; float* p = (float*)(v + (long)i * m.Stride + m.PosAt); float x = p[0] + 0f, y = p[1] + 0f, z = p[2] + 0f; long k = (long)x.GetHashCode() * 73856093 ^ (long)y.GetHashCode() * 19349663 ^ (long)z.GetHashCode() * 83492791; List<int> l; if (!key.TryGetValue(k, out l)) key[k] = l = new List<int>(1);
                    foreach (int q in l) { float* o = (float*)(v + (long)First[q] * m.Stride + m.PosAt); if (o[0] == x && o[1] == y && o[2] == z) return place[i] = q; } First.Add(i); l.Add(First.Count - 1); return place[i] = First.Count - 1;
                };
                var copy = new Dictionary<int, int>(); var tri = new int[3];
                for (int t = 0; t + 2 < m.IndexCount; t += 3)
                {
                    int i = (int)ix[t], j = (int)ix[t + 1], k = (int)ix[t + 2], x = find(i), y = find(j), z = find(k); if (x == y || y == z || x == z) continue;
                    float* p = (float*)(v + (long)i * m.Stride + m.PosAt), q = (float*)(v + (long)j * m.Stride + m.PosAt), r = (float*)(v + (long)k * m.Stride + m.PosAt); var e = new Vec(q[0] - p[0], q[1] - p[1], q[2] - p[2]); var f = new Vec(r[0] - p[0], r[1] - p[1], r[2] - p[2]); float big = Math.Max(e.Length, f.Length), area = Vec.Cross(e, f).Length; if (!(area > big * big * 1e-6f)) continue;
                    int lo = Math.Min(x, Math.Min(y, z)), hi = Math.Max(x, Math.Max(y, z)), mid = x + y + z - lo - hi;
                    if (!seen.Add(lo + "," + mid + "," + hi))
                    {   // a surface that is seen from both sides: the back gets points of its own
                        tri[0] = x; tri[1] = y; tri[2] = z; for (int c = 0; c < 3; c++) { int o; if (!copy.TryGetValue(tri[c], out o)) { First.Add(First[tri[c]]); copy[tri[c]] = o = First.Count - 1; } tri[c] = o; } x = tri[0]; y = tri[1]; z = tri[2];
                    }
                    Corner.Add(x); Corner.Add(y); Corner.Add(z); Source.Add(i); Source.Add(j); Source.Add(k);
                }
            }
        }

        static void WriteFbx(Archive a, Model m, string path, Pictures pics, ExportOptions o)
        {
            var objects = new Fbx("Objects"); var links = new Fbx("Connections"); long id = 1000000; int nModel = 0, nGeo = 0, nMat = 0, nTex = 0; var now = DateTime.Now; Func<string, string, string> tag = (n, c) => n + "\0\u0001" + c;
            string title = Path.GetFileNameWithoutExtension(path); long root = id++, attr = id++;
            objects.Add("NodeAttribute", attr, tag(title, "NodeAttribute"), "Null").Set("TypeFlags", "Null");
            objects.Add("Model", root, tag(title, "Model"), "Null").Set("Version", 232).Set("Shading", true).Set("Culling", "CullingOff"); nModel++; links.Set("C", "OO", root, 0L).Set("C", "OO", attr, root);

            var mats = new Dictionary<int, long>(); var texOf = new Dictionary<string, long>(); var used = new HashSet<string>();
            Func<string, long> texture = file =>
            {
                long t; if (texOf.TryGetValue(file, out t)) return t; texOf[file] = t = id++; long video = id++; string n = Path.GetFileNameWithoutExtension(file), rel = file.Replace('/', '\\'); nTex++;
                var x = objects.Add("Texture", t, tag(n, "Texture"), "").Set("Type", "TextureVideoClip").Set("Version", 202).Set("TextureName", tag(n, "Texture")); x.Add("Properties70").P("UVSet", "KString", "", "", "UVMap").P("UseMaterial", "bool", "", "", 1);
                x.Set("Media", tag(n, "Video")).Set("FileName", rel).Set("RelativeFilename", rel).Set("ModelUVTranslation", 0.0, 0.0).Set("ModelUVScaling", 1.0, 1.0).Set("Texture_Alpha_Source", "None").Set("Cropping", 0, 0, 0, 0);
                var v = objects.Add("Video", video, tag(n, "Video"), "Clip").Set("Type", "Clip"); v.Add("Properties70").P("Path", "KString", "XRefUrl", "", rel); v.Set("UseMipMap", 0).Set("Filename", rel).Set("RelativeFilename", rel); links.Set("C", "OO", video, t); return t;
            };
            var same = new Dictionary<string, long>(); Func<int, long> material = k =>
            {
                long r; if (mats.TryGetValue(k, out r)) return r; var look = pics.Of(m.Materials[k]); if (same.TryGetValue(look.Key, out r)) return mats[k] = r; same[look.Key] = mats[k] = r = id++; nMat++; string n = look.Name; int c = 2; while (!used.Add(n)) n = look.Name + "_" + c++; double d = look.Color != null ? 0.8 : look.Glass ? 0.1 : 0.6, see = look.Glass ? 0.65 : 0;
                var x = objects.Add("Material", r, tag(n, "Material"), "").Set("Version", 102).Set("ShadingModel", "phong").Set("MultiLayer", 0); var p = x.Add("Properties70");
                p.P("DiffuseColor", "Color", "", "A", d, d, d).P("DiffuseFactor", "Number", "", "A", 1.0).P("AmbientColor", "Color", "", "A", d, d, d).P("SpecularColor", "Color", "", "A", 0.2, 0.2, 0.2).P("SpecularFactor", "Number", "", "A", 0.3).P("ShininessExponent", "Number", "", "A", 20.0);
                p.P("EmissiveColor", "Color", "", "A", look.Emissive != null ? 1.0 : 0.0, look.Emissive != null ? 1.0 : 0.0, look.Emissive != null ? 1.0 : 0.0).P("EmissiveFactor", "Number", "", "A", look.Emissive != null ? 1.0 : 0.0).P("TransparentColor", "Color", "", "A", see, see, see).P("TransparencyFactor", "Number", "", "A", look.Glass ? 1.0 : 0.0).P("Opacity", "double", "Number", "", 1 - see);
                if (look.Color != null) links.Set("C", "OP", texture(look.Color), r, "DiffuseColor"); if (look.Normal != null) links.Set("C", "OP", texture(look.Normal), r, "NormalMap"); if (look.Opacity != null) links.Set("C", "OP", texture(look.Opacity), r, "TransparentColor"); if (look.Emissive != null) links.Set("C", "OP", texture(look.Emissive), r, "EmissiveColor"); if (look.Shine != null) links.Set("C", "OP", texture(look.Shine), r, "SpecularFactor"); return r;
            };
            var geos = new Dictionary<string, long>(); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in m.Parts)
            {
                o.Cancel.ThrowIfCancellationRequested(); var me = m.Meshes[part.Shape]; if (me == null || !me.Intact) continue; float[] w = m.World(part.Node); double[] move = new double[3], turn = new double[3], size = new double[3];
                bool bake = !Split(w, move, turn, size); long geo; string key = me.Index + (bake ? "b" + part.Node : ""), n = Short(m.Shapes[part.Shape]); if (n.EndsWith("shape", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 5); else n = System.Text.RegularExpressions.Regex.Replace(n, @"shape(\d+)$", "_$1", System.Text.RegularExpressions.RegexOptions.IgnoreCase); string nm = n; int c = 2; while (!names.Add(nm)) nm = n + "_" + c++;
                if (!geos.TryGetValue(key, out geo)) { geos[key] = geo = id++; nGeo++; if (!Geometry(objects, geo, tag(nm, "Geometry"), a, me, bake ? w : null)) { geos[key] = geo = -1; nGeo--; } } if (geo < 0) continue;
                long model = id++; nModel++; var x = objects.Add("Model", model, tag(nm, "Model"), "Mesh").Set("Version", 232); var p = x.Add("Properties70").P("InheritType", "enum", "", "", 1).P("DefaultAttributeIndex", "int", "Integer", "", 0);
                if (!bake) p.P("Lcl Translation", "Lcl Translation", "", "A", move[0], move[1], move[2]).P("Lcl Rotation", "Lcl Rotation", "", "A", turn[0], turn[1], turn[2]).P("Lcl Scaling", "Lcl Scaling", "", "A", size[0], size[1], size[2]);
                x.Set("Shading", true).Set("Culling", "CullingOff"); links.Set("C", "OO", model, root).Set("C", "OO", geo, model).Set("C", "OO", material(part.Material), model);
            }
            var head = new Fbx("FBXHeaderExtension"); head.Set("FBXHeaderVersion", 1003).Set("FBXVersion", 7400).Set("EncryptionType", 0); head.Add("CreationTimeStamp").Set("Version", 1000).Set("Year", now.Year).Set("Month", now.Month).Set("Day", now.Day).Set("Hour", now.Hour).Set("Minute", now.Minute).Set("Second", now.Second).Set("Millisecond", 0); head.Set("Creator", "R3E Tool");
            var info = head.Add("SceneInfo", tag("GlobalInfo", "SceneInfo"), "UserData").Set("Type", "UserData").Set("Version", 100); info.Add("MetaData").Set("Version", 100).Set("Title", title).Set("Subject", "").Set("Author", "").Set("Keywords", "").Set("Revision", "").Set("Comment", "");
            info.Add("Properties70").P("DocumentUrl", "KString", "Url", "", Path.GetFileName(path)).P("SrcDocumentUrl", "KString", "Url", "", Path.GetFileName(path));
            var set = new Fbx("GlobalSettings").Set("Version", 1000); set.Add("Properties70").P("UpAxis", "int", "Integer", "", 1).P("UpAxisSign", "int", "Integer", "", 1).P("FrontAxis", "int", "Integer", "", 2).P("FrontAxisSign", "int", "Integer", "", 1).P("CoordAxis", "int", "Integer", "", 0).P("CoordAxisSign", "int", "Integer", "", 1).P("OriginalUpAxis", "int", "Integer", "", 1).P("OriginalUpAxisSign", "int", "Integer", "", 1).P("UnitScaleFactor", "double", "Number", "", 100.0).P("OriginalUnitScaleFactor", "double", "Number", "", 100.0);
            var docs = new Fbx("Documents").Set("Count", 1); var doc = docs.Add("Document", id++, "", "Scene"); doc.Add("Properties70").P("SourceObject", "object", "", "").P("ActiveAnimStackName", "KString", "", "", ""); doc.Set("RootNode", 0L);
            var defs = new Fbx("Definitions").Set("Version", 100).Set("Count", 2 + nModel + nGeo + nMat + 2 * nTex); Action<string, int> kind = (n, c) => { if (c > 0) defs.Add("ObjectType", n).Set("Count", c); }; kind("GlobalSettings", 1); kind("NodeAttribute", 1); kind("Model", nModel); kind("Geometry", nGeo); kind("Material", nMat); kind("Texture", nTex); kind("Video", nTex);
            Fbx.Save(path, new[] { head, new Fbx("FileId", Fbx.FileId), new Fbx("CreationTime", "1970-01-01 10:00:00:000"), new Fbx("Creator", "R3E Tool"), set, docs, new Fbx("References"), defs, objects, links, new Fbx("Takes").Set("Current", "") });
        }

        static bool Geometry(Fbx objects, long id, string name, Archive a, Mesh me, float[] w)
        {
            var s = new Surface(a, me); int n = s.Corner.Count; if (n == 0) return false; byte* v = a.VertexData(me); var pos = new double[3 * s.First.Count]; bool turned = w != null && w[0] * (w[5] * w[10] - w[6] * w[9]) - w[1] * (w[4] * w[10] - w[6] * w[8]) + w[2] * (w[4] * w[9] - w[5] * w[8]) < 0;
            for (int i = 0; i < s.First.Count; i++) { float* f = (float*)(v + (long)s.First[i] * me.Stride + me.PosAt); for (int k = 0; k < 3; k++) pos[3 * i + k] = w == null ? f[k] : w[4 * k] * f[0] + w[4 * k + 1] * f[1] + w[4 * k + 2] * f[2] + w[4 * k + 3]; }
            var order = Enumerable.Range(0, n).ToArray(); if (turned) for (int i = 0; i < n; i += 3) { order[i + 1] = i + 2; order[i + 2] = i + 1; }
            var poly = new int[n]; for (int i = 0; i < n; i++) { int p = s.Corner[order[i]]; poly[i] = i % 3 == 2 ? ~p : p; }
            var g = objects.Add("Geometry", id, name, "Mesh"); g.Set("Properties70").Set("GeometryVersion", 124).Set("Vertices", pos).Set("PolygonVertexIndex", poly); var layer = new List<string>();
            Vec[] soft = me.NormalAt < 0 ? Soft(s, pos, poly) : null; var nor = new double[3 * n];
            for (int i = 0; i < n; i++)
            {
                double x, y, z; if (soft != null) { x = soft[i].X; y = soft[i].Y; z = soft[i].Z; } else { float* f = (float*)(v + (long)s.Source[order[i]] * me.Stride + me.NormalAt); x = f[0]; y = f[1]; z = f[2]; if (w != null) { double X = w[0] * x + w[1] * y + w[2] * z, Y = w[4] * x + w[5] * y + w[6] * z; z = w[8] * x + w[9] * y + w[10] * z; x = X; y = Y; } }
                double l = Math.Sqrt(x * x + y * y + z * z); if (!(l > 1e-6) || l > 1e6) { x = 0; y = 1; z = 0; l = 1; } nor[3 * i] = x / l; nor[3 * i + 1] = y / l; nor[3 * i + 2] = z / l;
            }
            g.Add("LayerElementNormal", 0).Set("Version", 101).Set("Name", "").Set("MappingInformationType", "ByPolygonVertex").Set("ReferenceInformationType", "Direct").Set("Normals", nor); layer.Add("LayerElementNormal");
            if (me.UvAt >= 0)
            {
                var at = new Dictionary<int, int>(); var uv = new List<double>(); var ix = new int[n]; for (int i = 0; i < n; i++) { int q = s.Source[order[i]], k; if (!at.TryGetValue(q, out k)) { float tu, tv; me.Uv(v + (long)q * me.Stride, out tu, out tv); at[q] = k = uv.Count / 2; uv.Add(Fin(tu)); uv.Add(Fin(1 - tv)); } ix[i] = k; }
                g.Add("LayerElementUV", 0).Set("Version", 101).Set("Name", "UVMap").Set("MappingInformationType", "ByPolygonVertex").Set("ReferenceInformationType", "IndexToDirect").Set("UV", uv.ToArray()).Set("UVIndex", ix); layer.Add("LayerElementUV");
            }
            g.Add("LayerElementMaterial", 0).Set("Version", 101).Set("Name", "").Set("MappingInformationType", "AllSame").Set("ReferenceInformationType", "IndexToDirect").Set("Materials", new[] { 0 }); layer.Add("LayerElementMaterial");
            var all = g.Add("Layer", 0).Set("Version", 100); foreach (string e in layer) all.Add("LayerElement").Set("Type", e).Set("TypedIndex", 0); return true;
        }

        /// <summary>Directions for parts that have none: the mean of the surfaces around a place, up to a bend of 60 degrees.</summary>
        static Vec[] Soft(Surface s, double[] pos, int[] poly)
        {
            int n = poly.Length; var face = new Vec[n / 3]; var of = new Dictionary<int, List<int>>(); Func<int, int> at = i => poly[i] < 0 ? ~poly[i] : poly[i]; Func<int, Vec> P = i => new Vec((float)pos[3 * i], (float)pos[3 * i + 1], (float)pos[3 * i + 2]);
            for (int t = 0; t < n / 3; t++) { Vec x = P(at(3 * t)); var c = Vec.Cross(P(at(3 * t + 1)) - x, P(at(3 * t + 2)) - x); face[t] = c; for (int k = 0; k < 3; k++) { List<int> l; if (!of.TryGetValue(at(3 * t + k), out l)) of[at(3 * t + k)] = l = new List<int>(6); l.Add(t); } }
            var r = new Vec[n]; for (int i = 0; i < n; i++) { Vec own = face[i / 3], sum = new Vec(); float l = own.Length; foreach (int t in of[at(i)]) if (Vec.Dot(own, face[t]) >= 0.5f * l * face[t].Length) sum += face[t]; r[i] = sum; } return r;
        }
    }
}
