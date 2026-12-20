// Straps: window nets and belts are made of thin ribbons; a damaged one gets wide triangles spanned across it.
using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
    public unsafe sealed partial class Archive
    {
        /// <summary>
        /// A part that is built only of thin ribbons (the window net of the Citroen C-Elysee: straps a few millimetres wide)
        /// and that was damaged in the file: its triangles that are wide in every direction join points of different
        /// straps and stand as flat sheets across the net. They are left out. Only parts the repair knows to be damaged
        /// are looked at, and only when such triangles are a small share of the part.
        /// </summary>
        void Straps()
        {
            // only window nets: car bodies have thin triangles too, and there they belong
            var nets = new HashSet<Mesh>(); var name = new System.Text.RegularExpressions.Regex(@"(^|[/_])(window_?)?net(ting)?(_|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            foreach (var mo in Models) foreach (var p in mo.Parts) { string mat = mo.Materials[p.Material] ?? ""; mat = mat.Substring(mat.LastIndexOf('/') + 1); if (name.IsMatch(mat) && mo.Meshes[p.Shape] != null) nets.Add(mo.Meshes[p.Shape]); }
            foreach (var me in nets)
            {
                if (!me.Intact || me.PosAt < 0 || me.BoneAt >= 0 || string.IsNullOrEmpty(me.Note)) continue;
                if (!System.Text.RegularExpressions.Regex.IsMatch(me.Note, "gap|lost|left out|fitted|joined|estimated")) continue;
                try { OneStrap(me); } catch (Exception) { }
            }
        }

        void OneStrap(Mesh me)
        {
            int T = me.IndexCount / 3, N = me.VertexCount; if (T < 200) return;
            byte* V = VertexData(me); uint* ix = IndexData(me);
            Func<uint, Vec> pos = v => { float* f = (float*)(V + (long)v * me.Stride + me.PosAt); return new Vec(f[0], f[1], f[2]); };
            var lo = new float[T]; var hi = new float[T]; var square = new bool[T];
            for (int t = 0; t < T; t++)
            {
                uint a = ix[3 * t], b = ix[3 * t + 1], c = ix[3 * t + 2]; if (a >= N || b >= N || c >= N) { lo[t] = hi[t] = -1; continue; }
                Vec p = pos(a), q = pos(b), r = pos(c); float e0 = (q - p).Length, e1 = (r - q).Length, e2 = (p - r).Length;
                lo[t] = Math.Min(e0, Math.Min(e1, e2)); hi[t] = Math.Max(e0, Math.Max(e1, e2));
                // half of a rectangle: a wide strap or belt, made that way on purpose (the angle at the longest side is right)
                float m = hi[t], s1 = e0 + e1 + e2 - m - lo[t], s0 = lo[t]; square[t] = m > 0 && Math.Abs(s0 * s0 + s1 * s1 - m * m) < 0.07f * m * m;
            }
            var l = lo.Where(x => x > 0).OrderBy(x => x).ToList(); var h = hi.Where(x => x > 0).OrderBy(x => x).ToList(); if (l.Count < 200) return;
            float l50 = l[l.Count / 2], h50 = h[h.Count / 2];
            if (!(l50 < 0.01f && l50 < 0.35f * h50)) return;          // not made of thin ribbons
            float wide = Math.Max(10 * l50, 0.02f); var drop = new bool[T]; int n = 0;
            // corners of the thin straps: a sheet spanned between them is never a strap of its own
            var thin = new bool[N]; for (int t = 0; t < T; t++) if (lo[t] >= 0 && lo[t] <= wide) for (int k = 0; k < 3; k++) thin[ix[3 * t + k]] = true;
            for (int t = 0; t < T; t++)
            {
                if (!(lo[t] > wide && hi[t] > 5 * h50)) continue;
                bool touches = thin[ix[3 * t]] || thin[ix[3 * t + 1]] || thin[ix[3 * t + 2]];
                if (square[t] && !touches) continue;
                drop[t] = true; n++;
            }
            if (n == 0 || n > T * 0.12) return;
            int kept = 0; for (int t = 0; t < T; t++) { if (drop[t]) continue; for (int k = 0; k < 3; k++) ix[3 * kept + k] = ix[3 * t + k]; kept++; }
            me.IndexCount = kept * 3; me.LostTriangles += n; me.Note += ", " + n + " sheets spanned across its straps left out";
        }
    }
}
