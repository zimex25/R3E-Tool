using System; using System.Collections.Generic; using System.Linq; using System.Text;

namespace R3E
{
    /// <summary>
    /// The bones of drivers, steering wheels and gear sticks, with their movements. The game stores them as an OGRE skeleton
    /// ("[Serializer_v1.10]"): bones relative to their parents, then animations with key frames relative to the rest position.
    /// </summary>
    public unsafe sealed class Skeleton
    {
        public sealed class Bone { public string Name; public int Parent = -1; public double[] Pos, Rot; public bool Set; }
        public sealed class Key { public float Time; public double[] Rot, Pos; }
        public sealed class Anim { public string Name; public float Length; public Dictionary<int, List<Key>> Tracks = new Dictionary<int, List<Key>>(); }
        public readonly List<Bone> Bones = new List<Bone>(); public readonly List<Anim> Anims = new List<Anim>(); public long Start, End;
        /// <summary>Names as the shapes use them: small letters and underscores only.</summary>
        public static string Plain(string s) { return s.ToLowerInvariant().Replace(':', '_').Replace('|', '_'); }

        static double[] Floats(byte* p, int n) { var r = new double[n]; for (int i = 0; i < n; i++) r[i] = ((float*)p)[i]; return r; }
        static bool Sane(double[] q, double[] t) { double l = q.Sum(x => x * x); return l > 0.9 && l < 1.1 && t.All(x => Math.Abs(x) < 1e5); }

        public static Skeleton Read(byte* p, long at, long n)
        {
            var s = new Skeleton { Start = at }; long o = at; while (o < n && p[o] != 10) o++; o++; Anim cur = null; List<Key> track = null;
            while (o + 10 < n)
            {
                int id = *(ushort*)(p + o); uint len = *(uint*)(p + o + 2); long c = o; o += 6;
                if (id == 0x2000)
                {
                    string name = Line(p, ref o, n); if (name == null || o + 30 > n) break; int h = *(ushort*)(p + o); var pos = Floats(p + o + 2, 3); var rot = Floats(p + o + 14, 4); if (h > 400 || !Sane(rot, pos)) { o = c; break; }
                    while (s.Bones.Count <= h) s.Bones.Add(new Bone()); s.Bones[h].Name = name; s.Bones[h].Pos = pos; s.Bones[h].Rot = rot; s.Bones[h].Set = true; o += 30;
                }
                else if (id == 0x3000) { int a = *(ushort*)(p + o), b = *(ushort*)(p + o + 2); if (a >= s.Bones.Count || b >= s.Bones.Count) { o = c; break; } s.Bones[a].Parent = b; o += 4; }
                else if (id == 0x1010) o += 2;
                else if (id == 0x4000) { string name = Line(p, ref o, n); if (name == null || o + 4 > n) break; s.Anims.Add(cur = new Anim { Name = name, Length = *(float*)(p + o) }); track = null; o += 4; }
                else if (id == 0x4010) { if (Line(p, ref o, n) == null) break; o += 4; }
                else if (id == 0x4100 && cur != null) { int b = *(ushort*)(p + o); if (b >= s.Bones.Count) { o = c; break; } cur.Tracks[b] = track = new List<Key>(); o += 2; }
                else if (id == 0x4110 && track != null && o + 32 <= n)
                {
                    var k = new Key { Time = *(float*)(p + o), Rot = Floats(p + o + 4, 4), Pos = Floats(p + o + 20, 3) }; if (!(k.Time >= 0 && k.Time < 1000) || !Sane(k.Rot, k.Pos)) { o = c; break; }
                    track.Add(k); o += len > 38 ? 44 : 32;
                }
                else { o = c; break; }
            }
            s.End = o; return s.Bones.Count > 0 && s.Bones.All(b => b.Set) ? s : null;
        }
        static string Line(byte* p, ref long o, long n)
        {
            long s = o; while (o < n && p[o] != 10) { if (p[o] < 32 || o - s > 400) return null; o++; }
            if (o >= n) return null; string r = new string((sbyte*)p, (int)s, (int)(o - s)); o++; return r;
        }

