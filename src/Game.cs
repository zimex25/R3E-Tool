// Finding the game and its archives.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace R3E
{
    public static class Game
    {
        const string Sub = @"steamapps\common\raceroom racing experience";

        public static string BaseDir(string game) { return Path.Combine(game, @"TargetData\Pc\base"); }
        public static bool IsGame(string dir)
        {
            try { return !string.IsNullOrWhiteSpace(dir) && Directory.Exists(BaseDir(dir)); } catch (ArgumentException) { return false; }
        }

        /// <summary>Looks in every Steam library, then in the usual places on each drive.</summary>
        public static string Find()
        {
            var roots = new List<string>();
            foreach (var kv in new[] { new[] { @"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath" }, new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath" } })
            {
                var v = Registry.GetValue(kv[0], kv[1], null) as string;
                if (string.IsNullOrEmpty(v)) continue;
                v = v.Replace('/', '\\'); roots.Add(v);
                try
                {
                    string vdf = Path.Combine(v, @"steamapps\libraryfolders.vdf");
                    if (File.Exists(vdf)) foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"")) roots.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            foreach (var d in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed && x.IsReady))
                foreach (string p in new[] { "Steam", @"Games\Steam", "SteamLibrary", @"Games\SteamLibrary", @"Program Files (x86)\Steam" }) roots.Add(Path.Combine(d.Name, p));
            return roots.Select(r => Path.Combine(r, Sub)).FirstOrDefault(IsGame);
        }

        public static bool IsArchive(string f) { return f.EndsWith(".kluns.public", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".kluns", StringComparison.OrdinalIgnoreCase); }

        public static List<string> Archives(string dir)
        {
            return Directory.EnumerateFiles(dir, "*.kluns*", SearchOption.AllDirectories).Where(IsArchive).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
