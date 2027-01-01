using System;
using System.Collections.Generic;

namespace R3E
{
    public unsafe sealed partial class ZeroFill
    {
        /// <summary>
        /// Zeros are put back by the rule alone. What is still missing then was taken from long repeats of plain paint, always the same few
        /// bytes at a time, and everything behind such a place stands shifted. The shifts are searched in steps of that size.
        /// </summary>
        public bool StretchAndStep(byte[] s, int lead)
        {
            if (unc) return false; int n0 = s.Length, miss = Total + lead - n0; if (miss <= 0) return false; var at = new List<int>(); var len = new List<int>();
            for (int i = 0; i < n0;) { if (s[i] != 0) { i++; continue; } int e = i; while (e < n0 && s[e] == 0) e++; if (e - i > 32) { at.Add(i); len.Add(e - i); } i = e; }
            byte[] best = null; bool[] put = null; double low = 2; int runs = 0;
            for (int rate = 1; rate <= 24; rate++)
            {
                int sum = 0; var add = new int[at.Count]; for (int r = 0; r < at.Count; r++) { int x = len[r]; while (x - Cut(x, rate) < len[r]) x++; if (x + 1 - Cut(x + 1, rate) == len[r]) x++; add[r] = x - len[r]; sum += add[r]; }
                int rest = miss - sum; if (rest < -60) break; if (rest > 1500) continue; if (rest == 0) continue; Check();
                var full = new byte[n0 + sum]; var mark = new bool[n0 + sum]; int o = 0, p = 0; for (int r = 0; r < at.Count; r++) { int to = at[r] + len[r]; Buffer.BlockCopy(s, p, full, o, to - p); o += to - p; p = to; for (int q = 0; q < add[r]; q++) mark[o++] = true; } Buffer.BlockCopy(s, p, full, o, n0 - p);
                if (!Steps(full, mark, lead, rate, rest, null)) continue; double d = Disagreement(0, 3);
                // a shift by whole blocks shows only against the next smaller level
                for (int turn = 0; turn < 3 && d < 0.3 && d > 0.008; turn++) { byte[] a = Out; bool[] b = Put; var look = new byte[Total + 16]; for (int q = Math.Min(5, Levels.Count - 1); q > 0; q--) Guide(q, look); if (!Steps(full, mark, lead, rate, rest, look)) { Out = a; Put = b; break; } double e = Disagreement(0, 3); if (e >= d) { Out = a; Put = b; break; } d = e; } if (d < low) { low = d; best = Out; put = Put; runs = at.Count + rest / rate; Rate = rate; if (low < 0.01) break; }
            }
            if (best == null) return false; Out = best; Put = put; Runs = runs; Exact = true; src = s; n = s.Length; Left = 0; return true;
        }

