using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace MagnetDownloader
{
    public partial class MainForm : Form
    {
        // ── 自绘列表 ──
        [DllImport("user32.dll")] static extern bool ShowScrollBar(IntPtr hWnd, int bar, bool show);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out WINRECT r);
        struct WINRECT { public int L, T, R, B; }
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hWnd, string app, string id);
        void FitCols(DarkList lv)
        {
            // 列宽按"设计比例"一次性重算：合计恒等于表头客户区宽，杜绝白 filler 与末列裁切。
            // 旧算法用"当前宽度"反复缩放+钳位+末列补差，误差逐次复合，曾把末列压到 10px/负值。
            // 总长取表头实际宽度：表头横跨滚动条上方（=列表整窗宽），比客户区宽一个滚动条；
            // 用客户区宽会留下原生 filler 白竖条。表头宽随窗口大小实时变化。
            int avail = lv.ClientSize.Width;
            IntPtr hd = SendMessage(lv.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero); // LVM_GETHEADER
            if (hd != IntPtr.Zero)
            {
                WINRECT hr;
                if (GetWindowRect(hd, out hr) && hr.R - hr.L > avail) avail = hr.R - hr.L;
            }
            if (avail < 200 || lv.Columns.Count == 0) return;
            int n = lv.Columns.Count;
            int[] design;
            if (!_colDesign.TryGetValue(lv, out design) || design.Length != n)
            {
                design = new int[n];
                for (int i = 0; i < n; i++) design[i] = Math.Max(1, lv.Columns[i].Width);
                _colDesign[lv] = design;
            }
            const int minW = 48;
            long tw = 0;
            foreach (var d in design) tw += d;
            var nw = new int[n];
            int sum = 0;
            for (int i = 0; i < n; i++) { nw[i] = Math.Max(minW, (int)(avail * (long)design[i] / tw)); sum += nw[i]; }
            int rem = avail - sum;
            if (rem != 0)
            {
                var order = new int[n];
                for (int i = 0; i < n; i++) order[i] = i;
                Array.Sort(order, (a, b) => nw[b].CompareTo(nw[a])); // 舍入差给最宽列，视觉影响最小
                while (rem != 0)
                {
                    bool moved = false;
                    foreach (var i in order)
                    {
                        if (rem == 0) break;
                        if (rem > 0) { nw[i]++; rem--; moved = true; }
                        else if (nw[i] > minW) { nw[i]--; rem++; moved = true; }
                    }
                    if (!moved) break; // 极窄：全到下限，允许溢出（最小窗宽保证不会走到这里）
                }
            }
            ShowScrollBar(lv.Handle, 0, false); // 水平滚动条常隐：总长=表头宽，body 溢出量仅为滚动条占位，无需横滚
            bool changed = false;
            for (int i = 0; i < n; i++) if (lv.Columns[i].Width != nw[i]) { changed = true; break; }
            if (!changed) return;
            lv.BeginUpdate();
            for (int i = 0; i < n; i++) lv.Columns[i].Width = nw[i];
            lv.EndUpdate();
        }
        void WireDraw(DarkList lv, int progressCol, int stateCol)
        {
            var dw = new int[lv.Columns.Count];
            for (int i = 0; i < dw.Length; i++) dw[i] = Math.Max(1, lv.Columns[i].Width);
            _colDesign[lv] = dw; // 设计比例只记录一次，之后永远按它重算
            lv.Refit = () => FitCols(lv);
            lv.Resize += (s, e) => FitCols(lv);
            lv.ColumnClick += (s, e) =>
            {
                try
                {
                    var so = lv.ListViewItemSorter as ListSorter;
                    if (so == null || so.Col != e.Column) so = new ListSorter { Col = e.Column, Asc = true };
                    else so.Asc = !so.Asc;
                    lv.ListViewItemSorter = so;
                    lv.Sort();
                    lv.Invalidate();
                }
                catch { }
            };
            lv.HandleCreated += (s, e) =>
            {
                ShowScrollBar(lv.Handle, 0, false);
                try { SetWindowTheme(lv.Handle, _themeDark ? "DarkMode_Explorer" : "Explorer", null); } catch { }
                // 锁表头：吞掉表头全部鼠标消息，禁止拖拽调列宽/拖拽换列序（Nonclickable 只禁点击排序）
                IntPtr hd = SendMessage(lv.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero);
                if (hd != IntPtr.Zero) { var hl = new HeaderLock(lv); hl.AssignHandle(hd); _headerLocks.Add(hl); }
            };
            lv.DrawColumnHeader += (s, e) =>
            {
                using (var b = new SolidBrush(Theme.Panel)) e.Graphics.FillRectangle(b, e.Bounds);
                using (var f = new SolidBrush(Theme.Sub)) e.Graphics.DrawString(e.Header.Text, Theme.FSmall, f, e.Bounds.X + 8, e.Bounds.Y + 6);
                var so = lv.ListViewItemSorter as ListSorter;
                if (so != null && lv.Columns.IndexOf(e.Header) == so.Col)
                    using (var f2 = new SolidBrush(Theme.Accent)) e.Graphics.DrawString(so.Asc ? "▲" : "▼", Theme.FSmall, f2, e.Bounds.Right - 16, e.Bounds.Y + 6);
                using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            };
            lv.DrawSubItem += (s, e) =>
            {
                bool sel = e.Item.Selected;
                Color bg = sel ? (Theme.IsDark ? Color.FromArgb(46, 58, 82) : Color.FromArgb(219, 234, 254))
                               : (e.Item.Index % 2 == 0 ? Theme.Panel : (Theme.IsDark ? Color.FromArgb(25, 29, 36) : Color.FromArgb(246, 248, 251)));
                using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int col = e.SubItem == null ? 0 : e.Item.SubItems.IndexOf(e.SubItem);
                string txt = e.SubItem == null ? e.Item.Text : e.SubItem.Text;
                if (col == progressCol)
                {
                    double pct = 0; double.TryParse(txt.TrimEnd('%'), out pct);
                    var track = new Rectangle(e.Bounds.X + 8, e.Bounds.Y + (e.Bounds.Height - 8) / 2, Math.Max(20, e.Bounds.Width - 52), 8);
                    using (var p = Theme.Round(track, 4)) using (var b = new SolidBrush(Theme.Border)) g.FillPath(b, p);
                    int w = (int)(track.Width * Math.Min(100, pct) / 100);
                    if (w > 2)
                    {
                        var fill = new Rectangle(track.X, track.Y, w, track.Height);
                        using (var p = Theme.Round(fill, 4))
                        using (var b = new LinearGradientBrush(fill, Theme.Accent, Theme.Accent2, LinearGradientMode.Horizontal)) g.FillPath(b, p);
                    }
                    using (var f = new SolidBrush(Theme.Sub)) g.DrawString(txt, Theme.FSmall, f, track.Right + 6, e.Bounds.Y + (e.Bounds.Height - 14) / 2);
                    return;
                }
                if (col == stateCol)
                {
                    Color c = txt.Contains("完成") ? Theme.Green : (txt.Contains("错误") ? Theme.Red : (txt.Contains("暂停") ? Theme.Amber : (txt.Contains("下载中") || txt.Contains("强制") ? Theme.Accent2 : Theme.Sub)));
                    var sz = g.MeasureString(txt, Theme.FSmall);
                    var chip = new Rectangle(e.Bounds.X + 6, e.Bounds.Y + (e.Bounds.Height - 20) / 2, (int)sz.Width + 14, 20);
                    using (var p = Theme.Round(chip, 10)) using (var b = new SolidBrush(Color.FromArgb(40, c))) g.FillPath(b, p);
                    using (var f = new SolidBrush(c)) g.DrawString(txt, Theme.FSmall, f, chip.X + 7, chip.Y + 3);
                    return;
                }
                Color fore = col == 0 ? Theme.Text : Theme.Sub;
                if (txt.StartsWith("[ed2k]")) fore = Theme.Violet;
                using (var f = new SolidBrush(fore))
                {
                    var rect = new RectangleF(e.Bounds.X + 8, e.Bounds.Y + (e.Bounds.Height - 16) / 2, Math.Max(10, e.Bounds.Width - 12), 16);
                    g.DrawString(txt, col == 0 ? Theme.FBody : Theme.FSmall, f, rect, CellFmt);
                }
            };
            lv.DrawItem += (s, e) => { };
        }
    }
}