        public static double[] QMul(double[] a, double[] b)
        {
            return new[] { a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1], a[3] * b[1] + a[1] * b[3] + a[2] * b[0] - a[0] * b[2], a[3] * b[2] + a[2] * b[3] + a[0] * b[1] - a[1] * b[0], a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2] };
        }
        public static double[] QMul3(double[] q, double[] v) { var t = QMul(QMul(q, new[] { v[0], v[1], v[2], 0 }), new[] { -q[0], -q[1], -q[2], q[3] }); return new[] { t[0], t[1], t[2] }; }

        /// <summary>Place of every bone (rotation, position) at a moment of a movement; without a movement the rest position.</summary>
        public double[][][] Place(Anim a, double time)
        {
            var r = new double[Bones.Count][][]; for (int i = 0; i < r.Length; i++) One(r, i, a, time, 0); return r;
        }
        void One(double[][][] r, int i, Anim a, double time, int depth)
        {
            if (r[i] != null || depth > 100) return; var b = Bones[i]; double[] q = b.Rot, t = b.Pos; List<Key> keys;
            if (a != null && a.Tracks.TryGetValue(i, out keys) && keys.Count > 0)
            {
                int k = 0; while (k + 1 < keys.Count && keys[k + 1].Time <= time) k++; var x = keys[k]; double[] kq = x.Rot, kt = x.Pos;
                if (k + 1 < keys.Count && time > x.Time)
                {
                    var y = keys[k + 1]; double f = (time - x.Time) / Math.Max(1e-6, y.Time - x.Time), sign = kq.Zip(y.Rot, (u, v) => u * v).Sum() < 0 ? -1 : 1;
                    kq = kq.Zip(y.Rot, (u, v) => u * (1 - f) + sign * v * f).ToArray(); kt = kt.Zip(y.Pos, (u, v) => u * (1 - f) + v * f).ToArray();
                }
                double l = Math.Sqrt(kq.Sum(v => v * v)); kq = kq.Select(v => v / l).ToArray(); q = QMul(q, kq); t = t.Zip(kt, (u, v) => u + v).ToArray();
            }
            if (b.Parent >= 0 && b.Parent != i)
            {
                One(r, b.Parent, a, time, depth + 1); var p = r[b.Parent]; if (p != null) { t = QMul3(p[0], t).Zip(p[1], (u, v) => u + v).ToArray(); q = QMul(p[0], q); }
            }
            r[i] = new[] { q, t };
        }
    }

    public unsafe sealed partial class Archive
    {
        static readonly System.Text.RegularExpressions.Regex WheelPart = new System.Text.RegularExpressions.Regex("wheel|steer|rev_?light|motec|display|paddle|button"), GearPart = new System.Text.RegularExpressions.Regex("gear|shift|stick|lever"), HeadPart = new System.Text.RegularExpressions.Regex("helmet|visor|head|hans");

        /// <summary>
        /// Drivers are stored with their arms stretched out in the middle of the car, next to a loose steering wheel and gear stick.
        /// The game puts everything in place with the bones. This does the same once: sitting in the seat, both hands on the straight wheel.
        /// </summary>
        void PoseDrivers()
        {
            var bent = Models.Where(m => m.Meshes.Any(q => q != null && q.BoneAt >= 0 && q.Intact)).ToList(); if (bent.Count == 0) return;
            var all = new List<Skeleton>();
            for (long i = 0; i < N - 40; i++) if (P[i] == '[' && P[i + 1] == 'S' && At(i, "[Serializer_v")) { var s = Skeleton.Read(P, i, N); if (s != null) { all.Add(s); i = s.End - 1; } }
            var done = new HashSet<Mesh>();
            foreach (var m in bent)
            {
                // a model is followed by its skeleton
                var s = all.FirstOrDefault(x => x.Start >= m.End); if (s == null || Models.Any(o => o != m && o.End > m.End && o.End <= s.Start)) continue;
                var go = s.Anims.FirstOrDefault(x => x.Name == "turn" || x.Name == "wheelturn"); double time = go == null ? 0 : go.Length / 2;
                if (go == null || go.Tracks.Count == 0) { go = s.Anims.FirstOrDefault(x => (x.Name == "toWheel" || x.Name == "holdGear" || x.Name.StartsWith("head_", StringComparison.Ordinal)) && x.Tracks.Count > 0); if (go == null) continue; time = go.Name == "toWheel" ? go.Length : go.Length / 2; }
                var rest = s.Place(null, 0); var now = s.Place(go, time); var bones = Palettes(s, m.End);
                foreach (var p in m.Parts)
                {
                    var q = m.Meshes[p.Shape]; if (q == null || !q.Intact || q.BoneAt < 0 || !done.Add(q)) continue;
                    var use = Choose(q, (m.Nodes[p.Node].Name + " " + q.Name).ToLowerInvariant(), m.Nodes[p.Node].Name.ToLowerInvariant(), bones, s); if (use != null) Bend(q, use, rest, now);
                }
                // the whole driver faces the rear of the car
                foreach (var n in m.Nodes) if (n.Parent < 0) { var M = (float[])n.M.Clone(); for (int k = 0; k < 4; k++) { M[k] = -M[k]; M[8 + k] = -M[8 + k]; } n.M = M; }
                m.Posed = true;
            }
            Unpark();
        }

        /// <summary>
        /// Some cockpits hold the steering wheel a second time, moved out of the way behind the seat until the game needs it. Without
        /// that move it stands exactly where the wheel of the driver is; it is put there.
        /// </summary>
        void Unpark()
        {
            Func<Model, Part, float[]> mid = (m, p) => { var w = m.World(p.Node); var b = m.Meshes[p.Shape].Sphere; return new[] { w[0] * b[0] + w[1] * b[1] + w[2] * b[2] + w[3], w[4] * b[0] + w[5] * b[1] + w[6] * b[2] + w[7], w[8] * b[0] + w[9] * b[1] + w[10] * b[2] + w[11] }; };
            Func<Model, Part, bool> wheel = (m, p) => m.Nodes[p.Node].Name.IndexOf("steeringwheel", StringComparison.OrdinalIgnoreCase) >= 0 && m.Meshes[p.Shape] != null && m.Meshes[p.Shape].Sphere != null;
            var real = Models.Where(m => m.Posed).SelectMany(m => m.Parts.Where(p => wheel(m, p)).Select(p => mid(m, p))).ToList(); if (real.Count == 0) return;
            foreach (var m in Models) if (!m.Posed) foreach (var p in m.Parts.Where(q => wheel(m, q)).ToList())
                    {
                        var n = m.Nodes[p.Node]; if (Math.Abs(n.M[3]) + Math.Abs(n.M[7]) + Math.Abs(n.M[11]) < 0.2f) continue; var old = n.M; n.M = (float[])old.Clone(); n.M[3] = n.M[7] = n.M[11] = 0; var c = mid(m, p);
                        if (!real.Any(r => Math.Abs(r[0] - c[0]) + Math.Abs(r[1] - c[1]) + Math.Abs(r[2] - c[2]) < 0.1f)) n.M = old;
                    }
        }

        /// <summary>The bone lists of the parts: each stands between the model and its skeleton, in the order of first use.</summary>
        List<int[]> Palettes(Skeleton s, long from)
        {
            var id = new Dictionary<string, int>(StringComparer.Ordinal); for (int i = 0; i < s.Bones.Count; i++) id[Skeleton.Plain(s.Bones[i].Name)] = i; var r = new List<int[]>();
            for (long i = Math.Max(from, s.Start - 60000); i < s.Start; i++)
            {
                if (P[i] != 1) continue; long o = i; var l = new List<int>();
                while (o + 5 < s.Start && P[o] == 1) { string n = Str(o + 1, 2, 400); int b; if (n == null || !id.TryGetValue(n, out b)) break; l.Add(b); o += 5 + n.Length; }
                if (l.Count > 0 && P[o] == 0) { r.Add(l.ToArray()); i = o - 1; }
            }
            return r;
        }

        int[] Choose(Mesh q, string name, string node, List<int[]> bones, Skeleton s)
        {
            byte* v = VertexData(q); int top = 0; for (int i = 0; i < q.VertexCount; i++) { ushort* b = (ushort*)(v + (long)i * q.Stride + q.BoneAt); if (b[0] < 1000) top = Math.Max(top, b[0]); if (b[1] < 1000) top = Math.Max(top, b[1]); }
            Func<int[], string> first = l => Skeleton.Plain(s.Bones[l[0]].Name);
            if (top > 0) return bones.Where(l => l.Length > top).OrderBy(l => l.Length).FirstOrDefault();
            var one = bones.Where(l => l.Length == 1).ToList(); int[] hit = null;
            if (GearPart.IsMatch(node)) hit = one.Concat(bones).FirstOrDefault(l => GearPart.IsMatch(first(l)));
            else if (HeadPart.IsMatch(node)) hit = one.FirstOrDefault(l => HeadPart.IsMatch(first(l))) ?? one.FirstOrDefault(l => first(l).Contains("neck"));
            else if (WheelPart.IsMatch(node)) hit = one.FirstOrDefault(l => first(l).Contains("wheel"));
            if (hit == null) hit = one.FirstOrDefault(l => !GearPart.IsMatch(first(l)) && !first(l).Contains("wheel") && (HeadPart.IsMatch(node) || !HeadPart.IsMatch(first(l))));
            if (hit != null) return hit;
            // the list of this part is damaged: its bone can still be named
            string want = GearPart.IsMatch(node) ? "gear" : WheelPart.IsMatch(node) ? "wheel" : HeadPart.IsMatch(node) ? "head" : "";
            int k = want == "" ? 0 : s.Bones.FindIndex(b => Skeleton.Plain(b.Name).Contains(want)); if (k < 0 && want == "head") k = s.Bones.FindIndex(b => b.Name.EndsWith("neck", StringComparison.Ordinal)); return new[] { k < 0 ? 0 : k };
        }

        /// <summary>A point rebuilt by the repair, or with bone numbers out of range, follows the bones of the nearest sound point; else it is thrown far away (wipers).</summary>
        static void Bones(Mesh q, int count)
        {
            byte* V = q.Own.Ptr; int N = q.VertexCount, st = q.Stride; var bad = new bool[N]; int nb = 0;
            for (int i = 0; i < N; i++) { ushort* b = (ushort*)(V + (long)i * st + q.BoneAt); float f = *(float*)(V + (long)i * st + q.BoneAt + 4); bad[i] = (q.Rebuilt != null && i < q.Rebuilt.Length && q.Rebuilt[i]) || b[0] >= count || b[1] >= count || !(f >= 0 && f <= 1); if (bad[i]) nb++; }
            if (nb == 0 || nb == N) return; var good = Enumerable.Range(0, N).Where(i => !bad[i]).ToArray();
            for (int i = 0; i < N; i++)
            {
                if (!bad[i]) continue; var p = PosOf(V, q, i); int best = -1; float d0 = float.MaxValue; foreach (int j in good) { float d = (PosOf(V, q, j) - p).Length; if (d < d0) { d0 = d; best = j; } }
                NativeBuffer.Copy(V + (long)best * st + q.BoneAt, V + (long)i * st + q.BoneAt, 8);
            }
        }

        void Bend(Mesh q, int[] use, double[][][] rest, double[][][] now)
        {
            long verts = (long)q.VertexCount * q.Stride, total = verts + 4L * q.IndexCount;
            if (q.Own == null) { var own = new NativeBuffer(total); NativeBuffer.Copy(P + q.VertexOffset, own.Ptr, verts); NativeBuffer.Copy(P + q.IndexOffset, own.Ptr + verts, 4L * q.IndexCount); q.Own = own; }
            // movement of each bone from the rest position, as a matrix; bones count in centimetres
            var m = new double[use.Length][];
            for (int i = 0; i < use.Length; i++)
            {
                var a = rest[use[i]]; var b = now[use[i]]; var r = Skeleton.QMul(b[0], new[] { -a[0][0], -a[0][1], -a[0][2], a[0][3] }); var x = Skeleton.QMul3(r, new double[] { 1, 0, 0 }); var y = Skeleton.QMul3(r, new double[] { 0, 1, 0 }); var z = Skeleton.QMul3(r, new double[] { 0, 0, 1 }); var t = Skeleton.QMul3(r, a[1]);
                m[i] = new[] { x[0], y[0], z[0], (b[1][0] - t[0]) / 100, x[1], y[1], z[1], (b[1][1] - t[1]) / 100, x[2], y[2], z[2], (b[1][2] - t[2]) / 100 };
            }
            Bones(q, use.Length);
            var w = new double[12]; var lo = new[] { 1e9, 1e9, 1e9 }; var hi = new[] { -1e9, -1e9, -1e9 };
            for (int i = 0; i < q.VertexCount; i++)
            {
                byte* v = q.Own.Ptr + (long)i * q.Stride; ushort* b = (ushort*)(v + q.BoneAt); double f = *(float*)(v + q.BoneAt + 4); if (!(f >= 0 && f <= 1)) f = 1;
                int b0 = Math.Min(b[0], use.Length - 1), b1 = Math.Min(b[1], use.Length - 1); for (int k = 0; k < 12; k++) w[k] = m[b0][k] * f + m[b1][k] * (1 - f);
                float* p = (float*)(v + q.PosAt); double X = p[0], Y = p[1], Z = p[2]; for (int k = 0; k < 3; k++) { double c = w[4 * k] * X + w[4 * k + 1] * Y + w[4 * k + 2] * Z + w[4 * k + 3]; p[k] = (float)c; if (c < lo[k]) lo[k] = c; if (c > hi[k]) hi[k] = c; }
                foreach (int u in q.Units)
                {
                    float* n = (float*)(v + u); X = n[0]; Y = n[1]; Z = n[2]; double l0 = Math.Sqrt(X * X + Y * Y + Z * Z); if (l0 < 1e-6) continue; double A = w[0] * X + w[1] * Y + w[2] * Z, B = w[4] * X + w[5] * Y + w[6] * Z, C = w[8] * X + w[9] * Y + w[10] * Z, l = Math.Sqrt(A * A + B * B + C * C); if (l < 1e-9) continue;
                    n[0] = (float)(A * l0 / l); n[1] = (float)(B * l0 / l); n[2] = (float)(C * l0 / l);
                }
            }
            if (q.Sphere != null) { double r = 0; for (int k = 0; k < 3; k++) { q.Sphere[k] = (float)((lo[k] + hi[k]) / 2); r += (hi[k] - lo[k]) * (hi[k] - lo[k]) / 4; } q.Sphere[3] = (float)Math.Sqrt(r); }
        }
    }
}