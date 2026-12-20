// R3E Tool.exe - the window.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace R3E
{
    /// <summary>Keeps an archive in memory until the last user (window, preview thread, export) is done with it.</summary>
    sealed class Shared
    {
        public readonly Archive A; int users = 1;
        public Shared(Archive a) { A = a; }
        public bool Take() { lock (this) { if (users == 0) return false; users++; return true; } }
        public void Release() { lock (this) { if (--users == 0) A.Dispose(); } }
    }

    /// <summary>Rotatable model preview. Pictures are drawn on a worker thread.</summary>
    sealed class ModelView : Control
    {
        Shared data; Scene scene; Model model; Bitmap image;
        float yaw = 0.6f, pitch = 0.4f, zoom = 1.2f;
        Point last; bool moving; volatile int version, shown; bool busy; string hint = "";
        readonly System.Windows.Forms.Timer settle = new System.Windows.Forms.Timer { Interval = 180 };
        public event Action<string> Picked = s => { }, Note = s => { };

        public ModelView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Color.FromArgb(36, 40, 46); ForeColor = Color.Gainsboro;
            settle.Tick += (s, e) => { settle.Stop(); moving = false; Redraw(); };
        }

        public void Clear(string text)
        {
            version++; shown++; filling++; scene = null; model = null; hint = text;
            if (data != null) { data.Release(); data = null; }
            if (image != null) { image.Dispose(); image = null; }
            Invalidate();
        }

        public void Show(Shared s, Model m)
        {
            Clear("Preparing preview...");
            if (!s.Take()) return;
            data = s; model = m; int mine = shown; s.Take(); lock (sketched) sketched.Clear();
            Task.Run(() =>
            {
                try
                {
                    Scene made = null; string err = null;
                    try { made = new Scene(s.A, m, true); } catch (Exception e) { err = e.Message; }
                    Ui(() =>
                    {
                        if (mine != shown) return;
                        if (made == null || made.Triangles == 0) { hint = err ?? "No readable geometry in this model."; Invalidate(); return; }
                        scene = made; yaw = 0.6f; pitch = 0.4f; zoom = 1.2f; Redraw(); Fill();
                    });
                }
                finally { s.Release(); }
            });
        }

        volatile int filling; readonly HashSet<Texture> sketched = new HashSet<Texture>();
        /// <summary>
        /// Damaged textures are rebuilt while the model can already be looked at: all of them small within seconds, then one after
        /// the other sharp. This pauses while another tab is in front.
        /// </summary>
        void Fill()
        {
            int mine = ++filling; var sc = scene; var s = data; if (sc == null || s == null || !Visible) return; List<Texture> left; lock (sc.Waiting) left = sc.Waiting.ToList(); if (left.Count == 0 || !s.Take()) return;
            int all = left.Count, done = 0; Func<bool> stop = () => mine != filling; Action tell = () => Ui(() => { if (mine == filling) { Redraw(); Note(done < all ? "Textures are getting sharp: " + done + " of " + all : ""); } }); tell();
            Task.Run(() =>
            {
                try
                {
                    foreach (bool small in new[] { true, false })
                        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(left, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = small ? 4 : 2 }, (t, loop) =>
                        {
                            if (stop()) { loop.Stop(); return; }
                            try
                            {
                                if (small && !sc.Quick(t)) { lock (sketched) if (!sketched.Add(t)) return; bool ok = false; ZeroFill.While(stop, () => ok = sc.Sketch(t)); if (ok) tell(); return; }
                                lock (sc.Waiting) if (!sc.Waiting.Contains(t)) return; ZeroFill.While(stop, () => sc.Sharpen(t));
                            }
                            catch (OperationCanceledException) { if (small) lock (sketched) sketched.Remove(t); loop.Stop(); return; }
                            catch (Exception) { if (small && !sc.Quick(t)) return; }
                            lock (sc.Waiting) sc.Waiting.Remove(t); Interlocked.Increment(ref done); tell();
                        });
                }
                finally { s.Release(); }
            });
        }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible) Fill(); else filling++; }
        void Ui(Action a) { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }

        void Redraw()
        {
            version++;
            if (!busy) Next();
        }

        void Next()
        {
            if (scene == null || data == null || Width < 8 || Height < 8 || !data.Take()) return;
            busy = true; int mine = version; var s = data; var sc = scene; bool drag = moving; float y = yaw, p = pitch, z = zoom;
            int w = Width, h = Height;
            Task.Run(() =>
            {
                Bitmap b = null; string err = null; var clock = System.Diagnostics.Stopwatch.StartNew();
                // while the camera moves every finished picture is shown; otherwise an outdated one is dropped
                try { b = sc.Render(w, h, y, p, z, 0, 0, drag ? (Func<bool>)null : () => mine != version); } catch (Exception e) { err = e.Message; } finally { s.Release(); }
                if (drag && clock.ElapsedMilliseconds < 25) Thread.Sleep((int)(25 - clock.ElapsedMilliseconds));      // more pictures a second would only heat the PC
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        busy = false;
                        if (b != null && sc == scene) { if (image != null) image.Dispose(); image = b; Invalidate(); } else if (b != null) b.Dispose();
                        if (err != null) { hint = err; Invalidate(); } else if (mine != version) Next();
                    }));
                }
                catch (InvalidOperationException) { if (b != null) b.Dispose(); }
            });
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (image != null) { e.Graphics.InterpolationMode = InterpolationMode.Bilinear; e.Graphics.DrawImage(image, ClientRectangle); }
            else TextRenderer.DrawText(e.Graphics, hint, Font, ClientRectangle, ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (scene != null) Redraw(); }
        void Motion() { moving = true; settle.Stop(); settle.Start(); Redraw(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus(); last = e.Location; base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || scene == null || image == null) return;
            var ids = scene.PartAt; int iw = image.Width, ih = image.Height, x = e.X * iw / Math.Max(1, Width), y = e.Y * ih / Math.Max(1, Height), k = y * iw + x;
            if (ids.Length != iw * ih || k < 0 || k >= ids.Length || ids[k] == 0) return;
            var p = model.Parts[ids[k] - 1]; var mat = data.A.FindMaterial(model.Materials[p.Material]); var t = mat == null ? null : data.A.FindTexture(mat.ColorMap);
            Picked(Tail(model.Shapes[p.Shape]) + "   |   material: " + Tail(mat == null || mat.Name == null ? model.Materials[p.Material] : mat.Name) + "   |   " + (t == null ? "no texture" : t.FileName));
        }
        static string Tail(string s) { return s.Substring(s.LastIndexOf('/') + 1); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (scene == null || e.Button == MouseButtons.None) return;
            float dx = e.X - last.X, dy = e.Y - last.Y; if (dx == 0 && dy == 0) return; last = e.Location;
            if (e.Button == MouseButtons.Left) { yaw -= dx * 0.008f; pitch = Math.Max(-1.55f, Math.Min(1.55f, pitch + dy * 0.008f)); }
            else { float f = 0.9f / Math.Max(1, Math.Min(Width, Height)); scene.Pan(-dx * f, dy * f, yaw, pitch, zoom); }
            Motion();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e); if (scene == null) return;
            zoom = Math.Max(0.02f, Math.Min(5000f, zoom * (e.Delta > 0 ? 1.25f : 0.8f))); Motion();
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e); if (scene == null || image == null) return;
            if (scene.Focus(e.X * image.Width / Math.Max(1, Width), e.Y * image.Height / Math.Max(1, Height))) { zoom = Math.Min(5000f, zoom * 2); Motion(); }
        }
        protected override void Dispose(bool d) { if (d) { settle.Dispose(); Clear(""); } base.Dispose(d); }
    }

    /// <summary>Tree with check boxes. Windows loses a tick when a box is clicked twice quickly; this one does not.</summary>
    sealed class CheckTree : TreeView
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x203) { long l = m.LParam.ToInt64(); if (HitTest((short)(l & 0xFFFF), (short)(l >> 16 & 0xFFFF)).Location == TreeViewHitTestLocations.StateImage) m.Msg = 0x201; }
            base.WndProc(ref m);
        }
    }

    /// <summary>Tabs with a close button.</summary>
    sealed class CloseTabs : TabControl
    {
        public event Action<TabPage> Closing = p => { };
        public CloseTabs() { Dock = DockStyle.Fill; DrawMode = TabDrawMode.OwnerDrawFixed; Padding = new Point(18, 5); ShowToolTips = true; SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
        protected override void OnPaint(PaintEventArgs e)
        {   // the system cannot draw the strip behind the tabs in dark colours
            e.Graphics.Clear(Theme.Back); if (TabCount == 0) return; var d = DisplayRectangle; using (var p = new Pen(Theme.Line))
            {
                for (int i = 0; i < TabCount; i++) if (i != SelectedIndex) Tab(e.Graphics, i, p); int top = GetTabRect(0).Bottom; var body = Rectangle.FromLTRB(0, top, Width - 1, Height - 1); using (var b = new SolidBrush(Theme.Field)) e.Graphics.FillRectangle(b, body); e.Graphics.DrawRectangle(p, body); if (SelectedIndex >= 0) Tab(e.Graphics, SelectedIndex, p);
            }
        }
        Rectangle Cross(int i) { var r = GetTabRect(i); int s = r.Height - 10; return new Rectangle(r.Right - s - 6, r.Top + 5, s, s); }
        void Tab(Graphics g, int i, Pen line)
        {
            var r = GetTabRect(i); bool on = i == SelectedIndex; if (on) r = Rectangle.FromLTRB(r.Left, r.Top - 1, r.Right, r.Bottom + 1); using (var b = new SolidBrush(on ? Theme.Field : Theme.Back)) g.FillRectangle(b, r); g.DrawLine(line, r.Left, r.Top, r.Left, r.Bottom - 1); g.DrawLine(line, r.Left, r.Top, r.Right - 1, r.Top); g.DrawLine(line, r.Right - 1, r.Top, r.Right - 1, r.Bottom - 1); var x = Cross(i);
            TextRenderer.DrawText(g, TabPages[i].Text, Font, Rectangle.FromLTRB(r.Left + 6, r.Top, x.Left - 2, r.Bottom), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            var old = g.SmoothingMode; using (var p = new Pen(Theme.Dim, 1.6f)) { int d = x.Width / 4; g.SmoothingMode = SmoothingMode.AntiAlias; g.DrawLine(p, x.Left + d, x.Top + d, x.Right - d, x.Bottom - d); g.DrawLine(p, x.Right - d, x.Top + d, x.Left + d, x.Bottom - d); } g.SmoothingMode = old;
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e); for (int i = 0; i < TabPages.Count; i++) if (e.Button == MouseButtons.Left && Cross(i).Contains(e.Location) || e.Button == MouseButtons.Middle && GetTabRect(i).Contains(e.Location)) { Closing(TabPages[i]); return; }
        }
    }

    /// <summary>One opened archive (a car, a track...): its models, its textures and a preview.</summary>
    sealed class Page : TabPage
    {
        public readonly string File; public Shared Data; public string Livery; public long Used;
        readonly ListView models = NewList("Model", "Parts"), textures = NewList("Texture", "Size", "Format");
        readonly PictureBox picture = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(70, 72, 76), Visible = false, Tag = "own" };
        readonly ModelView view = new ModelView { Dock = DockStyle.Fill, Tag = "own" };
        readonly Label info = new Label { Dock = DockStyle.Bottom, AutoSize = false, Height = 24, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false }, help = new Label { Dock = DockStyle.Bottom, AutoSize = false, Height = 22, Tag = "dim", TextAlign = ContentAlignment.MiddleLeft, Text = "Left drag: rotate    Right drag: move    Wheel: zoom    Double-click: go there    Click: show name" };
        readonly ComboBox skins = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240, Anchor = AnchorStyles.Left };
        readonly FlowLayoutPanel skinRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Visible = false, WrapContents = false };
        static readonly object gate = new object(); int loadId; bool filling; string showAgain, about = ""; volatile int picId;
        public event Action Changed = () => { }; public event Action<Page> Loaded = p => { };

        public Page(string file, string title)
        {
            File = file; Text = title; ToolTipText = file; Padding = new Padding(4);
            var lists = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, Size = new Size(330, 600), SplitterDistance = 190 }; lists.Panel1.Controls.Add(models); lists.Panel2.Controls.Add(textures);
            var main = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(950, 600), SplitterDistance = 330, FixedPanel = FixedPanel.Panel1 }; main.Panel1.Controls.Add(lists); main.Panel2.Controls.Add(view); main.Panel2.Controls.Add(picture); main.Panel2.Controls.Add(help); main.Panel2.Controls.Add(info);
            skinRow.Controls.Add(new Label { Text = "Livery", AutoSize = true, Anchor = AnchorStyles.Left }); skinRow.Controls.Add(skins); Controls.Add(main); Controls.Add(skinRow);
            models.SelectedIndexChanged += (s, e) => { if (filling) return; if (models.SelectedItems.Count > 0) { Only(textures); ShowModel(); } Changed(); };
            textures.SelectedIndexChanged += (s, e) => { if (filling) return; if (textures.SelectedItems.Count > 0) { Only(models); ShowTexture(); } Changed(); };
            view.Picked += s => info.Text = s; view.Note += s => info.Text = s;
            skins.SelectedIndexChanged += (s, e) => { if (filling || skins.SelectedIndex < 0) return; Livery = skins.SelectedIndex == 0 ? "none" : (string)skins.SelectedItem; Open(); };
            Theme.Header(models); Theme.Header(textures); Theme.Apply(this); Resize += (s, e) => Widths(); Open();
        }

        static ListView NewList(params string[] cols) { var l = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false }; foreach (string c in cols) l.Columns.Add(c); return l; }
        static void Fit(ListView l, params int[] rest) { float k = l.Font.Height / 15f; int sum = 0; for (int i = 0; i < rest.Length; i++) { l.Columns[i + 1].Width = (int)(rest[i] * k); sum += l.Columns[i + 1].Width; } l.Columns[0].Width = Math.Max(90, l.ClientSize.Width - sum - SystemInformation.VerticalScrollBarWidth); }
        void Widths() { Fit(models, 45); Fit(textures, 85, 50); }
        void Only(ListView other) { filling = true; other.SelectedItems.Clear(); filling = false; }
        void Ui(Action a) { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }

        public List<Model> Models { get { return models.SelectedItems.Cast<ListViewItem>().Select(i => (Model)i.Tag).ToList(); } }
        static string Stem(string n) { return System.Text.RegularExpressions.Regex.Replace(n, "_LOD[0-9]+$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase); }
        /// <summary>The selected models and all their other detail levels (LOD0, LOD1...).</summary>
        public List<Model> WithLevels { get { var sel = Models; var stems = sel.Where(m => Stem(m.FileName) != m.FileName).Select(m => Stem(m.FileName)).ToList(); return sel.Concat(models.Items.Cast<ListViewItem>().Select(i => (Model)i.Tag).Where(m => !sel.Contains(m) && Stem(m.FileName) != m.FileName && stems.Contains(Stem(m.FileName)))).ToList(); } }
        /// <summary>What "only" means at the moment, for the button.</summary>
        public string Chosen { get { var m = WithLevels; int t = Textures.Count; if (m.Count + t == 0) return "the selected items"; if (m.Count + t == 1) return m.Count == 1 ? m[0].FileName : Textures[0].FileName; var one = m.Select(x => Stem(x.FileName)).Distinct().ToList(); return t == 0 && one.Count == 1 ? one[0] + " (all " + m.Count + " LODs)" : m.Count + t + " items"; } }
        public List<Texture> Textures { get { return textures.SelectedItems.Cast<ListViewItem>().Select(i => (Texture)i.Tag).ToList(); } }
        public bool Busy { get; private set; }

        /// <summary>Gives the memory back; the tab reads its file again when it is shown.</summary>
        public void Sleep()
        {
            loadId++; picId++; Busy = false; showAgain = models.SelectedItems.Count > 0 ? models.SelectedItems[0].Text : showAgain; view.Clear(""); SetPicture(null); filling = true; models.Items.Clear(); textures.Items.Clear(); filling = false; if (Data != null) { Data.Release(); Data = null; }
        }
        public void Wake() { if (Data == null && !Busy) Open(); }

        void Open()
        {
            Sleep(); int mine = loadId; Busy = true; Front(view); view.Clear("Loading..."); info.Text = ""; Changed(); string livery = Livery; 
            Action work = () => Task.Run(() =>
            {
                Archive a = null; string err = null, note = "";
                lock (gate)         // one big archive is read at a time
                {
                    if (mine != loadId) return;
                    try
                    {
                        a = Archive.OpenWhole(File); try { string skin = Exporter.ChooseSkin(File, livery); if (skin != null) a.UseSkin(skin); } catch (Exception e) { note = "The livery could not be opened: " + e.Message; }
                    }
                    catch (Exception e) { err = e is OutOfMemoryException ? "not enough memory" : e.Message; }
                }
                if (!IsHandleCreated || IsDisposed) { if (a != null) a.Dispose(); return; }
                Ui(() =>
                {
                    if (mine != loadId) { if (a != null) a.Dispose(); return; } Busy = false; if (a == null) { view.Clear("This file could not be opened: " + err); Changed(); return; }
                    Data = new Shared(a); about = a.Joined.Length == 0 ? "" : "Opened together with: " + a.Joined; Populate(); if (note.Length > 0) info.Text = note; Loaded(this);
                });
            });
            if (IsHandleCreated) work(); else { EventHandler h = null; h = (s, e) => { HandleCreated -= h; work(); }; HandleCreated += h; }
        }

        void Populate()
        {
            var a = Data.A; var liveries = Archive.SkinFiles(a.Path).Select(Archive.SkinTitle).ToArray(); filling = true;
            skins.Items.Clear(); skins.Items.Add("(no livery)"); skins.Items.AddRange(liveries); skins.SelectedIndex = a.SkinName == null ? 0 : Math.Max(0, Array.IndexOf(liveries, a.SkinName) + 1); skinRow.Visible = liveries.Length > 0;
            textures.BeginUpdate(); textures.ShowItemToolTips = true;
            foreach (var t in a.Textures) { var it = new ListViewItem(new[] { t.FileName, t.Info == null ? "" : t.Info.Width + " x " + t.Info.Height, t.Info == null ? "" : t.Info.Format }) { Tag = t, ToolTipText = (t.Name ?? t.FileName) + "\n" + t.Status }; it.ForeColor = t.Intact ? Theme.Text : Theme.Dim; if (!t.Intact) it.Name = "dim"; textures.Items.Add(it); }
            textures.EndUpdate(); var placed = new HashSet<Mesh>();
            foreach (var m in a.Models) { models.Items.Add(new ListViewItem(new[] { m.FileName, m.Parts.Count.ToString() }) { Tag = m }); foreach (var p in m.Parts) if (m.Meshes[p.Shape] != null) placed.Add(m.Meshes[p.Shape]); }
            var loose = Exporter.Loose(a, placed); if (loose != null) models.Items.Add(new ListViewItem(new[] { "(meshes without placement)", loose.Parts.Count.ToString() }) { Tag = loose });
            models.Columns[0].Text = "Models (" + models.Items.Count + ")"; textures.Columns[0].Text = "Textures (" + textures.Items.Count + ")"; filling = false; Widths();
            view.Clear(textures.Items.Count + models.Items.Count == 0 ? "No textures or models inside this file." : "Select a model or a texture.");
            var all = models.Items.Cast<ListViewItem>().ToList(); var first = all.FirstOrDefault(i => i.Text == showAgain) ?? all.FirstOrDefault(i => i.Text.EndsWith("LOD0", StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault();
            if (first != null) { first.Selected = true; first.EnsureVisible(); } else { var pic = textures.Items.Cast<ListViewItem>().FirstOrDefault(i => ((Texture)i.Tag).Intact); if (pic != null) pic.Selected = true; } Changed();
        }

        void Front(Control c) { view.Visible = help.Visible = c == view; picture.Visible = c == picture; }
        void SetPicture(Bitmap b) { var old = picture.Image; picture.Image = b; if (old != null) old.Dispose(); }
        void ShowModel() { if (Data == null) return; picId++; info.Text = about; Front(view); view.Show(Data, (Model)models.SelectedItems[0].Tag); }
        void ShowTexture()
        {
            if (Data == null) return; var t = (Texture)textures.SelectedItems[0].Tag; int mine = ++picId; string name = t.Name ?? t.FileName; info.Text = name; view.Clear(""); Front(picture);
            if (!t.Intact || !t.Info.CanDecode) { SetPicture(null); info.Text += "   " + (t.Intact ? "No preview for " + t.Info.Format + ", exported as DDS" : t.Problem); return; }
            var s = Data; if (!s.Take()) return; if (t.Cut && !s.A.Ready(t)) { SetPicture(null); info.Text += "   Rebuilding this texture..."; }
            Task.Run(() =>
            {
                Bitmap b = null; string err = null;
                try { int mip = 0, w, h; while (mip + 1 < t.Info.Mips && Math.Max(t.Info.Width, t.Info.Height) >> mip > 2048) mip++; ZeroFill.While(() => mine != picId, () => b = DdsInfo.ToBitmap(s.A.Pixels(t, mip, out w, out h), w, h, true)); }
                catch (Exception e) { err = e.Message; }
                finally { s.Release(); }
                Ui(() => { if (mine != picId) { if (b != null) b.Dispose(); return; } SetPicture(b); info.Text = err ?? name + (t.Cut ? "   (" + t.Status + ")" : ""); });
            });
        }
        protected override void Dispose(bool d) { if (d) { loadId++; picId++; SetPicture(null); if (Data != null) { Data.Release(); Data = null; } } base.Dispose(d); }
    }

    sealed class MainForm : Form
    {
        const int Awake = 3;        // so many tabs keep their file in memory
        readonly TextBox gameBox = new TextBox { ReadOnly = true, Anchor = AnchorStyles.Left | AnchorStyles.Right }, outBox = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right }, search = new TextBox { Dock = DockStyle.Fill };
        readonly CheckTree tree = new CheckTree { Dock = DockStyle.Fill, CheckBoxes = true, HideSelection = false };
        readonly CloseTabs tabs = new CloseTabs();
        readonly Label empty = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Tag = "dim", Text = "Click a car or a track on the left to open it in a tab.\n\nTo export many at once: tick their boxes (or a whole folder), then press Export." };
        readonly Label state = new Label { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
        readonly CheckBox png = Check("PNG"), dds = Check("DDS"), fbx = Check("FBX"), glb = Check("GLB"), obj = Check("OBJ");
        readonly Button export = Btn("Export"), expSel = Btn("Export only the selected items"), untick = Btn("Clear ticks"), cancelBtn = Btn("Cancel"), openOut = Btn("Open folder"), theme = Btn("Dark theme");
        readonly ProgressBar bar = new ProgressBar { Width = 220, Anchor = AnchorStyles.Left, Visible = false };
        readonly System.Windows.Forms.Timer typing = new System.Windows.Forms.Timer { Interval = 250 };
        string game; List<string> files = new List<string>(); readonly HashSet<string> ticked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CancellationTokenSource cancel; bool filling; long clock;
        static string Settings { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "R3E Tool.ini"); } }
        static string OldSettings { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "R3EAssetTool.ini"); } }       // the name of the program until version 1
        CheckBox[] Formats { get { return new[] { png, dds, fbx, glb, obj }; } }

        static CheckBox Check(string t) { return new CheckBox { Text = t, Checked = t == "PNG" || t == "FBX", AutoSize = true, Anchor = AnchorStyles.Left }; }
        static Button Btn(string t) { return new Button { Text = t, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(6, 2, 6, 2), Anchor = AnchorStyles.Left }; }

        public MainForm()
        {
            Text = "R3E Tool"; try { Icon = new Icon(typeof(MainForm).Assembly.GetManifestResourceStream("icon.ico")); } catch (ArgumentException) { } Font = SystemFonts.MessageBoxFont; AutoScaleMode = AutoScaleMode.Font; MinimumSize = new Size(1000, 600); Size = new Size(1320, 840); StartPosition = FormStartPosition.CenterScreen; KeyPreview = true;
            var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, Padding = new Padding(8, 8, 8, 4) };
            top.ColumnStyles.Add(new ColumnStyle()); top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); top.ColumnStyles.Add(new ColumnStyle()); top.ColumnStyles.Add(new ColumnStyle());
            var gb = Btn("Change..."); gb.Click += (s, e) => PickGame(); var ob = Btn("Change..."); ob.Click += (s, e) => PickOut(); openOut.Click += (s, e) => OpenOut();
            Func<string, Label> lab = t => new Label { Text = t, AutoSize = true, Anchor = AnchorStyles.Left };
            top.Controls.Add(lab("RaceRoom folder"), 0, 0); top.Controls.Add(gameBox, 1, 0); top.Controls.Add(gb, 2, 0); top.Controls.Add(theme, 3, 0); theme.Click += (s, e) => { Theme.Dark = !Theme.Dark; Colours(); SaveSettings(); };
            top.Controls.Add(lab("Export to"), 0, 1); top.Controls.Add(outBox, 1, 1); top.Controls.Add(ob, 2, 1); top.Controls.Add(openOut, 3, 1);
            var row = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, RowCount = 1, Padding = new Padding(8, 0, 8, 6) }; var items = new Control[] { lab("Models:"), fbx, glb, obj, lab("   Textures:"), png, dds, export, expSel, cancelBtn, bar, state }; row.ColumnCount = items.Length;
            export.Font = new Font(Font, FontStyle.Bold); for (int i = 0; i < items.Length; i++) { row.ColumnStyles.Add(i == items.Length - 1 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle()); row.Controls.Add(items[i], i, 0); }

            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2 };
            left.ColumnStyles.Add(new ColumnStyle()); left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); left.ColumnStyles.Add(new ColumnStyle()); left.RowStyles.Add(new RowStyle()); left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.Controls.Add(lab("Search"), 0, 0); left.Controls.Add(search, 1, 0); left.Controls.Add(untick, 2, 0); left.Controls.Add(tree, 0, 1); left.SetColumnSpan(tree, 3); search.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            var main = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(1300, 500), SplitterDistance = 330, FixedPanel = FixedPanel.Panel1, Padding = new Padding(8, 0, 8, 8) }; main.Panel1.Controls.Add(left); main.Panel2.Controls.Add(tabs); main.Panel2.Controls.Add(empty);
            Controls.Add(main); Controls.Add(row); Controls.Add(top);

            search.TextChanged += (s, e) => { typing.Stop(); typing.Start(); };
            typing.Tick += (s, e) => { typing.Stop(); FillTree(); };
            tree.NodeMouseClick += (s, e) => { var f = e.Node.Tag as string; if (f != null && e.Button == MouseButtons.Left && tree.HitTest(e.Location).Location != TreeViewHitTestLocations.StateImage) OpenArchive(f); };
            tree.KeyDown += (s, e) => { var f = tree.SelectedNode == null ? null : tree.SelectedNode.Tag as string; if (e.KeyCode == Keys.Enter && f != null) { OpenArchive(f); e.SuppressKeyPress = true; } };
            tree.AfterCheck += (s, e) => TreeChecked(e); untick.Click += (s, e) => { ticked.Clear(); FillTree(); Buttons(); };
            tabs.Closing += CloseTab; tabs.SelectedIndexChanged += (s, e) => { if (Now != null) { Now.Used = ++clock; Now.Wake(); } Trim(); Buttons(); };
            KeyDown += (s, e) => { if (e.Control && e.KeyCode == Keys.W && Now != null) { CloseTab(Now); e.SuppressKeyPress = true; } };
            foreach (var c in Formats) c.CheckedChanged += (s, e) => Buttons();
            export.Click += (s, e) => { if (ticked.Count > 0) StartExport(ticked.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(), null, null); else if (Now != null) StartExport(new List<string> { Now.File }, null, null); };
            expSel.Click += (s, e) => { if (Now != null) StartExport(null, Now.Textures, Now.WithLevels); };
            cancelBtn.Click += (s, e) => { if (cancel != null) { cancel.Cancel(); state.Text = "Stopping..."; } };
            Load += (s, e) => Start();
            FormClosing += (s, e) =>
            {
                if (cancel != null && e.CloseReason == CloseReason.UserClosing && MessageBox.Show(this, "An export is still running. Stop it and close?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) { e.Cancel = true; return; }
                if (cancel != null) cancel.Cancel(); SaveSettings();
            };
            Buttons(); Colours();
        }

        void Colours() { Theme.Mode(); SuspendLayout(); theme.Text = Theme.Dark ? "Light theme" : "Dark theme"; Theme.Apply(this); ResumeLayout(); Refresh(); }

        Page Now { get { return tabs.SelectedTab as Page; } }

        void Start()
        {
            string g = null, o = null, f = null, look = null; string ini = File.Exists(Settings) ? Settings : OldSettings;
            try { if (File.Exists(ini)) foreach (string l in File.ReadAllLines(ini)) { if (l.StartsWith("theme=")) look = l.Substring(6); if (l.StartsWith("game=")) g = l.Substring(5); if (l.StartsWith("out=")) o = l.Substring(4); if (l.StartsWith("formats=")) f = l.Substring(8); } } catch (IOException) { }
            Theme.Dark = look == null ? Theme.WindowsIsDark() : look == "dark"; Colours(); if (f != null) { var on = f.Split(','); foreach (var c in Formats) c.Checked = on.Contains(c.Text); }
            outBox.Text = string.IsNullOrWhiteSpace(o) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "R3E Export") : o;
            SetGame(Game.IsGame(g) ? g : Game.Find());
        }

        void SaveSettings()
        {
            try { File.WriteAllLines(Settings, new[] { "game=" + game, "out=" + outBox.Text, "formats=" + string.Join(",", Formats.Where(c => c.Checked).Select(c => c.Text)), "theme=" + (Theme.Dark ? "dark" : "light") }); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        public void SetGame(string g)
        {
            if (!Game.IsGame(g)) { gameBox.Text = ""; empty.Text = "RaceRoom was not found.\n\nPress \"Change...\" at the top and choose the \"raceroom racing experience\" folder."; return; }
            game = Path.GetFullPath(g).TrimEnd('\\'); gameBox.Text = game; ticked.Clear(); string root = Game.BaseDir(game); state.Text = "Reading the game folder...";
            Task.Run(() =>
            {
                List<string> f = null; string err = null;
                try { f = Game.Archives(root); } catch (Exception e) { err = e.Message; }
                Ui(() => { state.Text = ""; if (f == null) { empty.Text = "The game folder could not be read:\n" + err; return; } files = f; FillTree(); Buttons(); });
            });
        }

        void Ui(Action a) { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }

        static string Plain(string name) { return name.EndsWith(".kluns.public", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 13) : name; }
        static string Title(string f)
        {   // every car file is called car_template or car_skin..., so the folder says which one it is
            string n = Plain(Path.GetFileName(f)), d = Path.GetFileName(Path.GetDirectoryName(f)); if (n.StartsWith(d, StringComparison.OrdinalIgnoreCase)) return n; return n.Equals("car_template", StringComparison.OrdinalIgnoreCase) ? d : d + " - " + n;
        }

        void FillTree()
        {
            if (game == null) return;
            string root = Game.BaseDir(game) + "\\"; var words = search.Text.ToLowerInvariant().Replace('/', '\\').Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var hit = files.Where(f => { string r = f.Substring(root.Length).ToLowerInvariant(); return words.All(r.Contains); }).ToList(); string open = Now == null ? null : Now.File;
            filling = true; tree.BeginUpdate(); tree.Nodes.Clear(); var dirs = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase); TreeNode sel = null;
            foreach (string f in hit)
            {
                var bits = f.Substring(root.Length).Split('\\'); var at = tree.Nodes; string key = "";
                for (int i = 0; i < bits.Length - 1; i++) { key += bits[i] + "\\"; TreeNode d; if (!dirs.TryGetValue(key, out d)) dirs[key] = d = at.Add(bits[i]); at = d.Nodes; }
                var n = at.Add(Plain(bits[bits.Length - 1])); n.Tag = f; n.Checked = ticked.Contains(f); if (f == open) sel = n;
            }
            foreach (TreeNode n in tree.Nodes) Parents(n);
            if (hit.Count <= 300 && words.Length > 0) tree.ExpandAll();
            if (sel != null) tree.SelectedNode = sel;
            tree.EndUpdate(); filling = false;
        }

        /// <summary>A folder is ticked when everything in it is.</summary>
        static bool Parents(TreeNode n) { if (n.Nodes.Count == 0) return n.Checked; bool all = true; foreach (TreeNode c in n.Nodes) all &= Parents(c); if (n.Checked != all) n.Checked = all; return all; }
        void TreeChecked(TreeViewEventArgs e)
        {
            if (filling) return; filling = true; Mark(e.Node, e.Node.Checked);
            for (var p = e.Node.Parent; p != null; p = p.Parent) { bool all = p.Nodes.Cast<TreeNode>().All(c => c.Checked); if (p.Checked != all) p.Checked = all; } filling = false; Buttons();
        }
        void Mark(TreeNode n, bool on)
        {
            if (n.Checked != on) n.Checked = on; var f = n.Tag as string; if (f != null) { if (on) ticked.Add(f); else ticked.Remove(f); }
            foreach (TreeNode c in n.Nodes) Mark(c, on);
        }

        public void OpenArchive(string f)
        {
            var p = tabs.TabPages.Cast<Page>().FirstOrDefault(x => x.File.Equals(f, StringComparison.OrdinalIgnoreCase));
            if (p == null) { p = new Page(f, Title(f)) { Used = ++clock }; p.Changed += Buttons; p.Loaded += x => Trim(); tabs.TabPages.Add(p); }
            empty.Visible = false; tabs.BringToFront(); tabs.SelectedTab = p; Trim(); Buttons();
        }
        void CloseTab(TabPage p)
        {
            int i = tabs.TabPages.IndexOf(p); if (i < 0) return; bool front = tabs.SelectedTab == p; tabs.TabPages.Remove(p); p.Dispose(); if (front && tabs.TabPages.Count > 0) tabs.SelectedIndex = Math.Min(i, tabs.TabPages.Count - 1);
            if (tabs.TabPages.Count == 0) { empty.Visible = true; empty.BringToFront(); } else if (Now != null) Now.Wake(); Buttons();
        }
        /// <summary>Tabs that were not looked at for longest give their memory back.</summary>
        void Trim() { foreach (var p in tabs.TabPages.Cast<Page>().Where(x => x != Now && (x.Data != null || x.Busy)).OrderByDescending(x => x.Used).Skip(Awake - 1).ToList()) p.Sleep(); }

        void Buttons()
        {
            bool idle = cancel == null, pics = png.Checked || dds.Checked, mods = fbx.Checked || glb.Checked || obj.Checked; var p = Now;
            string only = p == null ? "the selected items" : p.Chosen; if (only.Length > 46) only = only.Substring(0, 44) + "..."; expSel.Text = "Only " + only; export.Text = ticked.Count > 0 ? "Export " + ticked.Count + " ticked" : p == null ? "Export" : "Export everything in this tab"; export.Enabled = idle && (pics || mods) && (ticked.Count > 0 || p != null); untick.Enabled = ticked.Count > 0;
            expSel.Enabled = idle && p != null && p.Data != null && (p.Models.Count > 0 && mods || p.Textures.Count > 0 && pics); cancelBtn.Visible = bar.Visible = !idle;
        }

        void StartExport(List<string> archives, List<Texture> tex, List<Model> models)
        {
            string dir = outBox.Text.Trim();
            try
            {
                if (dir.Length == 0) throw new InvalidOperationException("Choose an export folder first.");
                dir = Path.GetFullPath(dir); if (game != null) Exporter.GuardOutput(Path.Combine(Game.BaseDir(game), "x"), dir);
            }
            catch (Exception e) { MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            var src = new CancellationTokenSource(); cancel = src; var page = Now; Shared have = page != null && page.Data != null && page.Data.Take() ? page.Data : null; string loaded = have == null ? null : have.A.Path; var chosen = tabs.TabPages.Cast<Page>().ToDictionary(x => x.File, x => x.Livery, StringComparer.OrdinalIgnoreCase);
            int lastShown = 0, count = archives == null ? 1 : archives.Count; string head = ""; var problems = new List<string>(); int nt = 0, nm = 0, done2 = 0;
            Action<string> say = s => Ui(() => { if (cancel == src && !src.IsCancellationRequested) state.Text = s; });
            var o = new ExportOptions
            {
                OutDir = dir, Png = png.Checked, Dds = dds.Checked, Fbx = fbx.Checked, Glb = glb.Checked, Obj = obj.Checked, Cancel = src.Token,
                Log = s => { if (s.IndexOf("FAILED", StringComparison.OrdinalIgnoreCase) >= 0) lock (problems) problems.Add(head + s); say(head + s); },
                Progress = (done, total) => { int now = Environment.TickCount; if (now - lastShown < 60 && done < total) return; lastShown = now; Ui(() => { if (cancel != src) return; bar.Style = ProgressBarStyle.Blocks; bar.Maximum = Math.Max(1, total); bar.Value = Math.Min(done, bar.Maximum); }); }
            };
            bar.Style = ProgressBarStyle.Marquee; state.Text = "Exporting..."; Buttons(); SaveSettings();
            Task.Run(() =>
            {
                string end;
                try
                {
                    if (archives == null) { var r = Exporter.Export(have.A, tex, models, false, o); nt += r.Textures; nm += r.Models; done2 = 1; }
                    else for (int i = 0; i < count; i++)
                        {
                            string f = archives[i], name = Title(f); src.Token.ThrowIfCancellationRequested(); head = (count > 1 ? (i + 1) + " of " + count + "  " : "") + name + ":  "; say(head + "reading..."); Ui(() => { if (cancel == src) bar.Style = ProgressBarStyle.Marquee; });
                            Archive own = null;
                            try
                            {
                                var a = f.Equals(loaded, StringComparison.OrdinalIgnoreCase) ? have.A : (own = Archive.OpenWhole(f)); string livery; chosen.TryGetValue(f, out livery); o.Skin = livery; var r = Exporter.ExportAll(a, o); nt += r.Textures; nm += r.Models; done2++;
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception e) { lock (problems) problems.Add(name + ": " + e.Message); }
                            finally { if (own != null) own.Dispose(); }
                        }
                    end = "Finished: " + nm + " model files, " + nt + " textures" + (nm > 0 && !o.Png && !o.Dds ? " (PNG is not ticked: materials without pictures)" : "") + (count > 1 ? " from " + done2 + " of " + count + " files" : "");
                }
                catch (OperationCanceledException) { end = "Stopped."; }
                catch (Exception e) { end = "Not finished."; lock (problems) problems.Add(e.Message); }
                finally { if (have != null) have.Release(); }
                Ui(() =>
                {
                    cancel = null; bar.Style = ProgressBarStyle.Blocks; bar.Value = 0; state.Text = end; Buttons();
                    if (problems.Count > 0) MessageBox.Show(this, problems.Count + " item(s) could not be exported:\n\n" + string.Join("\n", problems.Take(15)) + (problems.Count > 15 ? "\n..." : ""), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                });
            });
        }

        void PickGame()
        {
            using (var d = new FolderBrowserDialog { Description = "Choose the \"raceroom racing experience\" folder", SelectedPath = game ?? "" })
                if (d.ShowDialog(this) == DialogResult.OK) { if (Game.IsGame(d.SelectedPath)) SetGame(d.SelectedPath); else MessageBox.Show(this, "This folder has no TargetData\\Pc\\base inside, so it is not the RaceRoom folder.", Text); }
        }
        void PickOut()
        {
            using (var d = new FolderBrowserDialog { Description = "Choose where exported files go", SelectedPath = outBox.Text }) if (d.ShowDialog(this) == DialogResult.OK) outBox.Text = d.SelectedPath;
        }
        void OpenOut()
        {
            if (Directory.Exists(outBox.Text)) System.Diagnostics.Process.Start("explorer.exe", "\"" + outBox.Text + "\""); else state.Text = "The export folder is created by the first export.";
        }
    }

    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            SetProcessDPIAware(); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => MessageBox.Show(e.Exception.Message, "R3E Tool", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Application.Run(new MainForm());
        }
    }
}
