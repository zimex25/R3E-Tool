using System;
using System.Collections.Generic;
using System.Linq;

namespace R3E
{
	// Last repair step: closes what is still torn in parts that are damaged in the game file.
	// 1. a damaged point goes to the mirrored place of its undamaged partner on the other side of the same part,
	// 2. triangles that exist on one side only are copied to the other side when they fit into the open edges there,
	// 3. small holes with three edges, or up to eight edges next to a damaged point, are closed when the stored
	//    point directions agree with the new surface.
	// Parts that are whole in the file are never touched.
	internal sealed unsafe class Mend
	{
		private readonly Mesh m;

		private readonly byte* V;

		private readonly int st;

		private readonly int nv;

		private readonly HashSet<int> shaky;

		private readonly Func<Vec, bool> covered;

		private int[] place;

		private List<Vec> at;

		private List<List<int>> pts;

		private bool[] weak;

		private List<int[]> tris = new List<int[]>();

		private Dictionary<long, List<int>> edge;

		private Dictionary<string, int> known;

		public int Moved;

		public int Copied;

		public int Swapped;

		public int Closed; public int Allowed = int.MaxValue;      // triangles the file lists: a part that has them all has no holes to close

		public Mend(Mesh m, byte* v, uint* ix, HashSet<int> shaky, Func<Vec, bool> covered)
		{
			this.m = m;
			this.shaky = shaky;
			this.covered = covered;
			V = v;
			st = m.Stride;
			nv = m.VertexCount;
			for (int i = 0; i + 2 < m.IndexCount; i += 3)
			{
				tris.Add(new int[3] { (int)ix[i], (int)ix[i + 1], (int)ix[i + 2] });
			}
		}

		public List<int[]> Triangles
		{
			get { return tris; }
		}

		private Vec Pos(int v)
		{
			float* f = (float*)(V + (long)v * (long)st + m.PosAt);
			return new Vec(f[0], f[1], f[2]);
		}

		private Vec Dir(int v)
		{
			float* f = (float*)(V + (long)v * (long)st + m.NormalAt);
			return Unit(new Vec(f[0], f[1], f[2]));
		}

		private static Vec Unit(Vec a)
		{
			float l = a.Length;
			return (l > 1E-12f && l < 1E+12f) ? new Vec(a.X / l, a.Y / l, a.Z / l) : new Vec(0f, 0f, 0f);
		}

		private static Vec Flip(Vec p)
		{
			return new Vec(0f - p.X, p.Y, p.Z);
		}

		private sealed class Spots
		{
			private readonly float size;

			private readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>(Mix.It);

			public readonly List<Vec> At = new List<Vec>();

			public Spots(float size)
			{
				this.size = size;
			}

			private long Key(float x, float y, float z, int dx, int dy, int dz)
			{
				long a = (long)Math.Floor(x / size) + dx;
				long b = (long)Math.Floor(y / size) + dy;
				long c = (long)Math.Floor(z / size) + dz;
				return ((a & 0x1FFFFF) << 42) | ((b & 0x1FFFFF) << 21) | (c & 0x1FFFFF);
			}

			public IEnumerable<int> Near(Vec p, float tol)
			{
				for (int i = 0; i < 27; i++)
				{
					List<int> l;
					if (!cells.TryGetValue(Key(p.X, p.Y, p.Z, i % 3 - 1, i / 3 % 3 - 1, i / 9 - 1), out l))
					{
						continue;
					}
					foreach (int k in l)
					{
						if ((At[k] - p).Length <= tol)
						{
							yield return k;
						}
					}
				}
			}

			public int Find(Vec p, float tol)
			{
				int r = -1;
				float best = float.MaxValue;
				foreach (int k in Near(p, tol))
				{
					float d = (At[k] - p).Length;
					if (d < best)
					{
						best = d;
						r = k;
					}
				}
				return r;
			}

			public int Add(Vec p)
			{
				At.Add(p);
				long k = Key(p.X, p.Y, p.Z, 0, 0, 0);
				List<int> l;
				if (!cells.TryGetValue(k, out l))
				{
					cells[k] = l = new List<int>(2);
				}
				l.Add(At.Count - 1);
				return At.Count - 1;
			}
		}

		private Spots spots;

