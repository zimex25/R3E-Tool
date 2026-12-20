// Tracks: a layout ("avus_98") holds only what differs from the main file ("avus"): some road, some objects and few pictures.
// The game loads both, and one event file with the banners. Here they are put together again.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        readonly List<Archive> joined = new List<Archive>();
        sealed class Nameless { public List<Texture> Open; public List<string> Refs; }
        readonly List<Nameless> unsure = new List<Nameless>();        // groups of pictures whose names were not clear from this file alone
        /// <summary>Names of the other track files this one was put together with.</summary>
        public string Joined { get { return string.Join(", ", joined.Select(a => SkinTitle(a.Path))); } }

        /// <summary>Opens an archive, and for a track also the files that belong to it.</summary>
        public static Archive OpenWhole(string path) { var a = Open(path); try { a.JoinTrack(); return a; } catch { a.Dispose(); throw; } }

        /// <summary>The main file, the layout and the event that make up one track; null when the file is no track. Entries can be null.</summary>
        static string[] TrackFiles(string path)
        {
            string full = System.IO.Path.GetFullPath(path), dir = System.IO.Path.GetDirectoryName(full); if (!string.Equals(System.IO.Path.GetFileName(dir), "tracks", StringComparison.OrdinalIgnoreCase)) return null; string n = SkinTitle(full).ToLowerInvariant();
            var all = Directory.GetFiles(dir).Where(Game.IsArchive).ToDictionary(f => SkinTitle(f).ToLowerInvariant(), f => f); Func<string, bool> main = x => all.ContainsKey(x) && (all.ContainsKey(x + "_vis") || all.ContainsKey(x + "_full") || all.Keys.Any(k => k.StartsWith(x + "_event_", StringComparison.Ordinal)));
            var mains = all.Keys.Where(main).ToList(); Func<string, string> word = x => x.Split('_')[0];
            // "avus_98" belongs to "avus", "paul_ricard_2022_2a" to "paul_ricard2022", "nurburgring_mullenbach" to "nurburgring_gp"
            Func<string, string> mainOf = x => mains.Contains(x) ? x : mains.Where(k => x.StartsWith(k + "_", StringComparison.Ordinal)).OrderByDescending(k => k.Length).FirstOrDefault() ?? mains.Where(k => x.Replace("_", "").StartsWith(k.Replace("_", ""), StringComparison.Ordinal)).OrderByDescending(k => k.Length).FirstOrDefault() ?? (mains.Count(k => word(k) == word(x)) == 1 ? mains.First(k => word(k) == word(x)) : null);
            string b = mainOf(n); if (b == null || n == b + "_vis") return null;
            if (n.StartsWith(b + "_event_", StringComparison.Ordinal)) return new[] { all[b], null, full };
            var layouts = all.Keys.Where(k => k != b && k != b + "_vis" && k.IndexOf("_event_", StringComparison.Ordinal) < 0 && mainOf(k) == b).OrderBy(k => k.Length).ThenBy(k => k, StringComparer.Ordinal).ToList();
            string lay = n != b ? n : layouts.Contains(b + "_full") ? b + "_full" : layouts.FirstOrDefault(k => k.EndsWith("_gp", StringComparison.Ordinal)) ?? layouts.FirstOrDefault(), tail = lay == null || !lay.StartsWith(b + "_", StringComparison.Ordinal) ? "" : lay.Substring(b.Length + 1).Replace("_", ""); var events = all.Keys.Where(k => k.StartsWith(b + "_event_", StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal).ToList();
            string ev = (tail.Length > 1 ? events.FirstOrDefault(k => k.Substring(b.Length + 7).Contains(tail)) : null) ?? events.FirstOrDefault(k => k.EndsWith("_original", StringComparison.Ordinal)) ?? events.FirstOrDefault(k => k.EndsWith("_xxxxxx", StringComparison.Ordinal)) ?? events.FirstOrDefault();
            return new[] { all[b], lay == null ? null : all[lay], ev == null ? null : all[ev] };
        }

        void JoinTrack()
        {
            var files = TrackFiles(Path); if (files == null || Meshes.Count + Textures.Count == 0) return; string me = System.IO.Path.GetFullPath(Path); bool isEvent = files[1] == null && string.Equals(files[2], me, StringComparison.OrdinalIgnoreCase);
            var set = new List<Archive>(); foreach (string f in files) { if (f == null) continue; if (string.Equals(f, me, StringComparison.OrdinalIgnoreCase)) { set.Add(this); continue; } Archive x; try { x = Open(f); } catch (OutOfMemoryException) { throw; } catch (Exception) { continue; } joined.Add(x); set.Add(x); foreach (var m in x.Meshes) m.Home = x; }
            if (joined.Count == 0) return;
            foreach (var x in set) x.NameLeft(set);
            // pictures of the other files that are needed here
            var own = new List<Model>(Models); Model whole = isEvent ? null : Together(set); var used = new HashSet<string>(Textures.Select(t => t.FileName), StringComparer.OrdinalIgnoreCase);
            foreach (var m in whole == null ? own : own.Concat(new[] { whole })) foreach (string n in m.Materials.Distinct())
                {
                    var mat = FindMaterial(n); if (mat == null) continue;
                    foreach (var r in mat.Textures)
                    {
                        if (TextureByName.ContainsKey(r.Path)) continue; foreach (var x in joined) { Texture t; if (!x.TextureByName.TryGetValue(r.Path, out t)) continue; t.From = x; t.Index = Textures.Count; t.FileName = Unique(used, t.FileName); Textures.Add(t); TextureByName[r.Path] = t; break; }
                    }
                }
            if (whole != null) Models.Insert(0, whole);
        }

        /// <summary>Names pictures whose names only become clear when the names in the other files are known.</summary>
        void NameLeft(List<Archive> set)
        {
            bool any = true; for (int go = 0; go < 4 && any; go++)
            {
                any = false; foreach (var g in unsure)
                {
                    var open = g.Open.Where(t => t.Name == null).ToList(); if (open.Count == 0) continue; var left = g.Refs.Where(r => !set.Any(x => x.TextureByName.ContainsKey(r))).Distinct().ToList(); if (left.Count != open.Count) continue; left.Sort(StringComparer.Ordinal); any = true;
                    for (int i = 0; i < left.Count; i++) { var t = open[i]; t.Name = left[i]; TextureByName[left[i]] = t; if (BaseName(left[i]).EndsWith("_n", StringComparison.Ordinal)) normalNames.Add(left[i]); t.FileName = Unique(new HashSet<string>(Textures.Where(o => o != t).Select(o => o.FileName), StringComparer.OrdinalIgnoreCase), Safe(BaseName(left[i]))); }
                }
            }
        }

        /// <summary>One model with the placed parts of all files in their best detail level.</summary>
        static Model Together(List<Archive> set)
        {
            var r = new Model { Name = "complete_track", FileName = SkinTitle(set.Last(a => a.Path.IndexOf("_event_", StringComparison.OrdinalIgnoreCase) < 0).Path) + "_complete" }; var meshes = new List<Mesh>(); int from = 0;
            foreach (var a in set) foreach (var m in a.Models)
                {
                    if (Regex.IsMatch(m.FileName, @"(^|_)lod_\d") || !(m.FileName.StartsWith("tracks_", StringComparison.Ordinal) || m.FileName.IndexOf("_event_", StringComparison.Ordinal) > 0 && m.FileName.EndsWith("_model", StringComparison.Ordinal))) continue; from++;
                    int s = r.Shapes.Count, n = r.Nodes.Count, k = r.Materials.Count; while (meshes.Count < s) meshes.Add(null); r.Materials.AddRange(m.Materials); r.Shapes.AddRange(m.Shapes); for (int i = 0; i < m.Shapes.Count; i++) meshes.Add(i < m.Meshes.Length ? m.Meshes[i] : null);
                    foreach (var o in m.Nodes) r.Nodes.Add(new Node { Name = o.Name, M = o.M, Parent = o.Parent < 0 ? -1 : o.Parent + n, Child = o.Child < 0 ? -1 : o.Child + n, Sibling = o.Sibling < 0 ? -1 : o.Sibling + n });
                    foreach (var p in m.Parts) if (m.Materials[p.Material].IndexOf("skysphere", StringComparison.OrdinalIgnoreCase) < 0) r.Parts.Add(new Part { Shape = p.Shape + s, Node = p.Node + n, Material = p.Material + k });
                }
            r.Meshes = meshes.ToArray(); return from < 2 ? null : r;
        }
    }
}