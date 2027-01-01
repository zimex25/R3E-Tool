// Cars: the painted textures live in separate skin archives, and one model holds all detail levels at once.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        Archive skin; List<KeyValuePair<Material, TexRef>> skinRefs = new List<KeyValuePair<Material, TexRef>>();
        /// <summary>File name of the livery in use, without extension; null when there is none.</summary>
        public string SkinName { get; private set; }

        static readonly string[] Slots = { "body", "suit", "helmet", "hpsuit", "winext", "winint", "wheel", "wheelblur", "wheelblurcol", "missing", "bodyrough", "lights" };

        /// <summary>Skin archives that belong to a car archive, sorted by name with numbers in numeric order.</summary>
        public static List<string> SkinFiles(string carArchive)
        {
            string dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(carArchive)) ?? "", low = dir.ToLowerInvariant(); int k = low.LastIndexOf("\\car_models\\", StringComparison.Ordinal);
            string file = System.IO.Path.GetFileName(carArchive).ToLowerInvariant();
            if (k < 0 || !(file.StartsWith("car_template.", StringComparison.Ordinal) || file.StartsWith("cockpit_template.", StringComparison.Ordinal))) return new List<string>();
            string skins = dir.Substring(0, k) + "\\car_skins\\" + dir.Substring(k + 12);
            if (!Directory.Exists(skins)) { string other; if (!SkinFolder.TryGetValue(dir.Substring(k + 12).ToLowerInvariant(), out other)) return new List<string>(); skins = dir.Substring(0, k) + "\\car_skins\\" + other; if (!Directory.Exists(skins)) return new List<string>(); }
            return Directory.GetFiles(skins).Where(Game.IsArchive).OrderBy(f => Regex.Replace(SkinTitle(f), @"\d+", m => m.Value.PadLeft(8, '0')), StringComparer.OrdinalIgnoreCase).ToList();
        }
        /// <summary>Cars whose livery folder has another name; found by the texture names both use.</summary>
        static readonly Dictionary<string, string> SkinFolder = new Dictionary<string, string>
        {
            { "audi\\audi_rs5dtm2016", "dtm\\audi_rs_5_dtm_2014" }, { "audi\\r8_ultra", "audi\\r8" }, { "bmw\\m3_gt_2012", "bmw\\bmw_m3_gt_2012" },
            { "ferrari\\ferrari_488gt32020_dtm", "ferrari\\ferrari_488gt32020" }, { "ford\\gt_gt3", "ford\\ford_gt_gt3" }, { "gumpert\\gumpert_apollo", "gumpert\\apollo" },
            { "nissan\\nissan_300zx", "nissan\\300" }, { "nissan\\nissan_r90ck", "nissan\\r90ck" }, { "nissan\\nissan_skyline_gtr_r32", "nissan\\skyline_gtr_r32" },
            { "pagani\\pagani_zonda_r", "pagani\\zonda" }, { "saleen\\saleen_s7r", "saleen\\s7r" }, { "seat\\seat_leontcr2019", "seat\\seat_leontcr" }, { "zakspeed\\zakspeed_capri", "zakspeed\\capri" }
        };
        public static string SkinTitle(string file) { return Regex.Replace(System.IO.Path.GetFileName(file), @"\.kluns(\.public)?$", "", RegexOptions.IgnoreCase); }

        /// <summary>Puts the textures of a skin on the car. null takes the livery off again.</summary>
        public void UseSkin(string file)
        {
            foreach (var r in skinRefs) r.Key.Textures.Remove(r.Value); skinRefs.Clear();
            foreach (var t in Textures.Where(x => x.From != null).ToList()) { Textures.Remove(t); if (t.Name != null && TextureByName.ContainsKey(t.Name) && TextureByName[t.Name] == t) TextureByName.Remove(t.Name); }
            if (skin != null) { skin.Dispose(); skin = null; } SkinName = null; RestoreWheels();
            if (file == null) return;
            var s = Open(file); var slot = new Dictionary<string, string>();
            foreach (var g in s.Skin)
            {
                var p = g.Paths; int at = 0;
                if (g.Class == "CarSkinTireTextures" && p.Count > 0) { slot["tire"] = p[0]; if (p.Count > 1) slot["tireblur"] = p[1]; at = 2; }
                for (int i = at; i < p.Count && i - at < Slots.Length; i++) slot[Slots[i - at]] = p[i];
            }
            if (slot.Count == 0) { s.Dispose(); throw new InvalidDataException("no texture list in skin " + SkinTitle(file)); }
            skin = s; SkinName = SkinTitle(file); var used = new HashSet<string>(Textures.Select(t => t.FileName), StringComparer.OrdinalIgnoreCase);
            foreach (var m in Materials.Values)
            {
                string k = m.SkinSlot(); if (k == null) continue;
                foreach (string want in k == "body" ? new[] { "bodyrough", "body" } : k == "wheelblurcol" ? new[] { "wheelblur", "wheelblurcol" } : new[] { k })
                {
                    string path; if (!slot.TryGetValue(want, out path) || path.EndsWith("missing.psd", StringComparison.Ordinal)) continue;
                    var r = new TexRef { Param = want == "bodyrough" ? "roughness_livery" : want == "wheelblur" ? "blur_mask_livery" : "color_livery", Path = path }; m.Textures.Insert(0, r); skinRefs.Add(new KeyValuePair<Material, TexRef>(m, r));
                    if (TextureByName.ContainsKey(path)) continue;
                    var t = s.FindTexture(path); if (t == null) continue;
                    t.From = s; t.Index = Textures.Count; t.FileName = Unique(used, t.FileName); Textures.Add(t); TextureByName[path] = t;
                }
            }
            if (Environment.GetEnvironmentVariable("NORIMS") == null) FitWheels();
        }
        static readonly Regex Detail = new Regex(@"^(.*)_([a-d])(?:_noshadow[a-z]*|_wheels)?(_\d+)?$");

        /// <summary>
        /// Cars carry every detail level in one model (names ending in _a, _b, _c, _d) together with flames,
        /// lamp glow and spinning-wheel discs. Drawn at once they cover each other, so each level becomes a model of its own.
        /// </summary>
        void SplitLevels()
        {
            var all = new List<Model>();
            Func<Model, Part, bool> effect = (m, p) => { string s = m.Nodes[p.Node].Name; if (s.EndsWith("_motion", StringComparison.Ordinal)) return true; var mat = FindMaterial(m.Materials[p.Material]); return mat != null && mat.Effect; };
            foreach (var m in Models)
            {
                Func<Part, string> name = p => { string s = m.Nodes[p.Node].Name; return s.Substring(s.LastIndexOf('/') + 1); };
                var level = m.Parts.Select(p => Detail.Match(name(p))).ToList();
                var letters = level.Where(x => x.Success).Select(x => x.Groups[2].Value).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                if (letters.Count < 2 || !letters.Contains("a") || m.Name.IndexOf("high_detail", StringComparison.Ordinal) < 0 && !m.Parts.Any(p => name(p).EndsWith("_wheel_a", StringComparison.Ordinal))) { all.Add(m); continue; }
                string title = Regex.Replace(m.FileName, "_high_detail$", "");
                // some cars hold several sets of wheels in one place; only one is on the car at a time
                Func<Match, string> set = x => x.Success && x.Groups[3].Success && x.Groups[1].Value.EndsWith("_wheel", StringComparison.Ordinal) && level.Any(o => o.Success && !o.Groups[3].Success && o.Groups[1].Value == x.Groups[1].Value) ? x.Groups[3].Value : "";
                var sets = level.Select(set).Distinct().Where(x => x != "").OrderBy(x => x.Length).ThenBy(x => x, StringComparer.Ordinal).ToList();
                Func<string, List<Part>, Model> make = (n, parts) => new Model { Name = m.Name, FileName = title + n, Materials = m.Materials, Shapes = m.Shapes, Nodes = m.Nodes, Meshes = m.Meshes, Parts = parts };
                // what exists in which level; a part that skips a level shows its more detailed version there
                var has = new Dictionary<string, HashSet<string>>();
                foreach (var x in level) if (x.Success) { HashSet<string> h; if (!has.TryGetValue(x.Groups[1].Value + x.Groups[3].Value, out h)) has[x.Groups[1].Value + x.Groups[3].Value] = h = new HashSet<string>(); h.Add(x.Groups[2].Value); }
                var wheels = new List<Model>(); for (int k = 0; k < letters.Count; k++)
                {
                    var parts = new List<Part>(); var spare = sets.Select(x => new List<Part>()).ToList(); bool far = letters[k] == "d";
                    for (int i = 0; i < m.Parts.Count; i++)
                    {
                        var x = level[i]; if (effect(m, m.Parts[i])) continue;
                        if (!x.Success) { if (!far) parts.Add(m.Parts[i]); continue; }
                        string use = has[x.Groups[1].Value + x.Groups[3].Value].Where(q => string.CompareOrdinal(q, letters[k]) <= 0).OrderBy(q => q, StringComparer.Ordinal).LastOrDefault();
                        if (far ? x.Groups[2].Value == "d" : x.Groups[2].Value == use) { int n = sets.IndexOf(set(x)); if (n < 0) parts.Add(m.Parts[i]); else spare[n].Add(m.Parts[i]); }
                    }
                    all.Add(make("_LOD" + k, parts)); for (int n = 0; n < sets.Count; n++) if (spare[n].Count > 0) wheels.Add(make("_wheels" + sets[n] + "_LOD" + k, spare[n]));
                }
                var extra = m.Parts.Where(p => effect(m, p)).ToList();
                if (extra.Count > 0) all.Add(make("_effects", extra)); all.AddRange(wheels);
            }
            Models.Clear(); Models.AddRange(all);
        }
    }
}