        /// <summary>
        /// Block by block: go on, or say that something was shortened here. A step has the usual size; one byte more or less happens where the
        /// length of a run of zeros had two answers. Only shifts close to the best one so far are followed.
        /// </summary>
        bool Steps(byte[] f, bool[] mark, int lead, int step, int rest, byte[] look)
        {
            int m = f.Length - lead, blocks = Total / BB, co = Kind == 2 ? 8 : 0, Band = Math.Max(96, Math.Abs(rest) + 64 & ~1); bool all = (long)blocks * Band <= 640000000; if (!all) Band = 256; var bad = new float[m];
            fixed (byte* S0 = f)
            {
                byte* S = S0 + lead; for (int i = 0; i + BB <= m; i++)
                {
                    byte* c = S + i + co; int a = c[0] | c[1] << 8, b = c[2] | c[3] << 8; float v = a < b ? 14 : 0; v += (Math.Abs((a >> 11) - (b >> 11)) + Math.Abs((a >> 5 & 63) - (b >> 5 & 63)) * 0.5f + Math.Abs((a & 31) - (b & 31))) * 0.15f;
                    if (i >= BB) { byte* d = c - BB; int e = d[0] | d[1] << 8, g = d[2] | d[3] << 8; v += Math.Min(16, (Math.Abs((a >> 11) - (e >> 11)) + Math.Abs((a >> 5 & 63) - (e >> 5 & 63)) * 0.5f + Math.Abs((a & 31) - (e & 31)) + Math.Abs((b >> 11) - (g >> 11)) + Math.Abs((b >> 5 & 63) - (g >> 5 & 63)) * 0.5f + Math.Abs((b & 31) - (g & 31))) * 0.4f); } bad[i] = v;
                }
            }
            byte[] avg = null; int upTo = 0; if (look != null) { src = f; n = f.Length; avg = Averages(); Level last = Levels[Math.Min(4, Levels.Count - 2)]; upTo = (last.Off + last.Size) / BB; }
            int[] by = { 0, step, 1, -1, 2, -2, step + 1, step - 1 }; float[] pay = { 0, 40, 45, 45, 70, 70, 60, 60 }; int ways = step < 4 ? 2 : 8;
            var cost = new float[Band]; var next = new float[Band]; for (int j = 0; j < Band; j++) cost[j] = Inf; int lo = all ? Math.Min(0, rest) - 24 : -Band / 2; cost[-lo] = 0; var los = new int[blocks + 1]; var back = new byte[blocks][]; los[0] = lo;
            for (int k = 0; k < blocks; k++)
            {
                if ((k & 4095) == 0) Check(); int best = Best(cost); int nlo = lo; if (!all && best < Band / 4 || !all && best > Band * 3 / 4) nlo = lo + best - Band / 2; var way = back[k] = new byte[Band / 2];
                int r = k * BB + co; bool seen = k < upTo; int l0 = seen ? look[r] : 0, l1 = seen ? look[r + 1] : 0, l2 = seen ? look[r + 2] : 0; float cheap = cost[Best(cost)] + 400; int from0 = nlo - lo;
                fixed (float* C = cost) fixed (float* X = next) fixed (float* G = bad) fixed (byte* A = avg) fixed (byte* W = way)
                    for (int j = 0; j < Band; j++)
                    {
                        int at = from0 + j; float own = at >= 0 && at < Band ? C[at] : Inf; int code = 0; for (int w = 1; w < ways; w++) { int q = at - by[w]; if (q < 0 || q >= Band) continue; float v = C[q] + pay[w]; if (v < own) { own = v; code = w; } }
                        if (own > cheap) { X[j] = Inf; continue; } int d = nlo + j, i = k * BB - d;
                        if (i < 0) own += 6; else if (i + BB > m) own += 40; else { own += G[i]; if (seen) { byte* p = A + (lead + i + co) * 3; int e0 = p[0] - l0, e1 = p[1] - l1, e2 = p[2] - l2; float v = ((e0 < 0 ? -e0 : e0) + (e1 < 0 ? -e1 : e1) + (e2 < 0 ? -e2 : e2)) * 0.12f; own += v < 14 ? v : 14; } }
                        X[j] = own; W[j >> 1] |= (byte)(code << ((j & 1) * 4));
                    }                var t = cost; cost = next; next = t; lo = nlo; los[k + 1] = lo;
            }
            int end = rest; if (end < lo || end >= lo + Band || cost[end - lo] >= Inf) return false; var shift = new int[blocks]; for (int k = blocks - 1, d = end; k >= 0; k--) { shift[k] = d; int j = d - los[k + 1]; d -= by[back[k][j >> 1] >> ((j & 1) * 4) & 15]; }
            Out = new byte[Total]; Put = new bool[Total];
            for (int k = 0; k < blocks; k++)
            {
                int d = shift[k], was = k == 0 ? 0 : shift[k - 1], b0 = k * BB - d; bool torn = d != was && k > 0;
                // the block in which the step falls repeats the one before it
                for (int j = 0; j < BB; j++) { int o = k * BB + j, i = b0 + j; if (torn && (b0 < 0 || b0 + BB > m || bad[b0] > 9) || i < 0 || i >= m) { Out[o] = o >= BB ? Out[o - BB] : (byte)0; Put[o] = true; } else { Out[o] = f[lead + i]; Put[o] = mark[lead + i]; } }
            }
            return true;
        }
    }
}