		private void Weld()
		{
			spots = new Spots(0.001f);
			place = new int[nv];
			pts = new List<List<int>>();
			bool[] used = new bool[nv];
			foreach (int[] t in tris)
			{
				used[t[0]] = used[t[1]] = used[t[2]] = true;
			}
			for (int i = 0; i < nv; i++)
			{
				place[i] = -1;
				if (!used[i])
				{
					continue;
				}
				Vec p = Pos(i);
				int s = spots.Find(p, 5E-05f);
				if (s < 0)
				{
					s = spots.Add(p);
					pts.Add(new List<int>(2));
				}
				place[i] = s;
				pts[s].Add(i);
			}
			at = spots.At;
			weak = new bool[at.Count];
			for (int i = 0; i < at.Count; i++)
			{
				weak[i] = pts[i].Any(v => shaky.Contains(v));
			}
			Edges();
		}

		private static long Key(int a, int b)
		{
			return ((long)a << 32) | (uint)b;
		}

		private static string Name(int a, int b, int c)
		{
			int lo = Math.Min(a, Math.Min(b, c));
			int hi = Math.Max(a, Math.Max(b, c));
			return lo + "," + (a + b + c - lo - hi) + "," + hi;
		}

		private void Edges()
		{
			edge = new Dictionary<long, List<int>>(Mix.It);
			known = new Dictionary<string, int>();
			for (int i = 0; i < tris.Count; i++)
			{
				Enter(i);
			}
		}

		private void Enter(int i)
		{
			int[] t = tris[i];
			int a = place[t[0]];
			int b = place[t[1]];
			int c = place[t[2]];
			if (a == b || b == c || a == c)
			{
				return;
			}
			known[Name(a, b, c)] = i;
			AddEdge(a, b, i);
			AddEdge(b, c, i);
			AddEdge(c, a, i);
		}

		private void AddEdge(int a, int b, int i)
		{
			List<int> l;
			if (!edge.TryGetValue(Key(a, b), out l))
			{
				edge[Key(a, b)] = l = new List<int>(1);
			}
			l.Add(i);
		}

		private int Uses(int a, int b)
		{
			List<int> l;
			return edge.TryGetValue(Key(a, b), out l) ? l.Count : 0;
		}

		private bool IsWeak(int[] t)
		{
			return weak[place[t[0]]] || weak[place[t[1]]] || weak[place[t[2]]];
		}

		// How a new triangle lies to its neighbours: 2 = at least two go on in the same direction, 1 = no fold,
		// 0 = back to back on a neighbour (the open edge of a loose sheet is no hole).
		private int Lies(int[] p, Vec face)
		{
			int same = 0;
			int fold = 0;
			for (int i = 0; i < 3; i++)
			{
				List<int> l;
				if (!edge.TryGetValue(Key(p[(i + 1) % 3], p[i]), out l) || l.Count == 0)
				{
					continue;
				}
				float d = l.Max(x => Vec.Dot(Face(place[tris[x][0]], place[tris[x][1]], place[tris[x][2]]), face));
				if (d > 0.5f)
				{
					same++;
				}
				if (d < -0.5f)
				{
					fold++;
				}
			}
			return (same >= 2) ? 2 : ((fold > 0) ? 0 : 1);
		}

		// Points of the file for a new triangle between three places: directions like the surface, texture places close together.
		private int[] Corners(int[] p, Vec face, bool strict)
		{
			List<int>[] c = new List<int>[3];
			float sum = 0f;
			int lies = (strict ? Lies(p, face) : 1);
			for (int i = 0; i < 3; i++)
			{
				float top = pts[p[i]].Max(v => Vec.Dot(Dir(v), face));
				sum += top;
				if (top < 0.2f && lies < 2)
				{
					return null;
				}
				c[i] = pts[p[i]].Where(v => Vec.Dot(Dir(v), face) > top - 0.25f).Take(8).ToList();
			}
			if (strict && (lies == 0 || sum < ((lies == 2) ? 0.5f : 1.8f)))
			{
				return null;
			}
			int[] best = null;
			double low = double.MaxValue;
			foreach (int a in c[0])
			{
				foreach (int b in c[1])
				{
					foreach (int d in c[2])
					{
						double s = 3.0 - Vec.Dot(Dir(a), face) - Vec.Dot(Dir(b), face) - Vec.Dot(Dir(d), face);
						if (m.UvAt >= 0)
						{
							float u1, v1, u2, v2, u3, v3;
							m.Uv(V + (long)a * (long)st, out u1, out v1);
							m.Uv(V + (long)b * (long)st, out u2, out v2);
							m.Uv(V + (long)d * (long)st, out u3, out v3);
							s = 0.1 * s + Math.Abs(u1 - u2) + Math.Abs(u2 - u3) + Math.Abs(u1 - u3) + Math.Abs(v1 - v2) + Math.Abs(v2 - v3) + Math.Abs(v1 - v3);
						}
						if (s < low)
						{
							low = s;
							best = new int[3] { a, b, d };
						}
					}
				}
			}
			return best;
		}

