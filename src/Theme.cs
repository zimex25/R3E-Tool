// Light and dark colours for the window.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace R3E
{
    static class Theme
    {
        public static bool Dark;
        public static Color Back { get { return Dark ? Color.FromArgb(32, 33, 36) : SystemColors.Control; } }
        public static Color Field { get { return Dark ? Color.FromArgb(43, 45, 49) : SystemColors.Window; } }
        public static Color Raised { get { return Dark ? Color.FromArgb(58, 61, 66) : SystemColors.Control; } }
        public static Color Text { get { return Dark ? Color.FromArgb(230, 231, 233) : SystemColors.ControlText; } }
        public static Color Dim { get { return Dark ? Color.FromArgb(155, 159, 165) : SystemColors.GrayText; } }
        public static Color Line { get { return Dark ? Color.FromArgb(82, 86, 92) : SystemColors.ControlDark; } }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string ids);
        [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
        [DllImport("uxtheme.dll", EntryPoint = "#136")] static extern void FlushMenuThemes();
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int what, ref int value, int size);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        static readonly HashSet<Control> known = new HashSet<Control>();

        /// <summary>What Windows itself uses for programs.</summary>
        public static bool WindowsIsDark() { try { object v = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1); return v is int && (int)v == 0; } catch (Exception) { return false; } }

        static void Native(Control c)
        {
            if (!c.IsHandleCreated) return;
            try
            {
                if (c is Form) { int on = Dark ? 1 : 0; if (DwmSetWindowAttribute(c.Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(c.Handle, 19, ref on, 4); }
                else if (c is TreeView || c is ListView || c is Button || c is TabControl) SetWindowTheme(c.Handle, Dark ? "DarkMode_Explorer" : null, null);
                else if (c is TextBox || c is ComboBox) SetWindowTheme(c.Handle, Dark ? "DarkMode_CFD" : null, null);
                if (c is ListView) { IntPtr head = SendMessage(c.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero); if (head != IntPtr.Zero) SetWindowTheme(head, Dark ? "DarkMode_ItemsView" : null, null); IntPtr tip = SendMessage(c.Handle, 0x104E, IntPtr.Zero, IntPtr.Zero); if (tip != IntPtr.Zero) SetWindowTheme(tip, Dark ? "DarkMode_Explorer" : null, null); }
            }
            catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
        }

        public static void Mode() { try { SetPreferredAppMode(Dark ? 2 : 0); FlushMenuThemes(); } catch (Exception) { } }

        /// <summary>Colours a control and everything in it. Tag "dim" marks quiet text, "own" a control that keeps its colours.</summary>
        public static void Apply(Control c)
        {
            if (known.Add(c)) { c.HandleCreated += (s, e) => Native(c); c.Disposed += (s, e) => known.Remove(c); }
            string tag = c.Tag as string;
            if (tag != "own")
            {
                var b = c as Button; var list = c as ListView; var page = c as TabPage; var box = c as ComboBox;
                if (b != null)
                {
                    b.FlatStyle = Dark ? FlatStyle.Flat : FlatStyle.Standard; b.ForeColor = Text; b.BackColor = Raised; b.UseVisualStyleBackColor = !Dark;
                    if (Dark) { b.FlatAppearance.BorderColor = Line; b.FlatAppearance.MouseOverBackColor = Color.FromArgb(74, 78, 84); b.FlatAppearance.MouseDownBackColor = Color.FromArgb(48, 50, 55); }
                }
                else if (c is TreeView || list != null || c is TextBox || box != null) { c.BackColor = Field; c.ForeColor = Text; if (box != null) box.FlatStyle = Dark ? FlatStyle.Flat : FlatStyle.Standard; if (c is TreeView) ((TreeView)c).LineColor = Dark ? Line : Color.Empty; }
                else { c.BackColor = page != null ? Field : Back; c.ForeColor = tag == "dim" ? Dim : Text; var split = c as SplitContainer; if (split != null && InPage(c)) c.BackColor = Field; else if (!(c is Form) && page == null && InPage(c)) c.BackColor = Field; }
                if (list != null) foreach (ListViewItem i in list.Items) i.ForeColor = i.ForeColor == SystemColors.GrayText || i.Name == "dim" ? Dim : Text;
            }
            Native(c); foreach (Control x in c.Controls) Apply(x); c.Invalidate();
        }
        static bool InPage(Control c) { for (var p = c.Parent; p != null; p = p.Parent) if (p is TabPage) return true; return false; }

        /// <summary>The system draws list headers in light colours only.</summary>
        public static void Header(ListView l)
        {
            l.OwnerDraw = true; l.DrawItem += (s, e) => e.DrawDefault = !(Dark && e.Item.Selected);
            l.DrawSubItem += (s, e) =>
            {
                if (!Dark || !e.Item.Selected) { e.DrawDefault = true; return; } using (var b = new SolidBrush(l.Focused ? Color.FromArgb(38, 90, 150) : Color.FromArgb(62, 72, 86))) e.Graphics.FillRectangle(b, e.Bounds);
                var r = e.Bounds; r.X += e.ColumnIndex == 0 ? 2 : 5; r.Width -= 6; TextRenderer.DrawText(e.Graphics, e.SubItem.Text, l.Font, r, Color.White, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
            l.DrawColumnHeader += (s, e) =>
            {
                if (!Dark) { e.DrawDefault = true; return; } using (var b = new SolidBrush(Field)) e.Graphics.FillRectangle(b, e.Bounds); using (var p = new Pen(Line)) { e.Graphics.DrawLine(p, e.Bounds.Right - 1, e.Bounds.Top + 3, e.Bounds.Right - 1, e.Bounds.Bottom - 4); e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1); }
                var r = e.Bounds; r.X += 5; r.Width -= 8; TextRenderer.DrawText(e.Graphics, e.Header.Text, l.Font, r, Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
        }
    }
}