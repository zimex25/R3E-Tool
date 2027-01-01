// A part that is lost in the file of a car can be whole on the other side of the same car or in a sister car. Its place and size
// are still stored behind the lost data, so the whole one is moved (and sized) to exactly that ball.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        static readonly string[] standIns =
        {
            @"nsu_tts\nsu_tts\cockpit|revlightsshape|alfaromeo\alfaromeo_155dtm1995\cockpit|revlightsshape|F",
            @"dmd\dmd_p21\cockpit|revsshape|mistral\mistral_m531\cockpit|revsshape|F|-0.352 0.647 -0.791 0.028",
            @"bmw\bmw_m6gt3\car|wiperlshape|bmw\bmw_m6gt3\car|wiperrshape|F",
            @"bmw\bmw_m6gt3_dtm\car|wiperlshape|bmw\bmw_m6gt3_dtm\car|wiperrshape|F",
            @"audi\audi_rs3tcr\cockpit|net_no_bakeshape|volkswagen\volkswagen_golfgtitcr2018\cockpit|net_no_bakeshape|FR|-0.6057 0.9514 0.0226 0.6162",
            @"honda\honda_civic_wtcc\cockpit|interiormirrorrshape|honda\honda_civic_wtcc\cockpit|interiormirrorlshape|FMPR",
            @"honda\honda_civic_wtcc_2015\cockpit|interiormirrorrshape|honda\honda_civic_wtcc_2015\cockpit|interiormirrorlshape|FMPR",
            @"tatuus\tatuus_f4\cockpit|cockpit_repeatingshape2|tatuus\tatuus_f4\car|_seatshape|FRTU|0 0.3068 0.0935 0.4745",
            @"lamborghini\lamborghini_huracangt3evoii\car|lf_wheel_bshape|lamborghini\lamborghini_huracangt3evoii\car|lr_wheel_bshape|FR",   // left wheels have two points less than right ones
            @"saleen\saleen_s7r\cockpit|interiormirrorrshape1|saleen\saleen_s7r\cockpit|interiormirrorr_holdershape|FMRU|-0.8290 0.8893 -1.4082 0.1520",
            @"seat\seat_leon_wtcc_2013\car|wiperrshape|seat\seat_leon_wtcc_2013\car|wiperlshape|FRY",   // Y: mirrored up and down
            @"bmw\bmw_m4dtm2020\cockpit|seatshape|audi\audi_rs5dtm2020\cockpit|seatshape|FRU",
            @"raceroom\raceroom_fr1\cockpit|cockpit_repeatingshape2|raceroom\raceroom_fr1x22\cockpit|cockpit_repeatingshape|F|0 0.3715 -0.1619 0.4202",
            @"dmd\dmd_p21\car|mirrorr_bshape|dmd\dmd_p21\car|mirrorl_bshape|MFR",
            @"opel\opel_astratcr\car|wiperlshape|opel\opel_astratcr\car|wiperrshape|FR",   // file, part, file with a whole one, part there. M: mirrored, F: the other file is repaired first and its part may have been damaged too,
            // W: put where the other one stands in the car (another file, other axes), P: the stored place is lost too, the partner on the other side tells it;
            // I: the same points in another file with other axes, the points that are left here tell how it lies;
            // then place and size when they are lost as well
            @"audi\audi_rs3tcr\car|wing_bshape1|audi\audi_rs3tcr\car|wing_ashape1|F",
            @"cadillac\cadillac_cts_v_r\car|splitter_bshape1|cadillac\cadillac_cts_v_r\car|splitter_ashape1|FW",
            @"citroen\citroen_c_elysee_wtcc\car|wing_bshape1|citroen\citroen_c_elysee_wtcc\car|wing_ashape1|FW",
            @"bmw\e90_320_tc\car|trunk_ashape|bmw\e90_320_tc\car|trunk_bshape1|F",
            @"ruf\rt12r\car|wing_ashape|ruf\rt12r\car|wing_bshape1|FW",
            @"audi\audi_tt_rs_vln\car|splitter_bshape2|audi\audi_tt_rs_vln\car|splitter_ashape|FW",
            @"mclaren\mclaren_650sgt3\cockpit|interiormirrorrshape|mclaren\mclaren_650sgt3\cockpit|interiormirrorlshape|MF",
            @"raceroom\raceroom_fr3\cockpit|interiormirrorrshape|raceroom\raceroom_fr3\cockpit|interiormirrorlshape|MFP",
            @"nissan\nissan_skyline_gtr_r32\cockpit|seatshape|lada_granta\lada_granta_wtcc_2013\cockpit|seatshapeff|F",
            @"hyundai\hyundai_elantrantcr2021\cockpit|seatshape1|hyundai\hyundai_i30wtcr2020\cockpit|seat_no_bakeshape1|F|-0.211 0.576 0.186 0.5035",
            @"volvo\volvo_wtcc2016tc1\car|wiperlshape|volvo\volvo_wtcc2016tc1\cockpit|wiperlshadowshape|FI",
            @"bmw\bmw_m235i\car|wiperrshape|bmw\bmw_m235i\cockpit|wiperrshadowshape|FI",

            @"bmw\bmw_m235i\cockpit|interiormirrorrshape|bmw\bmw_m235i\cockpit|interiormirrorlshape|M",
            @"dtm\mercedes_amgc63dtm2017\cockpit|interiormirrorrshape|dtm\mercedes_amgc63dtm2017\cockpit|interiormirrorlshape|M",
            @"raceroom\raceroom_frj\cockpit|interiormirrorlshape|raceroom\raceroom_frj\cockpit|interiormirrorrshape|M",
            @"canhard\canhard_r52\cockpit|interiormirrorlshape|canhard\canhard_r51\cockpit|interiormirrorlshape|",
            @"mercedes\sls\cockpit|interiormirrorrshape|bmw\bmw_m2csracing2021\cockpit|interiormirrorrshape|",
            @"citroen\citroen_c_elysee_wtcc\car|rf_flareshape|citroen\citroen_c_elysee_wtcc_2015\car|rf_flareshape|",
            @"mercedes\mercedes_amgclkdtm2003\car|rr_wheel_dshape|mercedes\mercedes_amgclkdtm2002\car|rr_wheel_dshape|",
            @"crossle\crossle_9s\car|rf_shadowshape|volkswagen\volkswagen_sciroccogr2\car|rf_shadowshape|",
            @"dmd\dmd_p21\car|r1_backfireshape|mistral\mistral_m531\car|r3_backfireshape|",
            @"dmd\dmd_p21\car|r2_backfireshape|mistral\mistral_m531\car|r3_backfireshape|",
        };

        void StandIns(bool late)
        {
            if (NoDonors) return; string full = System.IO.Path.GetFullPath(Path); int cut = full.ToLowerInvariant().LastIndexOf("\\car_models\\", StringComparison.Ordinal); if (cut < 0) return; string root = full.Substring(0, cut + 12), here = full.Substring(cut + 12); const string end = "_template.kluns.public";
            foreach (string line in standIns)
            {
                var q = line.Split('|'); bool full2 = q[4].Contains("F"), world = q[4].Contains("W"), fromPartner = q[4].Contains("P"); if (full2 != late || !here.Equals(q[0] + end, StringComparison.OrdinalIgnoreCase)) continue; bool own = q[0] == q[2], flipY = q[4].Contains("Y"), flip = q[4].Contains("M") || flipY; Archive x = null;
                try
                {
                    foreach (var m in Meshes.Where(z => z != null && Bare(z) == q[1] && (!z.Intact || q[4].Contains("Y") && z.Gaps > 0 || q[4].Contains("R") && z.Gaps > 0 && (!(z.Whole && z.Exact) || z.IndexCount / 3 < z.Stored - 5))).ToList())
                    {
                        if (x == null) { if (own) x = this; else { string f = root + q[2] + end; if (!File.Exists(f)) break; bool was = rawOpen; rawOpen = true; try { x = Open(f); if (full2 && !x.Meshes.Any(z => z != null && Bare(z) == q[3] && z.Intact && z.Gaps == 0 && z.Sphere != null)) { x.Dispose(); rawOpen = false; x = Open(f); } } finally { rawOpen = was; } } }
                        var s = x.Meshes.FirstOrDefault(z => z != null && Bare(z) == q[3] && z.Intact && (full2 || z.Gaps == 0) && z.Sphere != null); if (s == null) continue; var ball = fromPartner ? null : m.Sphere; if (q.Length > 5) ball = q[5].Split((char)32).Select(z => float.Parse(z, System.Globalization.CultureInfo.InvariantCulture)).ToArray(); if (world || q[4].Contains("I")) { var put = world ? null : Fitted(m, x, s); if (world || put != null) Across(m, x, s, q[3], own, put); continue; }
                        if (ball == null) { string n = Bare(m), o = n.Contains("mirrorl") ? n.Replace("mirrorl", "mirrorr") : n.Replace("mirrorr", "mirrorl"); var p = o == n ? null : Meshes.FirstOrDefault(z => z != null && Bare(z) == o && z.Sphere != null && z.Intact); if (p == null) continue; ball = new[] { -p.Sphere[0], p.Sphere[1], p.Sphere[2], p.Sphere[3] }; }
                        float size = ball[3] / s.Sphere[3]; if (!(size > 0.7f && size < 1.4f)) continue; long vb = (long)s.VertexCount * s.Stride; var b = new NativeBuffer(vb + 4L * s.IndexCount); NativeBuffer.Copy(x.VertexData(s), b.Ptr, vb); NativeBuffer.Copy((byte*)x.IndexData(s), b.Ptr + vb, 4L * s.IndexCount); bool turned = q[4].Contains("T"); float up = flipY ? -1 : 1, side = !flipY && flip != turned ? -1 : 1, deep = turned ? -1 : 1;
                        for (int i = 0; i < s.VertexCount; i++) { float* f = (float*)(b.Ptr + (long)i * s.Stride + s.PosAt); f[0] = side * (f[0] - s.Sphere[0]) * size + ball[0]; f[1] = up * (f[1] - s.Sphere[1]) * size + ball[1]; f[2] = deep * (f[2] - s.Sphere[2]) * size + ball[2]; if ((flip || turned) && s.NormalAt >= 0) { f = (float*)(b.Ptr + (long)i * s.Stride + s.NormalAt); f[0] *= side; f[1] *= up; f[2] *= deep; } }
                        if (flip) { uint* ix = (uint*)(b.Ptr + vb); for (int i = 0; i + 2 < s.IndexCount; i += 3) { uint k = ix[i + 1]; ix[i + 1] = ix[i + 2]; ix[i + 2] = k; } }
                        if (q[0] == @"audi\audi_rs3tcr\cockpit" && q[1] == "net_no_bakeshape") foreach (var end2 in Meshes.Where(z => z != null && Bare(z) == "net_no_bakeshape1" && !z.Intact)) { end2.Helper = true; end2.Problem = "already part of net_no_bake"; }      // the Golf has this net and its strap end in one part: 1200 + 36 points
                        if (q[4].Contains("U")) OwnPlaces(m, s, b);
                        if (m.Own != null) m.Own.Dispose(); m.Own = b; m.Stride = s.Stride; m.VertexCount = s.VertexCount; m.IndexCount = s.IndexCount; m.PosAt = s.PosAt; m.NormalAt = s.NormalAt; m.UvAt = s.UvAt; m.Uv2At = s.Uv2At; m.UvHalf = s.UvHalf; m.BoneAt = -1; m.Units = s.Units; m.Floats = s.Floats; m.Decl = s.Decl; m.Sphere = ball;
                        m.Harm = null; m.Rebuilt = null; m.LostSet = null; m.Exact = true; m.Intact = true; m.Problem = null; m.Gaps = Math.Max(1, m.Gaps); m.Guessed = m.LostTriangles = 0; m.Stored = m.IndexCount / 3; m.Note = "lost in the game file; " + (own ? (flip ? "made as the mirror image of " : "made like ") + q[3].Replace("shape", "") : "the same part of " + q[2].Substring(q[2].IndexOf('\\') + 1).Replace('\\', ' ') + ", moved to its stored place");
                    }
                }
                finally { if (x != null && x != this) x.Dispose(); }
            }
        }

        static float[] PlaceOf(Archive x, Mesh m) { foreach (var mo in x.Models) foreach (var p in mo.Parts) if (mo.Meshes[p.Shape] == m) return mo.World(p.Node); return null; }

        // the makers' standard wipers come back in many cars; here they are whole
        static readonly string[] wiperFiles = { @"audi\audi_rs3tcr2021\cockpit|426|450", @"nissan\nissan_300zx\cockpit|706", @"cupra\cupra_etcr2020\cockpit|390", @"mercedes\mercedes_amggt32020\cockpit|364", @"mclaren\mclaren_570sgt4\cockpit|458", @"mercedes\mercedes_amgclkdtm2003\cockpit|690", @"audi\audi_r8lmsgt42020\cockpit|496|484", @"hyundai\hyundai_elantrantcr2021\cockpit|482" };
        readonly Dictionary<Mesh, List<Cover.Sheet>> extra = new Dictionary<Mesh, List<Cover.Sheet>>();
        /// <summary>The surface of a part that may be stored without directions and picture places. Points are split where there is an edge, so the faces at each point give its direction.</summary>
        static Cover.Sheet Plain(Archive x, Mesh s)
        {
            if (s.NormalAt >= 0) return x.SheetOf(s); byte* V = x.VertexData(s); uint* ix = x.IndexData(s); int n = s.VertexCount; var at = new Knit.V3[n]; for (int i = 0; i < n; i++) { float* f = (float*)(V + (long)i * s.Stride + s.PosAt); at[i] = new Knit.V3(f[0], f[1], f[2]); if (!(at[i].Len < 1000)) at[i] = new Knit.V3(0, 0, 0); }
            var own = new Knit.V3[n]; var same = new Dictionary<string, List<int>>(); for (int i = 0; i < n; i++) { string k = Math.Round(at[i].X * 10000) + " " + Math.Round(at[i].Y * 10000) + " " + Math.Round(at[i].Z * 10000); List<int> l; if (!same.TryGetValue(k, out l)) same[k] = l = new List<int>(2); l.Add(i); }
            for (int t = 0; t < s.IndexCount / 3; t++) { uint a = ix[3 * t], b = ix[3 * t + 1], c = ix[3 * t + 2]; if (a >= n || b >= n || c >= n) continue; var u = at[b] - at[a]; var v = at[c] - at[a]; var f = new Knit.V3(u.Y * v.Z - u.Z * v.Y, u.Z * v.X - u.X * v.Z, u.X * v.Y - u.Y * v.X); own[a] = own[a] + f; own[b] = own[b] + f; own[c] = own[c] + f; }
            var dir = new Knit.V3[n]; foreach (var l in same.Values) foreach (int i in l) { double li = own[i].Len; var d = own[i]; if (li > 1e-14) foreach (int j in l) { if (j == i) continue; double lj = own[j].Len; if (lj > 1e-14 && (own[i].X * own[j].X + own[i].Y * own[j].Y + own[i].Z * own[j].Z) / li / lj > 0.8) d = d + own[j]; } double z = d.Len; dir[i] = z > 1e-14 ? d.By(1 / z) : new Knit.V3(0, 1, 0); }
            return Cover.Read(n, i => new[] { (float)at[i].X, (float)at[i].Y, (float)at[i].Z, (float)dir[i].X, (float)dir[i].Y, (float)dir[i].Z, 0f, 0f }, false, ix, s.IndexCount / 3);
        }
        /// <summary>The same surface with only those triangles that are certain: none that were read across a gap in the file.</summary>
        static Cover.Sheet Certain(Archive x, Mesh s)
        {
            var o = Plain(x, s); var bad = new HashSet<int>(s.LostSet ?? new int[0]); var good = new List<int[]>(); uint* ix = x.IndexData(s); int n = s.VertexCount; for (int t = 0; t < s.IndexCount / 3; t++) { int a = (int)ix[3 * t], b = (int)ix[3 * t + 1], c = (int)ix[3 * t + 2]; if (a == b || b == c || a == c || a >= n || b >= n || c >= n || bad.Contains(a) || bad.Contains(b) || bad.Contains(c) || s.Harm != null && s.Harm.Ranges.Any(r => 3 * t + 2 >= r[0] && 3 * t < r[1]) || o.P[a].Len < 1e-6 || o.P[b].Len < 1e-6 || o.P[c].Len < 1e-6) continue; good.Add(new[] { a, b, c }); } o.T = good; return o;
        }
        static bool Tried(Mesh m) { return m.Note != null && m.Note.StartsWith("damaged in the game file; made from", StringComparison.Ordinal); }

        /// <summary>The wipers are there twice: once in the car, once in the cockpit for the shadow, there with other axes. A damaged one is replaced
        /// by the whole other one. When both are damaged, each has what the other lost.</summary>
        void Wipers()
        {
            if (Environment.GetEnvironmentVariable("LAYLOG") != null) LayLog = true; extra.Clear(); if (NoDonors) return; string full = System.IO.Path.GetFullPath(Path), low = full.ToLowerInvariant(), other = low.EndsWith("\\car_template.kluns.public") ? "cockpit" : low.EndsWith("\\cockpit_template.kluns.public") ? "car" : null; int cut = low.LastIndexOf("\\car_models\\", StringComparison.Ordinal); if (other == null || cut < 0) return;
            var todo = Meshes.Where(m => m != null && !m.Helper && m.BoneAt < 0 && m.Gaps > 0 && Bare(m).Contains("wiper") && m.Sphere != null && (!m.Intact || m.Stored > 0) && !Tried(m)).Distinct().ToList(); if (Cover.Log != null) Cover.Log("wipers to do " + todo.Count + " of " + Meshes.Count(m => m != null && Bare(m).Contains("wiper")) + " " + string.Join(";", Meshes.Where(m => m != null && Bare(m).Contains("wiper")).Select(m => m.Gaps + "/" + m.Stored + "/" + (m.Sphere == null ? "no ball" : m.Sphere[3].ToString()) + "/" + m.Helper))); const string end = "_template.kluns.public"; var files = new List<string> { System.IO.Path.Combine(System.IO.Path.GetDirectoryName(full), other + end), full }; files.AddRange(wiperFiles.Select(q => full.Substring(0, cut + 12) + q.Split((char)124)[0] + end));
            foreach (string f in files)
            {
                if (todo.Count == 0) return; if (!File.Exists(f)) continue; int nr = files.IndexOf(f); if (nr > 1) { var size = wiperFiles[nr - 2].Split((char)124).Skip(1).Select(int.Parse).ToList(); if (!todo.Any(m => size.Contains(m.Stored) || m.Stored == 0)) continue; } bool was = rawOpen, home = f == files[0]; rawOpen = true; Archive x = null; try { x = Open(f); } catch (Exception) { continue; } finally { rawOpen = was; }
                using (x) foreach (var m in todo.ToList())
                    {
                        var from = x.Meshes.Where(s => s != null && s.Intact && s.PosAt >= 0 && s.Sphere != null && Bare(s).Contains("wiper") && (f != full || Bare(s) != Bare(m)) && (Math.Abs(s.Sphere[3] / m.Sphere[3] - 1) < 0.03f && (m.Stored == 0 || Math.Abs(s.IndexCount / 3 - m.Stored) <= 0.02 * m.Stored) || m.Stored > 0 && s.IndexCount / 3 == m.Stored && s.Gaps == 0)).OrderBy(s => s.Gaps).ThenBy(s => Math.Abs(s.Sphere[3] - m.Sphere[3])).ToList();
                        if (Cover.Log != null) Cover.Log("wipers " + f.Substring(cut + 12) + " " + Bare(m) + " fits by size " + from.Count + " of " + x.Meshes.Count(s => s != null && Bare(s).Contains("wiper")));
                        foreach (var s in from)
                        {
                            if (s.Gaps > 0 && !home && extra.ContainsKey(m)) continue; var put = Fitted(m, x, s); if (put == null) continue;
                            if (s.Gaps == 0) { Across(m, x, s, Bare(s), false, put); if (Cover.Log != null) Cover.Log("whole wiper for " + Bare(m) + " from " + f.Substring(cut + 12)); extra.Remove(m); todo.Remove(m); break; }
                            // only what is certain in it
                            var o = Certain(x, s); for (int i = 0; i < o.P.Length; i++) { var p = o.P[i]; var d = o.D[i]; o.P[i] = new Knit.V3(put[0] * p.X + put[1] * p.Y + put[2] * p.Z + put[3], put[4] * p.X + put[5] * p.Y + put[6] * p.Z + put[7], put[8] * p.X + put[9] * p.Y + put[10] * p.Z + put[11]); o.D[i] = new Knit.V3(put[0] * d.X + put[1] * d.Y + put[2] * d.Z, put[4] * d.X + put[5] * d.Y + put[6] * d.Z, put[8] * d.X + put[9] * d.Y + put[10] * d.Z); }
                            List<Cover.Sheet> l; if (!extra.TryGetValue(m, out l)) extra[m] = l = new List<Cover.Sheet>(); l.Add(o);
                        }
                    }
            }
        }
        /// <summary>How the whole one must be turned and moved so that the points that are left here lie on its points: three points with the
        /// same distances between them give a try, the one that suits most of the others wins.</summary>
        float[] Fitted(Mesh m, Archive x, Mesh s)
        {
            if (m.PosAt < 0) return null; var lost = new HashSet<int>(m.LostSet ?? new int[0]); if (m.Shaky != null) lost.UnionWith(m.Shaky); Func<Archive, Mesh, HashSet<int>, List<Knit.V3>> read = (o, q, skip) => { var r = new List<Knit.V3>(); var seen = new HashSet<string>(); byte* V = o.VertexData(q); for (int i = 0; i < q.VertexCount; i++) { if (skip != null && skip.Contains(i)) continue; float* f = (float*)(V + (long)i * q.Stride + q.PosAt); var p = new Knit.V3(f[0], f[1], f[2]); if (p.Len > 1e-4 && p.Len < 20 && seen.Add(Math.Round(p.X * 2000) + " " + Math.Round(p.Y * 2000) + " " + Math.Round(p.Z * 2000))) r.Add(p); } return r; };
            var P = read(this, m, lost); var Q = read(x, s, null); if (P.Count < 8 || Q.Count < 8 || Q.Count > 4000) return null; double big = m.Sphere != null ? m.Sphere[3] : s.Sphere[3], scale = Math.Abs(big / s.Sphere[3] - 1) > 0.05 ? big / s.Sphere[3] : 1, slip = 0.0018 * big, eps = 0.0045 * big; if (scale != 1) Q = Q.Select(p => p.By(scale)).ToList(); var rnd = new Random(5); float[] best = null; int most = 0, tries = 0;
            // all distances between the points of the whole one, sorted; and its points in a grid
            int nq = Q.Count, step = nq > 1400 ? nq / 1400 + 1 : 1; var far = new List<double>(); var who = new List<int>(); for (int e = 0; e < nq; e += step) for (int g = 0; g < nq; g++) { double d = (Q[g] - Q[e]).Len; if (d >= 0.29 * big) { far.Add(d); who.Add(e * nq + g); } } var dist = far.ToArray(); var pair = who.ToArray(); Array.Sort(dist, pair);
            var grid = new Dictionary<long, List<int>>(Mix.It); double cell = 2 * eps; Func<double, double, double, long> spot = (X, Y, Z) => (long)Math.Floor(X / cell) * 73856093L ^ (long)Math.Floor(Y / cell) * 19349663L ^ (long)Math.Floor(Z / cell) * 83492791L; for (int e = 0; e < nq; e++) { long k = spot(Q[e].X, Q[e].Y, Q[e].Z); List<int> l; if (!grid.TryGetValue(k, out l)) grid[k] = l = new List<int>(2); l.Add(e); }
            Func<double, double, double, bool> there = (X, Y, Z) => { double h = eps; for (int q = 0; q < 8; q++) { List<int> l; if (grid.TryGetValue(spot(X + ((q & 1) == 0 ? -h : h), Y + ((q & 2) == 0 ? -h : h), Z + ((q & 4) == 0 ? -h : h)), out l)) foreach (int e in l) if (Math.Abs(Q[e].X - X) < eps && Math.Abs(Q[e].Y - Y) < eps && Math.Abs(Q[e].Z - Z) < eps) return true; } return false; };
            long work = 0; for (int go = 0; go < 400 && tries < 40 && most < 0.9 * P.Count && work < 60000000; go++)
            {
                if (tries >= 14 && most < 0.35 * P.Count) break; int i = rnd.Next(P.Count), j = rnd.Next(P.Count), k = rnd.Next(P.Count); var U = P[j] - P[i]; var T = P[k] - P[i]; double d1 = U.Len, d2 = T.Len, d3 = (P[k] - P[j]).Len; if (d1 < 0.3 * big || d2 < 0.045 * big) continue; var b = Axes(U, T); if (b == null) continue; tries++;
                int at = Array.BinarySearch(dist, d1 - slip); if (at < 0) at = ~at; for (; at < dist.Length && dist[at] <= d1 + slip; at++)
                {
                    int e = pair[at] / nq, g = pair[at] % nq; work += nq; for (int h = 0; h < nq; h++)
                    {
                        var v = Q[h] - Q[e]; if (Math.Abs(v.Len - d2) > slip || Math.Abs((Q[h] - Q[g]).Len - d3) > slip) continue; var a = Axes(Q[g] - Q[e], v); if (a == null) continue; var r = new double[9]; for (int y = 0; y < 3; y++) for (int z = 0; z < 3; z++) for (int n = 0; n < 3; n++) r[3 * y + z] += b[3 * n + y] * a[3 * n + z]; double cx = P[i].X - r[0] * Q[e].X - r[1] * Q[e].Y - r[2] * Q[e].Z, cy = P[i].Y - r[3] * Q[e].X - r[4] * Q[e].Y - r[5] * Q[e].Z, cz = P[i].Z - r[6] * Q[e].X - r[7] * Q[e].Y - r[8] * Q[e].Z;
                        int hit = 0, left = P.Count; foreach (var p in P) { double X = p.X - cx, Y = p.Y - cy, Z = p.Z - cz; if (there(r[0] * X + r[3] * Y + r[6] * Z, r[1] * X + r[4] * Y + r[7] * Z, r[2] * X + r[5] * Y + r[8] * Z)) hit++; if (hit + --left <= most) break; }
                        if (hit > most) { most = hit; best = new[] { (float)r[0], (float)r[1], (float)r[2], (float)cx, (float)r[3], (float)r[4], (float)r[5], (float)cy, (float)r[6], (float)r[7], (float)r[8], (float)cz }; }
                    }
                }
            }
            if (Cover.Log != null) Cover.Log("fitted " + Bare(m) + ": " + most + " of " + P.Count + " points"); if (best != null && scale != 1) foreach (int i in new[] { 0, 1, 2, 4, 5, 6, 8, 9, 10 }) best[i] = (float)(best[i] * scale); return most >= 7 && most > 0.6 * P.Count ? best : null;
        }        static double[] Axes(Knit.V3 u, Knit.V3 v) { double l = u.Len; if (l < 1e-6) return null; u = u.By(1 / l); var n = new Knit.V3(u.Y * v.Z - u.Z * v.Y, u.Z * v.X - u.X * v.Z, u.X * v.Y - u.Y * v.X); l = n.Len; if (l < 0.0005) return null; n = n.By(1 / l); return new[] { u.X, u.Y, u.Z, n.X, n.Y, n.Z, n.Y * u.Z - n.Z * u.Y, n.Z * u.X - n.X * u.Z, n.X * u.Y - n.Y * u.X }; }

        /// <summary>The same thing in the other file of the car stands at the same place of the car, though its own axes are different.</summary>
        void Across(Mesh m, Archive x, Mesh s, string name, bool own, float[] put)
        {
            float[] a = put ?? PlaceOf(x, s), b = put != null ? new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0 } : PlaceOf(this, m); if (a == null || b == null) return; double det = b[0] * (b[5] * b[10] - b[6] * b[9]) - b[1] * (b[4] * b[10] - b[6] * b[8]) + b[2] * (b[4] * b[9] - b[5] * b[8]); if (Math.Abs(det) < 1e-9) return;
            var v = new[] { (b[5] * b[10] - b[6] * b[9]) / det, (b[2] * b[9] - b[1] * b[10]) / det, (b[1] * b[6] - b[2] * b[5]) / det, (b[6] * b[8] - b[4] * b[10]) / det, (b[0] * b[10] - b[2] * b[8]) / det, (b[2] * b[4] - b[0] * b[6]) / det, (b[4] * b[9] - b[5] * b[8]) / det, (b[1] * b[8] - b[0] * b[9]) / det, (b[0] * b[5] - b[1] * b[4]) / det };
            Func<double, double, double, bool, double[]> go = (px, py, pz, spot) => { double k = spot ? 1 : 0, X = a[0] * px + a[1] * py + a[2] * pz + k * (a[3] - b[3]), Y = a[4] * px + a[5] * py + a[6] * pz + k * (a[7] - b[7]), Z = a[8] * px + a[9] * py + a[10] * pz + k * (a[11] - b[11]); return new[] { v[0] * X + v[1] * Y + v[2] * Z, v[3] * X + v[4] * Y + v[5] * Z, v[6] * X + v[7] * Y + v[8] * Z }; };
            // the other one can be without picture places: then every point takes them (and all else) from the closest one that is left here
            bool dress = m.UvAt >= 0 && s.UvAt < 0 && m.PosAt >= 0 && m.NormalAt >= 0; var left = new List<int>(); if (dress) { var lost = new HashSet<int>(m.LostSet ?? new int[0]); if (m.Shaky != null) lost.UnionWith(m.Shaky); byte* M = VertexData(m); for (int i = 0; i < m.VertexCount; i++) { float* f = (float*)(M + (long)i * m.Stride + m.PosAt); if (!lost.Contains(i) && Gap(f[0], f[1], f[2]) > 1e-4 && Gap(f[0], f[1], f[2]) < 20) left.Add(i); } if (left.Count == 0) dress = false; }
            if (dress)
            {
                byte* M = VertexData(m); var shape = Plain(x, s); int st = m.Stride; long vm = (long)s.VertexCount * st; var d = new NativeBuffer(vm + 4L * s.IndexCount); for (int i = 0; i < s.VertexCount; i++)
                {
                    float* f, n; var p = go(shape.P[i].X, shape.P[i].Y, shape.P[i].Z, true); var q = go(shape.D[i].X, shape.D[i].Y, shape.D[i].Z, false); double l = Gap(q[0], q[1], q[2]), top = 1e9; if (l < 1e-9) l = 1; int like = left[0]; foreach (int k in left) { float* g = (float*)(M + (long)k * st + m.PosAt), h = (float*)(M + (long)k * st + m.NormalAt); double z = Gap(g[0] - p[0], g[1] - p[1], g[2] - p[2]) + 0.01 * (1 - (h[0] * q[0] + h[1] * q[1] + h[2] * q[2]) / l); if (z < top) { top = z; like = k; } }
                    byte* to = d.Ptr + (long)i * st; NativeBuffer.Copy(M + (long)like * st, to, st); f = (float*)(to + m.PosAt); n = (float*)(to + m.NormalAt); for (int k = 0; k < 3; k++) { f[k] = (float)p[k]; n[k] = (float)(q[k] / l); }
                }
                NativeBuffer.Copy((byte*)x.IndexData(s), d.Ptr + vm, 4L * s.IndexCount); if (m.Own != null) m.Own.Dispose(); m.Own = d; m.VertexCount = s.VertexCount; m.IndexCount = s.IndexCount; m.Harm = null; m.Rebuilt = null; m.LostSet = null; m.Shaky = null; m.Exact = true; m.Intact = true; m.Problem = null; m.Gaps = Math.Max(1, m.Gaps); m.Guessed = m.LostTriangles = 0; m.Stored = m.IndexCount / 3; m.Note = "damaged in the game file; made from " + name.Replace("shape", "") + (own ? "" : " in another file"); return;
            }
            long vb = (long)s.VertexCount * s.Stride; var o = new NativeBuffer(vb + 4L * s.IndexCount); NativeBuffer.Copy(x.VertexData(s), o.Ptr, vb); NativeBuffer.Copy((byte*)x.IndexData(s), o.Ptr + vb, 4L * s.IndexCount);
            for (int i = 0; i < s.VertexCount; i++) { float* f = (float*)(o.Ptr + (long)i * s.Stride + s.PosAt); var r = go(f[0], f[1], f[2], true); for (int k = 0; k < 3; k++) f[k] = (float)r[k]; if (s.NormalAt < 0) continue; f = (float*)(o.Ptr + (long)i * s.Stride + s.NormalAt); r = go(f[0], f[1], f[2], false); double l = Gap(r[0], r[1], r[2]); if (l > 1e-9) for (int k = 0; k < 3; k++) f[k] = (float)(r[k] / l); }
            var c = go(s.Sphere[0], s.Sphere[1], s.Sphere[2], true); if (m.Own != null) m.Own.Dispose(); m.Own = o; m.Stride = s.Stride; m.VertexCount = s.VertexCount; m.IndexCount = s.IndexCount; m.PosAt = s.PosAt; m.NormalAt = s.NormalAt; m.UvAt = s.UvAt; m.Uv2At = s.Uv2At; m.UvHalf = s.UvHalf; m.BoneAt = -1; m.Units = s.Units; m.Floats = s.Floats; m.Decl = s.Decl; m.Sphere = new[] { (float)c[0], (float)c[1], (float)c[2], s.Sphere[3] };
            m.Harm = null; m.Rebuilt = null; m.LostSet = null; m.Exact = true; m.Intact = true; m.Problem = null; m.Gaps = Math.Max(1, m.Gaps); m.Guessed = m.LostTriangles = 0; m.Stored = m.IndexCount / 3; m.Note = "damaged in the game file; made from " + name.Replace("shape", "") + (own ? "" : " in the other file of the car");
        }
    }
}