		private Vec Face(int a, int b, int c)
		{
			return Unit(Vec.Cross(at[b] - at[a], at[c] - at[a]));
		}

		private int[] mirror;

		private bool Mirrored()
		{
			mirror = new int[at.Count];
			int good = 0;
			int all = 0;
			for (int i = 0; i < at.Count; i++)
			{
				mirror[i] = spots.Find(Flip(at[i]), 0.0004f);
				if (Math.Abs(at[i].X) > 0.01f)
				{
					all++;
					if (mirror[i] >= 0)
					{
						good++;
					}
				}
			}
			return all > 40 && good > 0.6 * all;
		}

		private List<HashSet<int>> Around()
		{
			List<HashSet<int>> r = new List<HashSet<int>>();
			for (int i = 0; i < at.Count; i++)
			{
				r.Add(new HashSet<int>());
			}
			foreach (int[] t in tris)
			{
				for (int k = 0; k < 3; k++)
				{
					int a = place[t[k]];
					int b = place[t[(k + 1) % 3]];
					if (a != b)
					{
						r[a].Add(b);
						r[b].Add(a);
					}
				}
			}
			return r;
		}

		private bool MovePoints()
		{
			List<HashSet<int>> around = Around();
			HashSet<int> taken = new HashSet<int>();
			bool any = false;
			for (int i = 0; i < at.Count; i++)
			{
				if (!weak[i] || mirror[i] >= 0 || around[i].Count == 0)
				{
					continue;
				}
				List<int> sides = around[i].Where(n => mirror[n] >= 0 && !weak[n]).Select(n => mirror[n]).ToList();
				if (sides.Count < 3)
				{
					continue;
				}
				Dictionary<int, int> votes = new Dictionary<int, int>();
				foreach (int s in sides)
				{
					foreach (int q in around[s])
					{
						if (mirror[q] < 0 && !weak[q] && !taken.Contains(q))
						{
							int n;
							votes.TryGetValue(q, out n);
							votes[q] = n + 1;
						}
					}
				}
				if (votes.Count == 0)
				{
					continue;
				}
				KeyValuePair<int, int> top = votes.OrderByDescending(x => x.Value).ThenBy(x => (Flip(at[x.Key]) - at[i]).Length).First();
				Vec to = Flip(at[top.Key]);
				float reach = around[i].Max(n => (at[n] - to).Length);
				if (top.Value < 3 || top.Value * 3 < sides.Count * 2 || (to - at[i]).Length > Math.Min(0.05f, reach))
				{
					continue;
				}
				taken.Add(top.Key);
				foreach (int v in pts[i])
				{
					float* f = (float*)(V + (long)v * (long)st + m.PosAt);
					f[0] = to.X;
					f[1] = to.Y;
					f[2] = to.Z;
				}
				Moved++;
				any = true;
			}
			return any;
		}

		private bool CopySides()
		{
			// places of triangles that miss on the other side, connected groups
			List<int[]> want = new List<int[]>();
			foreach (int[] t in tris)
			{
				int a = mirror[place[t[0]]];
				int b = mirror[place[t[2]]];
				int c = mirror[place[t[1]]];
				if (a < 0 || b < 0 || c < 0 || a == b || b == c || a == c || known.ContainsKey(Name(a, b, c)))
				{
					continue;
				}
				want.Add(new int[6] { a, b, c, t[0], t[2], t[1] });
			}
			if (want.Count == 0)
			{
				return false;
			}
			Dictionary<int, List<int>> byPlace = new Dictionary<int, List<int>>();
			int[] group = new int[want.Count];
			for (int i = 0; i < want.Count; i++)
			{
				group[i] = -1;
			}
			Dictionary<long, List<int>> side = new Dictionary<long, List<int>>(Mix.It);
			for (int i = 0; i < want.Count; i++)
			{
				for (int k = 0; k < 3; k++)
				{
					int a = want[i][k];
					int b = want[i][(k + 1) % 3];
					long key = Key(Math.Min(a, b), Math.Max(a, b));
					List<int> l;
					if (!side.TryGetValue(key, out l))
					{
						side[key] = l = new List<int>();
					}
					l.Add(i);
				}
			}
			HashSet<int> drop = new HashSet<int>();
			List<int[]> add = new List<int[]>();
			for (int i = 0; i < want.Count; i++)
			{
				if (group[i] >= 0)
				{
					continue;
				}
				List<int> g = new List<int>();
				Stack<int> todo = new Stack<int>();
				todo.Push(i);
				group[i] = i;
				while (todo.Count > 0)
				{
					int x = todo.Pop();
					g.Add(x);
					for (int k = 0; k < 3; k++)
					{
						int a = want[x][k];
						int b = want[x][(k + 1) % 3];
						foreach (int y in side[Key(Math.Min(a, b), Math.Max(a, b))])
						{
							if (group[y] < 0)
							{
								group[y] = i;
								todo.Push(y);
							}
						}
					}
				}
				Group(g.Select(x => want[x]).ToList(), drop, add);
			}
			if (add.Count == 0)
			{
				return false;
			}
			List<int[]> next = new List<int[]>();
			for (int i = 0; i < tris.Count; i++)
			{
				if (!drop.Contains(i))
				{
					next.Add(tris[i]);
				}
			}
			next.AddRange(add);
			tris = next;
			Copied += add.Count - drop.Count;
			Swapped += drop.Count;
			Edges();
			return true;
		}

