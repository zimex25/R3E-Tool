// r3e.exe - command line version.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace R3E
{
    static class Cli
    {
        const string Help = @"R3E Tool - command line

  r3e list [filter]                 list game archives (filter examples: tracks, *interlagos*)
  r3e info <archive>                show textures and models inside
  r3e export <archive ...> [options]  export textures and models
  r3e unpack <archive> [-o folder]  write the raw uncompressed .kluns

<archive> is a file, a folder, or a name filter for the game folder.

Options
  -o <folder>     output folder (default: R3E-Export in the current folder)
  --game <folder> game folder (default: found through Steam)
  --png --dds               pictures (default: --png)
  --no-pictures             models only
  --fbx --glb --obj         models (default: --fbx)
  --skin <name|none>        livery for a car (default: the first; see r3e info)";

        static int Main(string[] args)
        {
            try { return Run(args); }
            catch (OperationCanceledException) { Console.Error.WriteLine("Cancelled."); return 2; }
            catch (Exception e) { Console.Error.WriteLine("Error: " + e.Message); return 1; }
        }

        static int Run(string[] args)
        {
            var names = new List<string>(); string outDir = null, game = null, skin = null; bool png = false, dds = false, glb = false, obj = false, fbx = false, bare = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "-o" || a == "--out" || a == "--game" || a == "--skin")
                {
                    if (++i >= args.Length) throw new ArgumentException(a + (a == "--skin" ? " needs a name" : " needs a folder"));
                    if (a == "--skin") skin = args[i]; else if (a == "--game") game = args[i]; else outDir = args[i];
                }
                else if (a == "--png") png = true; else if (a == "--dds") dds = true; else if (a == "--glb") glb = true; else if (a == "--obj") obj = true; else if (a == "--fbx") fbx = true; else if (a == "--no-pictures") bare = true;
                else if (a == "-h" || a == "--help" || a == "/?") { Console.WriteLine(Help); return 0; }
                else if (a.StartsWith("-")) throw new ArgumentException("Unknown option " + a + " (see r3e --help)");
                else names.Add(a);
            }
            if (names.Count == 0) { Console.WriteLine(Help); return 0; }
            if (!(png || dds || glb || obj || fbx)) fbx = true; if (bare) png = dds = false; else if (fbx || glb || obj) png |= !dds;
            string cmd = names[0].ToLowerInvariant(); names.RemoveAt(0);
            outDir = Path.GetFullPath(outDir ?? "R3E-Export");

            if (cmd == "list")
            {
                string root = GameBase(game);
                var all = names.Count == 0 ? Game.Archives(root) : names.SelectMany(n => Match(root, n)).Distinct().ToList();
                foreach (string f in all) Console.WriteLine("{0,10:0.0} MB  {1}", new FileInfo(f).Length / 1048576.0, f.Substring(root.Length + 1));
                Console.WriteLine(all.Count + " archives"); return 0;
            }
            if (cmd != "info" && cmd != "export" && cmd != "unpack") throw new ArgumentException("Unknown command " + cmd + " (see r3e --help)");
            var files = names.SelectMany(n => Resolve(n, game)).Distinct().ToList();
            if (files.Count == 0) throw new FileNotFoundException("No matching archive found. Try: r3e list");

            var cancel = new CancellationTokenSource();
            Console.CancelKeyPress += (s, e) => { e.Cancel = true; cancel.Cancel(); };
            int failed = 0, n2 = 0;
            foreach (string f in files)
            {
                cancel.Token.ThrowIfCancellationRequested();
                Console.WriteLine("[" + ++n2 + "/" + files.Count + "] " + Path.GetFileName(f));
                try
                {
                    if (cmd == "unpack")
                    {
                        Exporter.GuardOutput(f, outDir);
                        string dir = Path.GetDirectoryName(Exporter.FolderFor(f, outDir)); Directory.CreateDirectory(dir);
                        string to = Path.Combine(dir, Regex.Replace(Path.GetFileName(f), @"\.public$", "", RegexOptions.IgnoreCase));
                        using (var b = Archive.Load(f)) using (var w = File.Create(to)) b.CopyTo(w, 0, b.Length);
                        Console.WriteLine("  " + to); continue;
                    }
                    using (var a = Archive.OpenWhole(f))
                    {
                        if (cmd == "info") { Info(a); continue; }
                        if (skin != null) Exporter.ChooseSkin(f, skin);
                        var r = Exporter.ExportAll(a, new ExportOptions { OutDir = outDir, Skin = skin, Png = png, Dds = dds, Fbx = fbx, Glb = glb, Obj = obj, Cancel = cancel.Token, Log = t => Console.WriteLine("  " + t) });
                        Console.WriteLine("  " + r); Console.WriteLine("  " + r.Folder); failed += r.Failed;
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception e) { failed++; Console.Error.WriteLine("  FAILED: " + e.Message); }
            }
            return failed > 0 ? 1 : 0;
        }

        static string GameBase(string game)
        {
            game = game ?? Game.Find();
            if (!Game.IsGame(game)) throw new DirectoryNotFoundException("RaceRoom was not found. Use --game <folder>.");
            return Game.BaseDir(Path.GetFullPath(game).TrimEnd('\\'));
        }

        static IEnumerable<string> Resolve(string n, string game)
        {
            if (File.Exists(n)) return new[] { Path.GetFullPath(n) };
            if (Directory.Exists(n)) return Game.Archives(Path.GetFullPath(n));
            return Match(GameBase(game), n);
        }

        static IEnumerable<string> Match(string root, string pattern)
        {
            string p = pattern.Replace('/', '\\');
            // a plain name means exactly that archive when it exists, otherwise everything containing it
            var all = Game.Archives(root);
            if (p.IndexOfAny(new[] { '*', '?' }) < 0)
            {
                var exact = all.Where(f => Regex.Replace(Path.GetFileName(f), @"\.kluns(\.public)?$", "", RegexOptions.IgnoreCase).Equals(p, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(f).Equals(p, StringComparison.OrdinalIgnoreCase)).ToList();
                if (exact.Count > 0) return exact;
                return all.Where(f => f.Substring(root.Length).IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0);
            }
            var rx = new Regex("^" + Regex.Escape(p).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase);
            return all.Where(f => rx.IsMatch(Path.GetFileName(f)) || rx.IsMatch(f.Substring(root.Length + 1)));
        }

        static void Info(Archive a)
        {
            Console.WriteLine("  Textures: {0} ({1} readable)", a.Textures.Count, a.Textures.Count(t => t.Intact));
            foreach (var t in a.Textures) Console.WriteLine("    {0,-50} {1,-12} {2,-8} {3}", t.FileName, t.Info == null ? "?" : t.Info.Width + "x" + t.Info.Height, t.Info == null ? "" : t.Info.Format, t.Status == "ok" ? "" : t.Status);
            Console.WriteLine("  Meshes: {0} ({1} readable, {2} of them repaired)", a.Meshes.Count, a.Meshes.Count(m => m.Intact), a.Meshes.Count(m => m.Intact && m.Gaps > 0));
            var skins = Archive.SkinFiles(a.Path); if (skins.Count > 0) Console.WriteLine("  Liveries: " + string.Join(", ", skins.Select(Archive.SkinTitle)));
            Console.WriteLine("  Models: {0}", a.Models.Count);
            foreach (var m in a.Models) Console.WriteLine("    {0,-50} {1} parts", m.FileName, m.Parts.Count);
        }
    }
}
