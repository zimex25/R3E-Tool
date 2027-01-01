using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Names = System.IO.Path;

namespace R3E
{
    public sealed unsafe partial class Archive
    {
        [ThreadStatic] static bool inside;

        /// <summary>
        /// Cars that belong together carry the same helmet, suit and wheel pictures. When one of them cannot be rebuilt here, the same
        /// picture is rebuilt from a livery file next to this one or from the sister car. Its bytes must agree with what is stored here.
        /// </summary>
        byte[] FromSister(Texture t, byte[] s, int body)
        {
            if (inside || t.Name == null || s.Length < 4096) return null; string here = Names.GetFullPath(this.Path), dir = Names.GetDirectoryName(here); if (dir == null) return null; int k = dir.IndexOf("\\car_skins\\", StringComparison.OrdinalIgnoreCase); if (k < 0) return null;
            string root = dir.Substring(0, k + 10); Func<string, string> plain = d => Names.GetFileName(d).Replace("_", "").ToLowerInvariant(); string me = plain(dir);
            var files = new List<string>(); Func<string, IEnumerable<string>> of = d => Directory.GetFiles(d, "*.kluns.public").OrderBy(f => new FileInfo(f).Length).Take(4);
            try
            {
                files.AddRange(of(dir)); foreach (string maker in Directory.GetDirectories(root)) foreach (string d in Directory.GetDirectories(maker)) { string n = plain(d); if (n != me && n.Length > 6 && (me.Contains(n) || me.Length > 6 && n.Contains(me))) files.AddRange(of(d)); }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            inside = true;
            try
            {
                foreach (string f in files.Where(x => !x.Equals(here, StringComparison.OrdinalIgnoreCase)).Take(6))
                {
                    ZeroFill.Check(); Archive a; try { a = Open(f); } catch (OutOfMemoryException) { throw; } catch (InvalidDataException) { continue; } catch (IOException) { continue; }
                    using (a) foreach (var o in a.Textures.Where(x => string.Equals(x.Name, t.Name, StringComparison.OrdinalIgnoreCase) && x.Size == t.Size))
                    {
                        byte[] d; try { d = o.Cut ? a.Rebuilt(o) : a.Data.Slice(o.DataAt, o.DataLen); } catch (InvalidOperationException) { continue; } if (d == null || d.Length < 128 + body || o.Quality > 0.1) continue;
                        int off = d.Length - body; if (!Agrees(s, d, off, body)) continue;
                        var r = new byte[body]; Buffer.BlockCopy(d, off, r, 0, body); t.Info = o.Info; t.Quality = o.Quality; t.Note = "taken from the same picture in " + Names.GetFileName(dir.Equals(Names.GetDirectoryName(f), StringComparison.OrdinalIgnoreCase) ? f : Names.GetDirectoryName(f)); return r;
                    }
                }
            }
            finally { inside = false; }
            return null;
        }

        /// <summary>Pieces of the stored bytes have to stand in the other picture, in the same order and never further off than the bytes that are missing.</summary>
        static bool Agrees(byte[] s, byte[] d, int off, int body)
        {
            int asked = 0, found = 0, room = Math.Max(0, body - s.Length) + 256;
            for (int n = 0; n < 60; n++)
            {
                int at = (int)((long)(s.Length - 64) * n / 60), kinds = 0; var seen = new bool[256]; for (int i = 0; i < 24; i++) if (!seen[s[at + i]]) { seen[s[at + i]] = true; kinds++; } if (kinds < 8) continue; asked++;
                int end = Math.Min(body - 24, at + room); for (int p = Math.Max(0, at - 256); p <= end; p++) { int q = 0; while (q < 24 && d[off + p + q] == s[at + q]) q++; if (q == 24) { found++; break; } }
            }
            return asked >= 8 && found >= asked * 0.85;
        }
    }
}