		private void Group(List<int[]> g, HashSet<int> drop, List<int[]> add)
		{
			if (g.Count > 60)
			{
				return;
			}
			// what stands in the way: triangles that already use one of the edges in the same direction
			HashSet<int> away = new HashSet<int>();
			foreach (int[] t in g)
			{
				for (int k = 0; k < 3; k++)
				{
					List<int> l;
					if (edge.TryGetValue(Key(t[k], t[(k + 1) % 3]), out l))
					{
						foreach (int x in l)
						{
							int[] o = tris[x];
							int a = mirror[place[o[0]]];
							int b = mirror[place[o[1]]];
							int c = mirror[place[o[2]]];
							bool pair = a >= 0 && b >= 0 && c >= 0 && known.ContainsKey(Name(a, b, c));
							if (pair || !IsWeak(o))
							{
								return;
							}
							away.Add(x);
						}
					}
				}
			}
			bool torn = away.Count > 0 || g.Any(t => weak[t[0]] || weak[t[1]] || weak[t[2]]);
			if (!torn && g.Count > 2)
			{
				return;
			}
			// open edges before and after
			Dictionary<long, int> change = new Dictionary<long, int>(Mix.It);
			Action<int, int, int> count = delegate(int a, int b, int d)
			{
				int n;
				change.TryGetValue(Key(a, b), out n);
				change[Key(a, b)] = n + d;
			};
			foreach (int[] t in g)
			{
				count(t[0], t[1], 1);
				count(t[1], t[2], 1);
				count(t[2], t[0], 1);
			}
			foreach (int x in away)
			{
				int[] o = tris[x];
				count(place[o[0]], place[o[1]], -1);
				count(place[o[1]], place[o[2]], -1);
				count(place[o[2]], place[o[0]], -1);
			}
			int before = 0;
			int after = 0;
			HashSet<long> seen = new HashSet<long>(Mix.It);
			foreach (long k in change.Keys)
			{
				int a = (int)(k >> 32);
				int b = (int)(k & 0xFFFFFFFFL);
				if (!seen.Add(Key(Math.Min(a, b), Math.Max(a, b))))
				{
					continue;
				}
				int f = Uses(a, b);
				int r = Uses(b, a);
				int df;
				int dr;
				change.TryGetValue(Key(a, b), out df);
				change.TryGetValue(Key(b, a), out dr);
				before += Math.Abs(f - r);
				after += Math.Abs(f + df - r - dr);
			}
			if (after >= before || (!torn && after > 0))
			{
				return;
			}
			List<int[]> make = new List<int[]>();
			foreach (int[] t in g)
			{
				Vec face = Face(t[0], t[1], t[2]);
				if (!torn && covered(Center(t)))
				{
					return;
				}
				int[] c = Corners(t, face, false);
				if (c == null)
				{
					return;
				}
				make.Add(c);
			}
			add.AddRange(make);
			drop.UnionWith(away);
		}

		private Vec Center(int[] p)
		{
			Vec s = at[p[0]] + at[p[1]] + at[p[2]];
			return new Vec(s.X / 3f, s.Y / 3f, s.Z / 3f);
		}

