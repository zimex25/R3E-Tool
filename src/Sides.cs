// Seats made whole from their other half, loose shards swept away, torn places mended from the other side of the same part.
using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
	public sealed partial class Archive
	{
		private void Seats()
		{
			foreach (Mesh m in Meshes)
			{
				if (m == null || !m.Intact || m.Helper || m.Exact || m.Gaps == 0 || m.Own == null || m.LostSet == null || m.LostSet.Length < 8 || m.NormalAt < 0 || m.PosAt < 0 || m.BoneAt >= 0 || m.IndexCount < 180 || !Bare(m).Contains("seat") || Bare(m).Contains("shadow") || Bare(m).Contains("belt"))
				{
					continue;
				}
				try
				{
					Seat(m);
				}
				catch (InvalidOperationException)
				{
				}
			}
		}

		// Of the mirrored triangles only the pieces that touch the torn edge and are not larger than what is missing.
		// Seats can carry parts on one side only; those must not appear on the other.
		private unsafe List<int> Torn(Mesh m, byte* v, uint* ix, List<int> add, float twice, int missing)
		{
			Grid rim = new Grid();
			foreach (int i in m.Rim)
			{
				if (i < m.VertexCount)
				{
					rim.Add(PosOf(v, m, i), 0.0002f);
				}
			}
			Grid spot = new Grid();
			int[] at = new int[3 * add.Count];
			for (int i = 0; i < at.Length; i++)
			{
				at[i] = spot.Add(PosOf(v, m, (int)ix[3 * add[i / 3] + i % 3]), 0.0002f);
			}
			int[] up = Enumerable.Range(0, spot.At.Count).ToArray();
			Func<int, int> top = delegate(int x)
			{
				while (up[x] != x)
				{
					x = up[x];
				}
				return x;
			};
			for (int i = 0; i < add.Count; i++)
			{
				up[top(at[3 * i])] = top(at[3 * i + 1]);
				up[top(at[3 * i + 1])] = top(at[3 * i + 2]);
			}
			List<int> take = new List<int>();
			int left = missing + missing / 4 + 2;
			foreach (IGrouping<int, int> g in Enumerable.Range(0, add.Count).GroupBy((int i) => top(at[3 * i])).OrderBy((IGrouping<int, int> x) => x.Count()))
			{
				int touch = g.SelectMany((int i) => new int[3] { at[3 * i], at[3 * i + 1], at[3 * i + 2] }).Distinct().Count((int p) => rim.Find(new Vec(twice - spot.At[p].X, spot.At[p].Y, spot.At[p].Z), 0.0019f) >= 0);
				if (touch < 2 || g.Count() > left)
				{
					continue;
				}
				left -= g.Count();
				take.AddRange(g.Select((int i) => add[i]));
			}
			return take;
		}

		// A race seat is the same left and right of its own middle. What one side lost is copied from the other side,
		// but only when the undamaged points show that the seat really is symmetric.
		private unsafe void Seat(Mesh m)
		{
			int N = m.VertexCount;
			int st = m.Stride;
			int T = m.IndexCount / 3;
			byte* v = VertexData(m);
			uint* ix = IndexData(m);
			bool[] lost = new bool[N];
			foreach (int i in m.LostSet)
			{
				if (i < N)
				{
					lost[i] = true;
				}
			}
			List<int> good = new List<int>();
			List<int> weak = new List<int>();
			List<int> odd = new List<int>();
			int cross = 0;
			bool[] used = new bool[N];
			for (int t = 0; t < T; t++)
			{
				uint a = ix[3 * t];
				uint b = ix[3 * t + 1];
				uint c = ix[3 * t + 2];
				if (lost[a] || lost[b] || lost[c] || (m.Listed != null && !m.Listed.Contains(Triple(a, b, c))))
				{
					weak.Add(t);
					continue;
				}
				Vec p0 = PosOf(v, m, (int)a);
				Vec cr = Vec.Cross(PosOf(v, m, (int)b) - p0, PosOf(v, m, (int)c) - p0);
				double cl = cr.Length;
				double top = -2.0;
				for (int k = 0; k < 3; k++)
				{
					float* f = (float*)(v + (long)ix[3 * t + k] * (long)st + m.NormalAt);
					top = Math.Max(top, (double)(cr.X * f[0] + cr.Y * f[1] + cr.Z * f[2]));
				}
				if (cl > 1E-10 && top < 0.3 * cl)
				{
					cross++;
					odd.Add(t);
					continue;
				}
				good.Add(t);
				used[a] = used[b] = used[c] = true;
			}
			if (good.Count < 40 || cross > good.Count / 20)
			{
				return;
			}
			Grid spot = new Grid();
			for (int i = 0; i < N; i++)
			{
				if (used[i])
				{
					spot.Add(PosOf(v, m, i), 0.0002f);
				}
			}
			List<Vec> at = spot.At;
			// the middle: many pairs of points at the same height and depth have it halfway
			int[] byY = Enumerable.Range(0, at.Count).OrderBy((int i) => at[i].Y).ToArray();
			Dictionary<int, int> votes = new Dictionary<int, int>();
			for (int i = 0; i < byY.Length; i++)
			{
				for (int j = i + 1; j < byY.Length && at[byY[j]].Y - at[byY[i]].Y < 0.0008f; j++)
				{
					Vec p = at[byY[i]];
					Vec q = at[byY[j]];
					if (Math.Abs(p.Z - q.Z) < 0.0008f && Math.Abs(p.X - q.X) > 0.02f)
					{
						int k = (int)Math.Round((p.X + q.X) * 1000f);
						for (int n = k - 1; n <= k + 1; n++)
						{
							int x;
							votes.TryGetValue(n, out x);
							votes[n] = x + 1;
						}
					}
				}
			}
			if (votes.Count == 0)
			{
				return;
			}
			KeyValuePair<int, int> best = votes.OrderByDescending((KeyValuePair<int, int> x) => x.Value).First();
			float twice = (float)best.Key / 1000f;
			List<float> sums = new List<float>();
			int left = 0;
			int right = 0;
			for (int i = 0; i < at.Count; i++)
			{
				int j = spot.Find(new Vec(twice - at[i].X, at[i].Y, at[i].Z), 0.0019f);
				if (at[i].X * 2f < twice - 0.01f)
				{
					left++;
				}
				else if (at[i].X * 2f > twice + 0.01f)
				{
					right++;
				}
				if (j >= 0 && Math.Abs(at[i].X * 2f - twice) > 0.01f)
				{
					sums.Add(at[i].X + at[j].X);
				}
			}
			int pairs = sums.Count / 2;
			bool trace = Environment.GetEnvironmentVariable("R3E_TRACE") != null;
			if (trace)
			{
				Console.Error.WriteLine("seat " + Bare(m) + " middle " + twice / 2f + " pairs " + pairs + " left " + left + " right " + right + " lost " + m.LostSet.Length + "/" + N);
			}
			if (m.Rim == null || m.Listed == null || pairs < 15 || (double)pairs < ((pairs < 30) ? 0.85 : 0.7) * (double)Math.Min(left, right))
			{
				return;
			}
			sums.Sort();
			twice = sums[sums.Count / 2];
			// mirrored triangles whose place is empty
			List<int> add = new List<int>();
			foreach (int t in good)
			{
				Vec a = PosOf(v, m, (int)ix[3 * t]);
				Vec b = PosOf(v, m, (int)ix[3 * t + 1]);
				Vec c = PosOf(v, m, (int)ix[3 * t + 2]);
				Vec o = new Vec(twice - (a.X + b.X + c.X) / 3f, (a.Y + b.Y + c.Y) / 3f, (a.Z + b.Z + c.Z) / 3f);
				bool full = false;
				foreach (int s in good)
				{
					if (PointTri(o, PosOf(v, m, (int)ix[3 * s]), PosOf(v, m, (int)ix[3 * s + 1]), PosOf(v, m, (int)ix[3 * s + 2])) < 0.004f)
					{
						full = true;
						break;
					}
				}
				if (!full)
				{
					add.Add(t);
				}
			}
			add = Torn(m, v, ix, add, twice, m.Listed.Count - good.Count);
			if (add.Count < 4)
			{
				return;
			}
			Dictionary<uint, uint> twin = new Dictionary<uint, uint>();
			List<uint> fresh = new List<uint>();
			List<uint> list = new List<uint>();
			foreach (int t in good)
			{
				list.Add(ix[3 * t]);
				list.Add(ix[3 * t + 1]);
				list.Add(ix[3 * t + 2]);
			}
			foreach (int t in add)
			{
				uint[] w = new uint[3];
				for (int k = 0; k < 3; k++)
				{
					uint i = ix[3 * t + k];
					uint n;
					if (!twin.TryGetValue(i, out n))
					{
						n = (uint)(N + fresh.Count);
						fresh.Add(i);
						twin[i] = n;
					}
					w[k] = n;
				}
				list.Add(w[0]);
				list.Add(w[2]);
				list.Add(w[1]);
			}
			int kept = 0;
			foreach (int t in weak)
			{
				Vec a = PosOf(v, m, (int)ix[3 * t]);
				Vec b = PosOf(v, m, (int)ix[3 * t + 1]);
				Vec c = PosOf(v, m, (int)ix[3 * t + 2]);
				Vec o = new Vec(twice - (a.X + b.X + c.X) / 3f, (a.Y + b.Y + c.Y) / 3f, (a.Z + b.Z + c.Z) / 3f);
				bool made = false;
				foreach (int s in add)
				{
					if (PointTri(o, PosOf(v, m, (int)ix[3 * s]), PosOf(v, m, (int)ix[3 * s + 1]), PosOf(v, m, (int)ix[3 * s + 2])) < 0.02f)
					{
						made = true;
						break;
					}
				}
				if (!made)
				{
					list.Add(ix[3 * t]);
					list.Add(ix[3 * t + 1]);
					list.Add(ix[3 * t + 2]);
					kept++;
				}
			}
			int count = N + fresh.Count;
			long size = (long)count * (long)st;
			NativeBuffer own = new NativeBuffer(size + 4L * (long)list.Count);
			NativeBuffer.Copy(v, own.Ptr, (long)N * (long)st);
			for (int i = 0; i < fresh.Count; i++)
			{
				byte* to = own.Ptr + (long)(N + i) * (long)st;
				NativeBuffer.Copy(v + (long)fresh[i] * (long)st, to, st);
				float* f = (float*)(to + m.PosAt);
				*f = twice - *f;
				foreach (int u in m.Units.Concat(new int[1] { m.NormalAt }).Distinct())
				{
					f = (float*)(to + u);
					*f = 0f - *f;
				}
			}
			uint* q2 = (uint*)(own.Ptr + size);
			for (int i = 0; i < list.Count; i++)
			{
				q2[i] = list[i];
			}
			m.Own.Dispose();
			m.Own = own;
			m.VertexCount = count;
			m.IndexCount = list.Count;
			m.Listed = null;
			m.Note = (string.IsNullOrEmpty(m.Note) ? "" : (m.Note + ", ")) + add.Count + " lost triangles taken from the other half of the seat";
			if (trace)
			{
				Console.Error.WriteLine("seat " + Bare(m) + " added " + add.Count + " to " + good.Count + ", kept " + kept + " of " + weak.Count);
			}
		}

		// Leaves out triangles on estimated points that stand against the directions of their undamaged points.
		// Runs before MendAll, which can then fill the place from the other side of the car.
		private unsafe void Sweep()
		{
			bool trace = Environment.GetEnvironmentVariable("R3E_TRACE") != null;
			foreach (Mesh m in Meshes)
			{
				if (m != null && m.Intact && !m.Helper && m.Gaps > 0 && m.LostSet != null && m.VertexCount >= 60 && 2 * m.LostSet.Length > m.VertexCount && m.IndexCount / 3 < m.VertexCount / 6)
				{
					m.Intact = false;
					m.Problem = "most of this part is lost in the game file (" + m.LostSet.Length + " of " + m.VertexCount + " points), the few loose triangles left of it are not exported";
					continue;
				}
				if (m == null || !m.Intact || m.Helper || m.Exact || m.Gaps == 0 || m.Own == null || m.LostSet == null || m.LostSet.Length == 0 || m.NormalAt < 0 || m.PosAt < 0 || m.IndexCount < 60 || Bare(m).Contains("shadow"))
				{
					continue;
				}
				byte* v = VertexData(m);
				uint* ix = IndexData(m);
				bool[] lost = new bool[m.VertexCount];
				foreach (int i in m.LostSet)
				{
					if (i >= 0 && i < lost.Length)
					{
						lost[i] = true;
					}
				}
				int T = m.IndexCount / 3;
				bool[] made = new bool[T];
				if (m.Listed != null)
				{
					int found = 0;
					for (int t = 0; t < T; t++)
					{
						made[t] = !m.Listed.Contains(Triple(ix[3 * t], ix[3 * t + 1], ix[3 * t + 2]));
						found += made[t] ? 0 : 1;
					}
					if (found < T * 0.6)
					{
						made = new bool[T];
					}
				}
				int up = 0;
				int down = 0;
				List<double> reach = new List<double>();
				for (int turn = 0; turn < 2; turn++)
				{
					int bad = 0;
					int own = 0;
					double area = 0.0;
					double ownArea = 0.0;
					double far = 0.0;
					if (turn == 1)
					{
						if (Math.Max(up, down) < 3 * Math.Min(up, down) || up + down < 10)
						{
							break;
						}
						reach.Sort();
						far = reach[reach.Count - 1] * 1.5;
					}
					List<int> drop = new List<int>();
					for (int t = 0; t < T; t++)
					{
						int gone = 0;
						Vec[] p = new Vec[3];
						bool ok = true;
						for (int k = 0; k < 3; k++)
						{
							uint i = ix[3 * t + k];
							if (i >= m.VertexCount)
							{
								ok = false;
								break;
							}
							gone += lost[i] ? 1 : 0;
							p[k] = PosOf(v, m, (int)i);
						}
						if (!ok)
						{
							continue;
						}
						Vec c = Vec.Cross(p[1] - p[0], p[2] - p[0]);
						double l = c.Length;
						if (l < 1E-10)
						{
							continue;
						}
						double top = -2.0;
						double least = 2.0;
						for (int k = 0; k < 3; k++)
						{
							if (lost[ix[3 * t + k]])
							{
								continue;
							}
							float* f = (float*)(v + (long)ix[3 * t + k] * (long)m.Stride + m.NormalAt);
							double d = ((double)(c.X * f[0] + c.Y * f[1] + c.Z * f[2])) / l;
							top = Math.Max(top, d);
							least = Math.Min(least, d);
						}
						double side = Math.Max((p[1] - p[0]).Length, Math.Max((p[2] - p[1]).Length, (p[0] - p[2]).Length));
						if (turn == 0)
						{
							if (gone == 0 && !made[t])
							{
								if (top > 0.3)
								{
									up++;
								}
								else if (least < -0.3)
								{
									down++;
								}
								reach.Add(side);
							}
							continue;
						}
						double fit = (up >= down) ? top : (0.0 - least);
						bool wrong = gone < 3 && fit < 0.3;
						if (gone == 0 && !made[t])
						{
							if (wrong)
							{
								own++;
								ownArea += l * 0.5;
							}
						}
						else if (wrong || side > far)
						{
							bad++;
							area += l * 0.5;
							drop.Add(t);
						}
					}
					if (turn == 1)
					{
						foreach (int t in Crumbs(m, v, ix, T, lost))
						{
							if (!drop.Contains(t))
							{
								drop.Add(t);
							}
						}
						if (trace && (bad > 0 || own > 0))
						{
							Console.Error.WriteLine("sweep " + Bare(m) + " " + bad + " on estimated points " + (area * 10000.0).ToString("0") + " cm2, " + own + " as in the game " + (ownArea * 10000.0).ToString("0") + " cm2, of " + T);
						}
						if (drop.Count > 0 && Environment.GetEnvironmentVariable("NOSWEEP") == null)
						{
							HashSet<int> off = new HashSet<int>(drop);
							int w = 0;
							for (int t = 0; t < T; t++)
							{
								if (off.Contains(t))
								{
									continue;
								}
								ix[w] = ix[3 * t];
								ix[w + 1] = ix[3 * t + 1];
								ix[w + 2] = ix[3 * t + 2];
								w += 3;
							}
							m.IndexCount = w;
							m.Note = (string.IsNullOrEmpty(m.Note) ? "" : (m.Note + ", ")) + drop.Count + " wrong triangles on estimated points left out";
						}
					}
				}
			}
		}

		private static long Triple(uint a, uint b, uint c)
		{
			if (b < a && b < c)
			{
				uint x = a;
				a = b;
				b = c;
				c = x;
			}
			else if (c < a && c < b)
			{
				uint x = c;
				c = b;
				b = a;
				a = x;
			}
			return ((long)a * 2097143L + b) * 2097143L + c;
		}

		// Remembers which triangles the game file itself lists.
		private unsafe void Remember(Mesh m)
		{
			if (m.Own == null || m.Harm == null || m.VertexCount > 2000000)
			{
				return;
			}
			uint* ix = (uint*)(m.Own.Ptr + (long)m.VertexCount * (long)m.Stride);
			HashSet<long> set = new HashSet<long>(Mix.It);
			HashSet<int> rim = new HashSet<int>();
			for (int t = 0; t < m.IndexCount / 3; t++)
			{
				set.Add(Triple(ix[3 * t], ix[3 * t + 1], ix[3 * t + 2]));
				int gone = 0;
				for (int k = 0; k < 3; k++)
				{
					gone += m.Harm.Points.Contains((int)ix[3 * t + k]) ? 1 : 0;
				}
				for (int k = 0; k < 3 && gone > 0; k++)
				{
					if (!m.Harm.Points.Contains((int)ix[3 * t + k]))
					{
						rim.Add((int)ix[3 * t + k]);
					}
				}
			}
			m.Rim = rim;
			m.Listed = set;
		}

		// One to three triangles on an estimated point that hang in the air, away from the rest of the part.
		private unsafe List<int> Crumbs(Mesh m, byte* v, uint* ix, int T, bool[] lost)
		{
			Grid spot = new Grid();
			int[] at = new int[m.VertexCount];
			for (int i = 0; i < at.Length; i++)
			{
				at[i] = spot.Add(PosOf(v, m, i), 0.0002f);
			}
			int[] up = Enumerable.Range(0, spot.At.Count).ToArray();
			Func<int, int> top = delegate(int x)
			{
				while (up[x] != x)
				{
					up[x] = up[up[x]];
					x = up[x];
				}
				return x;
			};
			for (int t = 0; t < T; t++)
			{
				up[top(at[ix[3 * t]])] = top(at[ix[3 * t + 1]]);
				up[top(at[ix[3 * t + 1]])] = top(at[ix[3 * t + 2]]);
			}
			Dictionary<int, List<int>> piece = new Dictionary<int, List<int>>();
			for (int t = 0; t < T; t++)
			{
				int r = top(at[ix[3 * t]]);
				List<int> l;
				if (!piece.TryGetValue(r, out l))
				{
					l = (piece[r] = new List<int>());
				}
				l.Add(t);
			}
			List<int> crumbs = new List<int>();
			foreach (KeyValuePair<int, List<int>> x in piece)
			{
				if (x.Value.Count > 3 || !x.Value.Any((int t) => lost[ix[3 * t]] || lost[ix[3 * t + 1]] || lost[ix[3 * t + 2]]))
				{
					continue;
				}
				Vec p = PosOf(v, m, (int)ix[3 * x.Value[0]]);
				bool near = false;
				for (int t = 0; t < T && !near; t++)
				{
					for (int k = 0; k < 3 && !near; k++)
					{
						near = top(at[ix[3 * t + k]]) != x.Key && (PosOf(v, m, (int)ix[3 * t + k]) - p).Length < 0.02f;
					}
				}
				if (!near)
				{
					crumbs.AddRange(x.Value);
				}
			}
			return crumbs;
		}

		private void MendAll()
		{
			foreach (Mesh m in Meshes)
			{
				if (m == null || !m.Intact || m.Helper || m.Exact || m.Gaps == 0 || m.NormalAt < 0 || m.PosAt < 0 || m.IndexCount < 60 || Bare(m).Contains("net") || Bare(m).Contains("shadow"))
				{
					continue;
				}
				try
				{
					MendOne(m);
				}
				catch (Exception)
				{
				}
			}
		}

		private unsafe void MendOne(Mesh m)
		{
			List<Mesh> others = new List<Mesh>();
			foreach (Model model in Models)
			{
				if (!model.Parts.Any((Part p) => model.Meshes[p.Shape] == m))
				{
					continue;
				}
				foreach (Part part in model.Parts)
				{
					Mesh o = model.Meshes[part.Shape];
					if (o != null && o != m && o.Intact && !o.Helper && !others.Contains(o) && IsTranslation(model.World(part.Node)) && Math.Abs(model.World(part.Node)[3]) + Math.Abs(model.World(part.Node)[7]) + Math.Abs(model.World(part.Node)[11]) < 0.001f)
					{
						others.Add(o);
					}
				}
				break;
			}
			byte* V = VertexData(m);
			Mend mend = new Mend(m, V, IndexData(m), m.Shaky ?? new HashSet<int>(), (Vec c) => others.Any((Mesh o) => Covered(o, c, 0.003f)));
			if (m.Stored > 0) mend.Allowed = m.Stored;
			if (!mend.Run())
			{
				return;
			}
			List<int[]> t = mend.Triangles;
			long size = (long)m.VertexCount * (long)m.Stride;
			NativeBuffer b = new NativeBuffer(size + 12L * (long)t.Count);
			NativeBuffer.Copy(V, b.Ptr, size);
			uint* w = (uint*)(b.Ptr + size);
			foreach (int[] x in t)
			{
				*(w++) = (uint)x[0];
				*(w++) = (uint)x[1];
				*(w++) = (uint)x[2];
			}
			if (m.Own != null)
			{
				m.Own.Dispose();
			}
			m.Own = b;
			m.IndexCount = 3 * t.Count;
			m.Note = (string.IsNullOrEmpty(m.Note) ? "" : (m.Note + ", ")) + "mended:" + ((mend.Moved > 0) ? (" " + mend.Moved + " points moved to the place on the other side") : "") + ((mend.Copied > 0) ? (" " + mend.Copied + " triangles copied from the other side") : "") + ((mend.Swapped > 0) ? (" " + mend.Swapped + " wrong triangles replaced") : "") + ((mend.Closed > 0) ? (" " + mend.Closed + " triangles closed small holes") : "");
		}

	}
}
