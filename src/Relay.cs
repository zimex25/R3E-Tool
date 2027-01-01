// Parts with holes in the points and in the triangle list: both are read as runs of good data, and every run is put where its triangles lie right.
using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
	public sealed partial class Archive
	{
		[ThreadStatic] private static long askedNext; [ThreadStatic] private static string why;
		private unsafe bool Holds(Mesh m, byte* S, long x, int want)
		{
			for (int k = 0; k < want; k++)
			{
				if (!Good(m, S + x + (long)k * m.Stride))
				{
					return false;
				}
			}
			return true;
		}

		private bool Lawful(long rest, int st)
		{
			for (int k = 1; k <= 8; k++)
			{
				if (Gap(k) % st == rest || (gapRate == 256 && (256 * k - 1) % st == rest))
				{
					return true;
				}
			}
			return false;
		}


		private static unsafe double Longest(Mesh m, byte* b, uint i, uint j, uint k)
		{
			float* p = (float*)(b + (long)i * m.Stride + m.PosAt);
			float* q = (float*)(b + (long)j * m.Stride + m.PosAt);
			float* r = (float*)(b + (long)k * m.Stride + m.PosAt);
			return Math.Max(new Vec(p[0] - q[0], p[1] - q[1], p[2] - q[2]).Length, Math.Max(new Vec(p[0] - r[0], p[1] - r[1], p[2] - r[2]).Length, new Vec(r[0] - q[0], r[1] - q[1], r[2] - q[2]).Length));
		}

		private static unsafe double Lean(Mesh m, byte* b, uint i, uint j, uint k)
		{
			if (i == j || j == k || i == k)
			{
				return 0.25;
			}
			byte* p = b + (long)i * m.Stride;
			byte* q = b + (long)j * m.Stride;
			byte* r = b + (long)k * m.Stride;
			float* f = (float*)(p + m.PosAt);
			float* g = (float*)(q + m.PosAt);
			float* h = (float*)(r + m.PosAt);
			Vec c = Vec.Cross(new Vec(*g - *f, g[1] - f[1], g[2] - f[2]), new Vec(*h - *f, h[1] - f[1], h[2] - f[2]));
			float l = c.Length;
			if (l < 1E-12f)
			{
				return 0.25;
			}
			f = (float*)(p + m.NormalAt);
			g = (float*)(q + m.NormalAt);
			h = (float*)(r + m.NormalAt);
			double s = Math.Abs(c.X * *f + c.Y * f[1] + c.Z * f[2]) + Math.Abs(c.X * *g + c.Y * g[1] + c.Z * g[2]) + Math.Abs(c.X * *h + c.Y * h[1] + c.Z * h[2]);
			return 1.0 - Math.Min(1.0, s / (3.0 * (double)l));
		}


		// How many triangles of the file lie right: along their points' directions (+1) or across them (-1).
		private unsafe int Sound(Mesh m)
		{
			byte* v = m.Own.Ptr;
			uint* ix = (uint*)(v + (long)m.VertexCount * (long)m.Stride);
			bool[] gone = new bool[m.IndexCount / 3];
			HashSet<int> lost = new HashSet<int>();
			if (m.Harm != null)
			{
				lost = m.Harm.Points;
				foreach (int[] r in m.Harm.Ranges)
				{
					for (int t = r[0] / 3; t < gone.Length && 3 * t < r[1]; t++)
					{
						gone[t] = true;
					}
				}
			}
			int sum = 0;
			for (int t = 0; t < gone.Length; t++)
			{
				uint a = ix[3 * t];
				uint b = ix[3 * t + 1];
				uint c = ix[3 * t + 2];
				if (gone[t] || a >= m.VertexCount || b >= m.VertexCount || c >= m.VertexCount || a == b || b == c || a == c || lost.Contains((int)a) || lost.Contains((int)b) || lost.Contains((int)c))
				{
					continue;
				}
				sum += (Lean(m, v, a, b, c) < 0.4) ? 1 : -1;
			}
			return sum;
		}

		// Mean longest side of the readable triangles: a wrong layout ties far points together.
		private unsafe double Spread(Mesh m)
		{
			byte* v = m.Own.Ptr;
			uint* ix = (uint*)(v + (long)m.VertexCount * (long)m.Stride);
			HashSet<int> lost = (m.Harm == null) ? new HashSet<int>() : m.Harm.Points;
			double sum = 0.0;
			int n = 0;
			for (int t = 0; t < m.IndexCount / 3; t++)
			{
				uint a = ix[3 * t];
				uint b = ix[3 * t + 1];
				uint c = ix[3 * t + 2];
				if (a >= m.VertexCount || b >= m.VertexCount || c >= m.VertexCount || a == b || b == c || a == c || lost.Contains((int)a) || lost.Contains((int)b) || lost.Contains((int)c))
				{
					continue;
				}
				double d = Longest(m, v, a, b, c);
				if (d < 1E5)
				{
					sum += d;
					n++;
				}
			}
			return (n == 0) ? 0.0 : (sum / (double)n);
		}

		// The end of a torn triangle list: the last place in front of the next record with varied, valid numbers before it.
		private unsafe long TornEnd(Mesh m, long next)
		{
			byte* S = P + m.VertexOffset;
			long most = Math.Min(next - m.VertexOffset, Data.Length - m.VertexOffset);
			for (long h = most; h > most - 300 && h > 4 * 40; h--)
			{
				uint* ix = (uint*)(S + h - 120);
				HashSet<uint> seen = new HashSet<uint>();
				bool ok = true;
				for (int i = 0; i < 30 && ok; i++)
				{
					ok = ix[i] < m.VertexCount;
					seen.Add(ix[i]);
				}
				if (ok && seen.Count >= 8)
				{
					return h;
				}
			}
			return -1L;
		}

		// How well triangles fit together when the list is read from here: edges that two triangles share, one each way.
		private static unsafe double Knit(byte* at, int count, int phase)
		{
			Dictionary<long, int> e = new Dictionary<long, int>(Mix.It);
			uint* ix = (uint*)at;
			int n = 0;
			for (int i = phase; i + 2 < count && n < 4000; i += 3)
			{
				n++;
				for (int k = 0; k < 3; k++)
				{
					long key = ((long)ix[i + k] << 32) | ix[i + (k + 1) % 3];
					int c;
					e.TryGetValue(key, out c);
					e[key] = c + 1;
				}
			}
			int good = 0;
			foreach (KeyValuePair<long, int> x in e)
			{
				if ((x.Key >> 32) == (x.Key & 0xFFFFFFFFL) || x.Value > 1)
				{
					good -= x.Value;
				}
				else if (e.ContainsKey((x.Key << 32) | (long)((ulong)x.Key >> 32)))
				{
					good++;
				}
			}
			return (n == 0) ? 0.0 : ((double)good / (3.0 * (double)n));
		}

		// does the triangle list begin between these places
		private static unsafe bool Listing(byte* S, long from, long to, int N)
		{
			for (long x = from; x <= to; x++)
			{
				uint* ix = (uint*)(S + x);
				int n = 0;
				int varied = 0;
				while (n < 24 && ix[n] < N)
				{
					varied += (n > 0 && ix[n] != ix[n - 1]) ? 1 : 0;
					n++;
				}
				if (n == 24 && varied > 12)
				{
					return true;
				}
			}
			return false;
		}

		private bool Fair(long hole)
		{
			return hole > 0 && (hole % 256 == 255 || hole % 255 == 0 || IsGap(hole));
		}

		// Parts with holes in the points and in the triangle list.
		// Both are read as runs of good data; every run is then put where its triangles lie right.
		private unsafe bool Relay(Mesh m)
		{
			int N = m.VertexCount;
			int NI = m.IndexCount;
			int st = m.Stride;
			if (m.NormalAt < 0 || m.Units.Length == 0 || NI < 60 || N < 40 || (m.Own != null && m.Harm == null))
			{
				return false;
			}
			long have = TornEnd(m, askedNext);
			long miss = (long)N * st + 4L * NI - have;
			why = "end " + have + " miss " + miss;
			if (have < 64 || miss <= 0 || miss > have)
			{
				return false;
			}
			byte* S = P + m.VertexOffset;
			// 1. runs of points
			List<long> start = new List<long>();
			List<int> size = new List<int>();
			long o = 0L;
			while (o + st <= have)
			{
				int n = 0;
				while (n < N && o + (long)(n + 1) * st <= have && Good(m, S + o + (long)n * st))
				{
					n++;
				}
				if (n > 0)
				{
					start.Add(o);
					size.Add(n);
				}
				o += (long)n * st;
				if (Listing(S, o, Math.Min(have - 100, o + 2 * st + 8), N))
				{
					break;
				}
				long next = -1L;
				for (int wide = 0; wide < 2 && next < 0; wide++)
				{
					long stop = Math.Min(have - 4L * st, o + ((wide == 0) ? 2 : 24) * (long)st);
					for (long x = o + 1; x <= stop && next < 0; x++)
					{
						if (!Holds(m, S, x, 4))
						{
							continue;
						}
						double top = 0.0;
						for (long y = x; y < x + st && y < have - 4L * st; y++)
						{
							int len = 0;
							while (len < 300 && y + (long)(len + 1) * st <= have && Good(m, S + y + (long)len * st))
							{
								len++;
							}
							double mark = (double)len * (Lawful(((o - y) % st + st) % st, st) ? 20.0 : 1.0);
							if (len >= 4 && mark > top)
							{
								top = mark;
								next = y;
							}
						}
					}
				}
				if (next < 0)
				{
					break;
				}
				o = next;
			}
			int R = start.Count;
			if (R < 1 || R > 400)
			{
				return false;
			}
			if (start[0] > 0L)
			{
				start.Insert(0, 0L);
				size.Insert(0, 0);
				R++;
			}
			long tail = start[R - 1] + (long)size[R - 1] * st;
			// 2. runs of the triangle list
			List<long> from = new List<long>();
			List<int> count = new List<int>();
			o = tail;
			while (o + 4 <= have)
			{
				long best = -1L;
				int most = 0;
				for (long x = o; x < Math.Min(have - 3, o + 2 * st + 8); x++)
				{
					int n = 0;
					uint* ix = (uint*)(S + x);
					while (n < 40 && x + 4L * (n + 1) <= have && ix[n] < N)
					{
						n++;
					}
					if (n >= 12 || x + 4L * n == have)
					{
						for (long y = x; y < x + 4 && y < have - 3; y++)
						{
							n = 0;
							ix = (uint*)(S + y);
							while (y + 4L * (n + 1) <= have && ix[n] < N)
							{
								n++;
							}
							if (n > most)
							{
								most = n;
								best = y;
							}
						}
						break;
					}
				}
				if (best < 0 || from.Count > 200)
				{
					why += " list breaks at " + o;
					return false;
				}
				from.Add(best);
				count.Add(most);
				o = best + 4L * most;
			}
			int K = from.Count;
			if (K == 0 || from[K - 1] + 4L * count[K - 1] != have)
			{
				return false;
			}
			// numbers at the edge of a hole can be half of one and half of another
			bool joined = from[0] == tail;
			int[] phase = new int[K];
			for (int k = 0; k < K; k++)
			{
				if (k == K - 1)
				{
					phase[k] = ((count[k] - NI) % 3 + 3) % 3 == 0 ? 0 : (3 - (((NI - count[k]) % 3) + 3) % 3) % 3;
				}
				else if (k == 0 && joined)
				{
					phase[k] = 0;
				}
				else
				{
					double top = double.MinValue;
					for (int p = 0; p < 3; p++)
					{
						double v = Knit(S + from[k], count[k], p);
						if (v > top)
						{
							top = v;
							phase[k] = p;
						}
					}
				}
			}
			// 3. the triangles we can read
			List<int> a = new List<int>();
			List<int> b = new List<int>();
			List<int> c = new List<int>();
			for (int k = 0; k < K; k++)
			{
				uint* ix = (uint*)(S + from[k]);
				int last = (k == K - 1) ? count[k] : (count[k] - 1);
				for (int i = phase[k] + ((k == 0 && joined) ? 0 : 0); i + 2 < last; i += 3)
				{
					a.Add((int)ix[i]);
					b.Add((int)ix[i + 1]);
					c.Add((int)ix[i + 2]);
				}
			}
			int T = a.Count;
			int[] lo = new int[T];
			int[] hi = new int[T];
			int[] order = new int[T];
			for (int t = 0; t < T; t++)
			{
				lo[t] = Math.Min(a[t], Math.Min(b[t], c[t]));
				hi[t] = Math.Max(a[t], Math.Max(b[t], c[t]));
				order[t] = t;
			}
			int[] keys = (int[])lo.Clone();
			Array.Sort(keys, order);
			long listed = 0L;
			for (int k = 0; k < K; k++)
			{
				listed += 4L * count[k];
			}
			// bytes that can miss in front of the triangle list
			long front = joined ? ((long)N * st - tail) : Math.Min(miss, (long)N * st - tail);
			if (front < 0)
			{
				why += " points too long";
				return false;
			}
			int range = (int)(front / st) + 1;
			if ((long)T * range > 600000000L)
			{
				return false;
			}
			List<float> steps = new List<float>();
			for (int r = 0; r < R; r++)
			{
				for (int k = 0; k + 1 < size[r]; k++)
				{
					float* p = (float*)(S + start[r] + (long)k * st + m.PosAt);
					float* q = (float*)(S + start[r] + (long)(k + 1) * st + m.PosAt);
					steps.Add(new Vec(p[0] - q[0], p[1] - q[1], p[2] - q[2]).Length);
				}
			}
			steps.Sort();
			double usual = (steps.Count == 0) ? 1.0 : Math.Max(1E-6, (double)steps[steps.Count / 2]);
			if (R == 1 && joined && front > 0 && front % st == 0)
			{
				List<int> cuts = Unseen(m, S + start[0], size[0], (int)(front / st), a, b, c, lo, order, usual);
				if (cuts != null)
				{
					long s0 = start[0];
					int n0 = size[0];
					start.Clear();
					size.Clear();
					int f = 0;
					foreach (int x in cuts.Concat(new int[1] { n0 }))
					{
						start.Add(s0 + (long)f * st);
						size.Add(x - f);
						f = x;
					}
					R = start.Count;
					why += " unseen " + string.Join(",", cuts.Select((int x) => x.ToString()).ToArray());
				}
			}
			int[] low = new int[R];
			double[,] best2 = new double[R, range + 1];
			int[,] back = new int[R, range + 1];
			for (int r = 0; r < R; r++)
			{
				low[r] = (int)(start[r] / st);
				for (int d = 0; d <= range; d++)
				{
					best2[r, d] = double.NegativeInfinity;
					int f = low[r] + d;
					if (f + size[r] > N || (r == 0 && d > 0) || (r == R - 1 && joined && f + size[r] != N))
					{
						continue;
					}
					double top = (r == 0) ? 0.0 : double.NegativeInfinity;
					if (r > 0)
					{
						long here = (long)f * st - start[r];
						for (int e = 0; e <= range; e++)
						{
							if (double.IsNegativeInfinity(best2[r - 1, e]))
							{
								continue;
							}
							long hole = here - ((long)(low[r - 1] + e) * st - start[r - 1]);
							if (hole <= 0)
							{
								continue;
							}
							double v = best2[r - 1, e] + (Fair(hole) ? 0.6 : 0.0) - 0.0001 * (double)hole / st;
							if (v > top)
							{
								top = v;
								back[r, d] = e;
							}
						}
					}
					if (double.IsNegativeInfinity(top))
					{
						continue;
					}
					int at = Array.BinarySearch(keys, f);
					if (at < 0)
					{
						at = ~at;
					}
					while (at > 0 && keys[at - 1] >= f)
					{
						at--;
					}
					byte* q = S + start[r] - (long)f * st;
					for (; at < T && keys[at] < f + size[r]; at++)
					{
						int t = order[at];
						if (hi[t] < f + size[r])
						{
							top += 0.25 - Lean(m, q, (uint)a[t], (uint)b[t], (uint)c[t]) - 0.15 * Math.Min(1.0, Longest(m, q, (uint)a[t], (uint)b[t], (uint)c[t]) / (12.0 * usual));
						}
					}
					best2[r, d] = top;
				}
			}
			int end = -1;
			double high = double.NegativeInfinity;
			for (int d = 0; d <= range; d++)
			{
				if (best2[R - 1, d] > high)
				{
					high = best2[R - 1, d];
					end = d;
				}
			}
			if (end < 0)
			{
				why += " no place";
				return false;
			}
			int[] first = new int[R];
			for (int r = R - 1; r >= 0; r--)
			{
				first[r] = low[r] + end;
				end = back[r, end];
			}
			settled = false;
			if (R > 2 && !noSettle)
			{
				string moved = Settle(m, S, start, size, first, a, b, c, usual, joined);
				settled = moved != "";
				why += moved;
			}
			// 4. places in the triangle list: in order, with holes of a lawful size where possible
			int[] place = new int[K];
			long lost = (long)first[R - 1] * st - start[R - 1];
			for (int k = 0; k < K; k++)
			{
				if (k == K - 1)
				{
					place[k] = NI - count[k];
				}
				else if (k == 0 && joined)
				{
					place[k] = 0;
				}
				else
				{
					int want = (3 - phase[k]) % 3;
					int least = (k == 0) ? 0 : (place[k - 1] + count[k - 1]);
					int plain = -1;
					place[k] = -1;
					for (int i = least; i < least + 1600 && i + count[k] <= NI; i++)
					{
						long hole = (long)N * st + 4L * i - from[k] - lost;
						if (i % 3 != want || hole <= 0)
						{
							continue;
						}
						if (plain < 0)
						{
							plain = i;
						}
						if (Fair(hole))
						{
							place[k] = i;
							break;
						}
					}
					if (place[k] < 0)
					{
						place[k] = plain;
					}
					if (place[k] < 0)
					{
						why += " no place in list";
						return false;
					}
				}
				if (k > 0 && place[k] < place[k - 1] + count[k - 1])
				{
					// too little room: close up the runs before it
					int room = place[k];
					for (int j = k - 1; j >= 0; j--)
					{
						int to = room - count[j];
						to -= ((to - (3 - phase[j]) % 3) % 3 + 3) % 3;
						place[j] = Math.Min(place[j], to);
						room = place[j];
						if (room < 0 || (j == 0 && joined && place[0] != 0))
						{
							why += " list too long";
							return false;
						}
					}
				}
				lost = (long)N * st + 4L * place[k] - from[k];
			}
			// 5. put it together
			long all = (long)N * st + 4L * NI;
			NativeBuffer own = new NativeBuffer(all);
			for (long i = 0L; i < all; i++)
			{
				own.Ptr[i] = 0;
			}
			bool[] known = new bool[N];
			Damage harm = new Damage();
			List<Hole> holes = new List<Hole>();
			for (int r = 0; r < R; r++)
			{
				NativeBuffer.Copy(S + start[r], own.Ptr + (long)first[r] * st, (long)size[r] * st);
				for (int i = 0; i < size[r]; i++)
				{
					known[first[r] + i] = true;
				}
				if (r > 0)
				{
					harm.Maybe.Add(first[r]);
					int e = first[r - 1] + size[r - 1];
					holes.Add(new Hole { At = (long)e * st, Resume = (long)first[r] * st, Size = (int)((long)first[r] * st - start[r] - ((long)first[r - 1] * st - start[r - 1])), Points = true });
					long s0 = start[r - 1] + (long)size[r - 1] * st;
					long left = start[r] - s0;
					if (left >= 12 && left < 2 * st && first[r] > e)
					{
						byte[] rest = new byte[left];
						for (int i = 0; i < left; i++)
						{
							rest[i] = S[s0 + i];
						}
						harm.Cuts.Add(new Cut { First = e, Last = first[r] - 1, Left = rest });
						if (m.PosAt == 0)
						{
							Hint(harm, e, S + s0);
						}
						foreach (int f in m.Floats)
						{
							if (f > 0 && f + 12 <= st && st - f <= left)
							{
								Hint(harm, first[r] - 1, S + start[r] - st + f);
							}
						}
					}
				}
			}
			for (int i = 0; i < N; i++)
			{
				if (!known[i])
				{
					harm.Points.Add(i);
				}
			}
			harm.Maybe.ExceptWith(harm.Points);
			uint* list = (uint*)(own.Ptr + (long)N * st);
			int done = 0;
			for (int k = 0; k < K; k++)
			{
				NativeBuffer.Copy(S + from[k], (byte*)(list + place[k]), 4L * count[k]);
				int begin = (place[k] + 2) / 3 * 3;
				if (begin > done)
				{
					harm.Ranges.Add(new int[2] { done, begin });
				}
				done = (k == K - 1) ? NI : ((place[k] + count[k] - 1) / 3 * 3);
			}
			foreach (int[] r in harm.Ranges)
			{
				for (int i = r[0]; i < r[1]; i++)
				{
					list[i] = 0u;
				}
			}
			NativeBuffer wasOwn = m.Own;
			Damage wasHarm = m.Harm;
			int was = (wasOwn == null) ? int.MinValue : Sound(m);
			double wide0 = (wasOwn == null) ? 0.0 : Spread(m);
			m.Own = own;
			m.Harm = harm;
			int now = Sound(m);
			double wide1 = Spread(m);
			bool wider = wasOwn != null && wide1 > wide0 * (settled ? 1.0 : 1.02);
			why += " spread " + wide0.ToString("0.####") + " -> " + wide1.ToString("0.####");
			why += " runs " + R + "/" + K + " lost " + harm.Points.Count + " points " + harm.Ranges.Sum((int[] r) => r[1] - r[0]) / 3 + " triangles";
			if (Environment.GetEnvironmentVariable("R3E_TRACE") != null)
			{
				Console.Error.WriteLine("relay " + Bare(m) + " @" + m.VertexOffset + "+" + m.VertexCount + " sound " + was + " -> " + now + " of " + NI / 3 + " " + why);
			}
			if ((wasOwn == null) ? ((double)now < 0.5 * (double)(NI / 3)) : (wider || now <= was + Math.Max(2, NI / 3 / 300)))
			{
				m.Own = wasOwn;
				m.Harm = wasHarm;
				own.Dispose();
				return false;
			}
			if (wasOwn != null)
			{
				wasOwn.Dispose();
			}
			float* sp = (float*)(S + have);
			if (m.Sphere == null)
			{
				m.Sphere = new float[4] { sp[0], sp[1], sp[2], sp[3] };
			}
			sizes = holes;
			m.LostSet = harm.Points.ToArray();
			m.Gaps = Math.Max(1, R + K - 2 + (joined ? 0 : 1));
			m.Intact = true;
			m.Problem = null;
			m.Note = m.Gaps + ((m.Gaps == 1) ? " gap rebuilt" : " gaps rebuilt");
			return true;
		}

		// Second look at the places of the runs, now with the triangles that tie different runs together.
		private unsafe string Settle(Mesh m, byte* S, List<long> start, List<int> size, int[] first, List<int> a, List<int> b, List<int> c, double usual, bool joined)
		{
			int R = first.Length;
			int N = m.VertexCount;
			int st = m.Stride;
			int T = a.Count;
			int[] lo = new int[T];
			int[] hi = new int[T];
			for (int t = 0; t < T; t++)
			{
				lo[t] = Math.Min(a[t], Math.Min(b[t], c[t]));
				hi[t] = Math.Max(a[t], Math.Max(b[t], c[t]));
			}
			long[] at = new long[N];
			for (int i = 0; i < N; i++)
			{
				at[i] = -1L;
			}
			for (int r = 0; r < R; r++)
			{
				for (int i = 0; i < size[r]; i++)
				{
					at[first[r] + i] = start[r] + (long)i * st;
				}
			}
			int moves = 0;
			for (int turn = 0; turn < 3; turn++)
			{
				bool any = false;
				for (int wide = 1; wide <= 3; wide++)
				{
					for (int r = 1; r + wide - 1 < R; r++)
					{
						int e = r + wide - 1;
						if (e == R - 1 && joined)
						{
							break;
						}
						int least = first[r - 1] + size[r - 1] - first[r];
						int most = ((e == R - 1) ? N : first[e + 1]) - (first[e] + size[e]);
						least = Math.Max(least, -200);
						most = Math.Min(most, 200);
						if (most <= least)
						{
							continue;
						}
						int bottom = first[r] + least;
						int top = first[e] + size[e] + most;
						List<int> near = new List<int>();
						for (int t = 0; t < T; t++)
						{
							if ((a[t] >= bottom && a[t] < top) || (b[t] >= bottom && b[t] < top) || (c[t] >= bottom && c[t] < top))
							{
								near.Add(t);
							}
						}
						if (near.Count == 0 || (long)near.Count * (most - least) > 4000000L)
						{
							continue;
						}
						double best = double.NegativeInfinity;
						double now = 0.0;
						int pick = 0;
						for (int d = least; d <= most; d++)
						{
							long before = (long)(first[r] + d) * st - start[r] - ((long)first[r - 1] * st - start[r - 1]);
							long after = (e == R - 1) ? 255L : ((long)first[e + 1] * st - start[e + 1] - ((long)(first[e] + d) * st - start[e]));
							if (before <= 0 || after <= 0)
							{
								continue;
							}
							for (int i = bottom; i < top; i++)
							{
								at[i] = -1L;
							}
							for (int q = r; q <= e; q++)
							{
								for (int i = 0; i < size[q]; i++)
								{
									at[first[q] + d + i] = start[q] + (long)i * st;
								}
							}
							double v = (Fair(before) ? 0.6 : 0.0) + (Fair(after) ? 0.6 : 0.0);
							foreach (int t in near)
							{
								v += Tied(m, S, at[a[t]], at[b[t]], at[c[t]], usual);
							}
							if (d == 0)
							{
								now = v;
							}
							if (v > best)
							{
								best = v;
								pick = d;
							}
						}
						if (best < now + 0.5)
						{
							pick = 0;
						}
						for (int i = bottom; i < top; i++)
						{
							at[i] = -1L;
						}
						for (int q = r; q <= e; q++)
						{
							first[q] += pick;
							for (int i = 0; i < size[q]; i++)
							{
								at[first[q] + i] = start[q] + (long)i * st;
							}
						}
						if (pick != 0)
						{
							moves++;
							any = true;
						}
					}
				}
				if (!any)
				{
					break;
				}
			}
			return (moves == 0) ? "" : (" settled " + moves);
		}

		// One triangle between points at any place in the file.
		private static unsafe double Tied(Mesh m, byte* S, long a, long b, long c, double usual)
		{
			if (a < 0 || b < 0 || c < 0 || a == b || b == c || a == c)
			{
				return 0.0;
			}
			float* f = (float*)(S + a + m.PosAt);
			float* g = (float*)(S + b + m.PosAt);
			float* h = (float*)(S + c + m.PosAt);
			Vec p = new Vec(f[0], f[1], f[2]);
			Vec q = new Vec(g[0], g[1], g[2]);
			Vec r = new Vec(h[0], h[1], h[2]);
			Vec n = Vec.Cross(q - p, r - p);
			double l = n.Length;
			if (l < 1E-12)
			{
				return 0.0;
			}
			double longest = Math.Max((q - p).Length, Math.Max((r - q).Length, (p - r).Length));
			double s = 0.0;
			f = (float*)(S + a + m.NormalAt);
			g = (float*)(S + b + m.NormalAt);
			h = (float*)(S + c + m.NormalAt);
			s += Math.Abs(n.X * f[0] + n.Y * f[1] + n.Z * f[2]);
			s += Math.Abs(n.X * g[0] + n.Y * g[1] + n.Z * g[2]);
			s += Math.Abs(n.X * h[0] + n.Y * h[1] + n.Z * h[2]);
			return 0.25 - (1.0 - Math.Min(1.0, s / (3.0 * l))) - 0.15 * Math.Min(1.0, longest / (12.0 * usual));
		}

		// Holes of whole points leave no seam. They show only in the triangles: from the hole on, all numbers are too high.
		// Gives the places in the file (point numbers) where points are missing.
		private unsafe List<int> Unseen(Mesh m, byte* q, int have, int miss, List<int> a, List<int> b, List<int> c, int[] lo, int[] order, double usual)
		{
			int st = m.Stride;
			int step = 0;
			for (int k = 1; k <= miss && step == 0; k++)
			{
				if (miss % k == 0 && Fair((long)k * st))
				{
					step = k;
				}
			}
			int T = a.Count;
			int D = (step == 0) ? 0 : (miss / step);
			if (D < 1 || D > 24 || T < 20)
			{
				return null;
			}
			// roughly: every triangle has one shift, and shifts only grow
			double[] best = new double[D + 1];
			int[,] from = new int[T, D + 1];
			for (int d = 1; d <= D; d++)
			{
				best[d] = double.NegativeInfinity;
			}
			for (int i = 0; i < T; i++)
			{
				int t = order[i];
				for (int d = D; d >= 0; d--)
				{
					double top = best[d];
					from[i, d] = d;
					if (d > 0 && best[d - 1] > top)
					{
						top = best[d - 1];
						from[i, d] = d - 1;
					}
					best[d] = top + Suits(m, q, have, a[t] - d * step, b[t] - d * step, c[t] - d * step, usual);
				}
			}
			int[] cut = new int[D];
			int at = D;
			for (int i = 0; i < D; i++)
			{
				cut[i] = 0;
			}
			for (int i = T - 1; i >= 0 && at > 0; i--)
			{
				int p = from[i, at];
				if (p != at)
				{
					cut[p] = Math.Max(0, lo[order[i]] - p * step);
					at = p;
				}
			}
			// then exactly, one hole at a time
			for (int turn = 0; turn < 3; turn++)
			{
				bool moved = false;
				for (int k = 0; k < D; k++)
				{
					int least = Math.Max((k == 0) ? 1 : (cut[k - 1] + 1), cut[k] - ((turn == 0) ? 400 : 60));
					int most = Math.Min((k == D - 1) ? (have - 1) : (cut[k + 1] - 1), cut[k] + ((turn == 0) ? 400 : 60));
					List<int> near = new List<int>();
					for (int t = 0; t < T; t++)
					{
						int hi = Math.Max(a[t], Math.Max(b[t], c[t]));
						if (hi >= least + k * step - 2 * step && lo[t] <= most + (k + 2) * step)
						{
							near.Add(t);
						}
					}
					double top = double.NegativeInfinity;
					int was = cut[k];
					int pick = was;
					for (int x = least; x <= most; x++)
					{
						cut[k] = x;
						double v = 0.0;
						foreach (int t in near)
						{
							v += Suits(m, q, have, Seat(a[t], cut, step), Seat(b[t], cut, step), Seat(c[t], cut, step), usual);
						}
						if (v > top)
						{
							top = v;
							pick = x;
						}
					}
					cut[k] = pick;
					moved |= pick != was;
				}
				if (!moved)
				{
					break;
				}
			}
			for (int k = 0; k < D; k++)
			{
				if (cut[k] <= ((k == 0) ? 0 : cut[k - 1]) || cut[k] >= have)
				{
					return null;
				}
			}
			return cut.ToList();
		}

		// place in the file of a point, or -1 when it is one of the missing ones
		private static int Seat(int v, int[] cut, int step)
		{
			for (int k = 0; k < cut.Length; k++)
			{
				if (v < cut[k] + k * step)
				{
					return v - k * step;
				}
				if (v < cut[k] + (k + 1) * step)
				{
					return -1;
				}
			}
			return v - cut.Length * step;
		}

		private static unsafe double Suits(Mesh m, byte* q, int have, int a, int b, int c, double usual)
		{
			if (a < 0 || b < 0 || c < 0 || a >= have || b >= have || c >= have)
			{
				return 0.0;
			}
			return 0.25 - Lean(m, q, (uint)a, (uint)b, (uint)c) - 0.15 * Math.Min(1.0, Longest(m, q, (uint)a, (uint)b, (uint)c) / (12.0 * usual));
		}

		private static unsafe void Hint(Damage harm, int v, byte* at)
		{
			float* f = (float*)at;
			if (!(Math.Abs(f[0]) + Math.Abs(f[1]) + Math.Abs(f[2]) < 10000f))
			{
				return;
			}
			List<Vec> list;
			if (!harm.Hints.TryGetValue(v, out list))
			{
				list = (harm.Hints[v] = new List<Vec>());
			}
			list.Add(new Vec(f[0], f[1], f[2]));
		}

		[ThreadStatic]
		private static bool noSettle;

		[ThreadStatic]
		private static bool settled;

		private unsafe bool Relayed(Mesh m)
		{
			try
			{
				noSettle = false;
				settled = false;
				bool r = Relay(m);
				if (!r && settled)
				{
					noSettle = true;
					r = Relay(m);
				}
				if (!r && Environment.GetEnvironmentVariable("R3E_TRACE") != null)
				{
					Console.Error.WriteLine("norelay " + Bare(m) + " " + why);
				}
				return r;
			}
			catch (Exception e)
			{
				if (Environment.GetEnvironmentVariable("R3E_TRACE") != null)
				{
					Console.Error.WriteLine("relay failed " + e.Message + " " + e.StackTrace);
				}
				return false;
			}
		}

	}
}