		private bool CloseSmall()
		{
			Dictionary<int, List<int>> next = new Dictionary<int, List<int>>();
			foreach (long k in edge.Keys)
			{
				int a = (int)(k >> 32);
				int b = (int)(k & 0xFFFFFFFFL);
				if (Uses(a, b) > Uses(b, a))
				{
					List<int> l;
					if (!next.TryGetValue(b, out l))
					{
						next[b] = l = new List<int>(1);
					}
					l.Add(a);
				}
			}
			int limit = tris.Count;
			HashSet<string> done = new HashSet<string>();
			List<int[]> add = new List<int[]>();
			HashSet<int> busy = new HashSet<int>();
			foreach (int start in next.Keys.OrderBy(x => x))
			{
				List<int> loop = Loop(next, start, weak[start] ? 8 : 3);		// longer holes are only closed beside a damaged point
				if (loop == null || loop.Any(x => busy.Contains(x)))
				{
					continue;
				}
				if (loop.Count > 3 && !loop.Any(x => weak[x]))
				{
					continue;
				}
				List<int[]> f = Fill(loop);
				if (f == null)
				{
					continue;
				}
				List<int[]> make = new List<int[]>();
				foreach (int[] t in f)
				{
					Vec face = Face(t[0], t[1], t[2]);
					int[] c = ((face.Length < 0.5f) ? null : Corners(t, face, true));
					if (c == null || known.ContainsKey(Name(t[0], t[1], t[2])) || (loop.Count > 3 && covered(Center(t))))
					{
						make = null;
						break;
					}
					make.Add(c);
				}
				if (make == null)
				{
					continue;
				}
				if (tris.Count + add.Count + make.Count > Allowed) continue;      // for instance the open squares of a net
				add.AddRange(make);
				busy.UnionWith(loop);
			}
			if (add.Count == 0)
			{
				return false;
			}
			tris.AddRange(add);
			Closed += add.Count;
			Edges();
			return true;
		}

		private static List<int> Loop(Dictionary<int, List<int>> next, int start, int max)
		{
			// shortest way round
			Dictionary<int, int> from = new Dictionary<int, int>();
			Queue<int[]> q = new Queue<int[]>();
			q.Enqueue(new int[2] { start, 0 });
			while (q.Count > 0)
			{
				int[] x = q.Dequeue();
				List<int> l;
				if (x[1] >= max || !next.TryGetValue(x[0], out l))
				{
					continue;
				}
				foreach (int y in l)
				{
					if (y == start)
					{
						List<int> r = new List<int>();
						for (int z = x[0]; z != start; z = from[z])
						{
							r.Add(z);
						}
						r.Add(start);
						r.Reverse();
						return (r.Count >= 3) ? r : null;
					}
					if (!from.ContainsKey(y))
					{
						from[y] = x[0];
						q.Enqueue(new int[2] { y, x[1] + 1 });
					}
				}
			}
			return null;
		}

		private List<int[]> Fill(List<int> loop)
		{
			int n = loop.Count;
			float size = 0f;
			float per = 0f;
			for (int i = 0; i < n; i++)
			{
				per += (at[loop[i]] - at[loop[(i + 1) % n]]).Length;
				for (int j = i + 1; j < n; j++)
				{
					size = Math.Max(size, (at[loop[i]] - at[loop[j]]).Length);
				}
			}
			if (size > 0.3f || size < 0.0005f)
			{
				return null;
			}
			double[,] cost = new double[n, n];
			int[,] cut = new int[n, n];
			for (int d = 2; d < n; d++)
			{
				for (int i = 0; i + d < n; i++)
				{
					int j = i + d;
					cost[i, j] = double.MaxValue;
					for (int k = i + 1; k < j; k++)
					{
						double c = cost[i, k] + cost[k, j] + (double)Vec.Cross(at[loop[k]] - at[loop[i]], at[loop[j]] - at[loop[i]]).Length;
						if (c < cost[i, j])
						{
							cost[i, j] = c;
							cut[i, j] = k;
						}
					}
				}
			}
			// a slit is no hole
			if (cost[0, n - 1] < 0.004 * (double)per * (double)per)
			{
				return null;
			}
			List<int[]> r = new List<int[]>();
			Stack<int[]> todo = new Stack<int[]>();
			todo.Push(new int[2] { 0, n - 1 });
			while (todo.Count > 0)
			{
				int[] x = todo.Pop();
				if (x[1] - x[0] < 2)
				{
					continue;
				}
				int k = cut[x[0], x[1]];
				r.Add(new int[3] { loop[x[0]], loop[k], loop[x[1]] });
				todo.Push(new int[2] { x[0], k });
				todo.Push(new int[2] { k, x[1] });
			}
			return r;
		}

		public bool Run()
		{
			int n = tris.Count;
			Weld();
			for (int i = 0; i < 4; i++)
			{
				bool any = false;
				if (m.BoneAt < 0 && Mirrored())
				{
					if (MovePoints())
					{
						any = true;
						Weld();
						Mirrored();
					}
					if (CopySides())
					{
						any = true;
					}
				}
				if (CloseSmall())
				{
					any = true;
				}
				if (!any)
				{
					break;
				}
			}
			return Moved + Copied + Swapped + Closed > 0;
		}
	}
}
