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
        // ── 无标题栏窗口：圆角 / 拖动 / 缩放 / 最大化（坐标按屏幕工作区精确计算）──
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wp, IntPtr lp);
        void ApplyWindowStyle()
        {
            try { int v = Theme.IsDark ? 1 : 0; if (DwmSetWindowAttribute(Handle, 20, ref v, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref v, 4); } catch { }
            try { int r = 2; DwmSetWindowAttribute(Handle, 33, ref r, 4); } catch { }
        }
        // 无边框窗口拉伸：WM_NCHITTEST 由 user32 在处理鼠标消息时直接派发到光标下的子控件，
        // 不经过消息循环（IMessageFilter 拦不到），表单级 WndProc 也收不到。
        // 故给窗口树内每个控件挂原生子类钩子，在子控件 WndProc 里拦截 0x84，边缘 6px 返回 HT* 实现八向自由拉伸。
        internal int EdgeHit()
        {
            if (WindowState != FormWindowState.Normal) return 0;
            var p = PointToClient(Cursor.Position);
            if (p.X < 0 || p.Y < 0 || p.X > Width || p.Y > Height) return 0;
            int b = 6;
            bool l = p.X < b, r = p.X > Width - b, t = p.Y < b, bo = p.Y > Height - b;
            if (t && l) return 13;
            if (t && r) return 14;
            if (bo && l) return 16;
            if (bo && r) return 17;
            if (l) return 10;
            if (r) return 11;
            if (t) return 12;
            if (bo) return 15;
            return 0;
        }
        readonly List<ResizeHook> _hooks = new List<ResizeHook>();
        readonly List<NativeWindow> _headerLocks = new List<NativeWindow>();
        void HookResize(Control c)
        {
            if (c.IsHandleCreated) _hooks.Add(new ResizeHook(this, c.Handle));
            c.HandleCreated += (s, e) => _hooks.Add(new ResizeHook(this, c.Handle));
            foreach (Control ch in c.Controls) HookResize(ch);
        }
        class HeaderLock : NativeWindow
        {
            readonly ListView _lv;
            bool _down, _suppress;
            int _downX, _downY;
            public HeaderLock(ListView lv) { _lv = lv; }
            bool NearDivider(int x)
            {
                int acc = 0;
                foreach (ColumnHeader c in _lv.Columns)
                {
                    acc += c.Width;
                    if (Math.Abs(x - acc) <= 4) return true;
                }
                return false;
            }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x20) { m.Result = (IntPtr)1; return; } // WM_SETCURSOR：保持箭头
                if (m.Msg == 0x203 || m.Msg == 0xA3) return; // 双击分隔线自适应：吞
                if (m.Msg == 0x200)
                {
                    if ((m.WParam.ToInt32() & 1) != 0)
                    {
                        int x = m.LParam.ToInt32() & 0xFFFF, y = (m.LParam.ToInt32() >> 16) & 0xFFFF;
                        if (_down && (Math.Abs(x - _downX) > 4 || Math.Abs(y - _downY) > 4)) _suppress = true;
                    }
                    return; // 移动一律吞（含按住拖拽）
                }
                if (m.Msg == 0x201)
                {
                    int x = m.LParam.ToInt32() & 0xFFFF, y = (m.LParam.ToInt32() >> 16) & 0xFFFF;
                    if (NearDivider(x)) return; // 分隔线上按下：吞，杜绝调宽/换序
                    _down = true; _suppress = false; _downX = x; _downY = y;
                }
                if (m.Msg == 0x202)
                {
                    bool sup = _suppress;
                    _down = false; _suppress = false;
                    if (sup) return; // 按下后移动过=拖拽意图：松开也吞，避免表头状态错乱
                }
                try { base.WndProc(ref m); } catch { } // 列体干净单击放行 → ColumnClick 排序
            }
        }
        class ListSorter : System.Collections.IComparer
        {
            public int Col; public bool Asc = true;
            public int Compare(object x, object y)
            {
                var a = (ListViewItem)x; var b = (ListViewItem)y;
                string sa = Col == 0 ? a.Text : (Col < a.SubItems.Count ? a.SubItems[Col].Text : "");
                string sb = Col == 0 ? b.Text : (Col < b.SubItems.Count ? b.SubItems[Col].Text : "");
                int r;
                double da, db;
                DateTime ta, tb;
                if (TryNum(sa, out da) && TryNum(sb, out db)) r = da.CompareTo(db);
                else if (DateTime.TryParse(sa, out ta) && DateTime.TryParse(sb, out tb)) r = ta.CompareTo(tb);
                else r = string.Compare(sa, sb, StringComparison.CurrentCulture);
                return Asc ? r : -r;
            }
            static bool TryNum(string s, out double v)
            {
                v = 0;
                if (string.IsNullOrEmpty(s)) return false;
                s = s.Trim();
                if (s.EndsWith("/s")) s = s.Substring(0, s.Length - 2).Trim();
                if (s.EndsWith("%")) s = s.Substring(0, s.Length - 1).Trim();
                double mul = 1;
                string[] suf = { "TB", "GB", "MB", "KB", "B" };
                double[] fac = { 1024d * 1024 * 1024 * 1024, 1024d * 1024 * 1024, 1024d * 1024, 1024d, 1 };
                for (int i = 0; i < suf.Length; i++)
                    if (s.EndsWith(suf[i], StringComparison.OrdinalIgnoreCase)) { mul = fac[i]; s = s.Substring(0, s.Length - suf[i].Length).Trim(); break; }
                if (!double.TryParse(s, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out v)) return false;
                v *= mul;
                return true;
            }
        }
        class ResizeHook : NativeWindow
        {
            readonly MainForm _f;
            public ResizeHook(MainForm f, IntPtr h) { _f = f; AssignHandle(h); }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x84) // WM_NCHITTEST：边缘 6px 返回 HT*
                {
                    int ht = _f.EdgeHit();
                    if (ht != 0) { m.Result = (IntPtr)ht; return; }
                }
                else if (m.Msg == 0xA1 || m.Msg == 0xA3) // WM_NCLBUTTONDOWN/DBLCLK：子控件不会启动缩放循环，转发给主窗口
                {
                    int ht = m.WParam.ToInt32();
                    if (ht >= 10 && ht <= 17 && m.HWnd != _f.Handle)
                    {
                        SendMessage(_f.Handle, m.Msg, m.WParam, m.LParam);
                        m.Result = IntPtr.Zero;
                        return;
                    }
                }
                else if (m.Msg == 0x20) // WM_SETCURSOR：边缘显示对应拉伸光标
                {
                    int ht = m.LParam.ToInt32() & 0xFFFF;
                    Cursor c = null;
                    if (ht == 10 || ht == 11) c = Cursors.SizeWE;
                    else if (ht == 12 || ht == 15) c = Cursors.SizeNS;
                    else if (ht == 13 || ht == 17) c = Cursors.SizeNWSE;
                    else if (ht == 14 || ht == 16) c = Cursors.SizeNESW;
                    if (c != null) { Cursor.Current = c; m.Result = (IntPtr)1; return; }
                }
                base.WndProc(ref m);
            }
        }
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style |= 0x20000; // WS_MINIMIZEBOX：无边框窗体默认缺此样式，任务栏按钮点击只激活不最小化
                return cp;
            }
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x112) // WM_SYSCOMMAND：任务栏/系统菜单的最小化与恢复显式接管
            {
                int cmd = m.WParam.ToInt32() & 0xFFF0;
                if (cmd == 0xF020) { WindowState = FormWindowState.Minimized; return; }
                if (cmd == 0xF120 && WindowState == FormWindowState.Minimized) { WindowState = FormWindowState.Normal; return; }
            }
            if (m.Msg == 0x84 && WindowState == FormWindowState.Normal)
            {
                var p = PointToClient(Cursor.Position);
                int b = 6;
                bool l = p.X < b, r = p.X > Width - b, t = p.Y < b, bo = p.Y > Height - b;
                if (t && l) { m.Result = (IntPtr)13; return; }
                if (t && r) { m.Result = (IntPtr)14; return; }
                if (bo && l) { m.Result = (IntPtr)16; return; }
                if (bo && r) { m.Result = (IntPtr)17; return; }
                if (l) { m.Result = (IntPtr)10; return; }
                if (r) { m.Result = (IntPtr)11; return; }
                if (t) { m.Result = (IntPtr)12; return; }
                if (bo) { m.Result = (IntPtr)15; return; }
            }
            if (m.Msg == 0x24) // WM_GETMINMAXINFO：最大化精确铺满工作区，不遮任务栏
            {
                var mm = Marshal.PtrToStructure<MINMAXINFO>(m.LParam);
                var wa = Screen.FromHandle(Handle).WorkingArea;
                mm.ptMaxPosition = new POINT { x = wa.Left, y = wa.Top };
                mm.ptMaxSize = new POINT { x = wa.Width, y = wa.Height };
                mm.ptMaxTrackSize = new POINT { x = 10000, y = 10000 }; // 拉伸不设上限，可超出屏幕
                Marshal.StructureToPtr(mm, m.LParam, true);
            }
            base.WndProc(ref m);
        }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // 从最小化/最大化恢复后，按当前客户区强制重排下载页手动布局；
            // 再排队一次延迟重排，兜底原生恢复尚未把子控件宽度还原的时序问题。
            if (WindowState == FormWindowState.Normal)
            {
                _layoutDownView?.Invoke();
                if (IsHandleCreated) BeginInvoke((Action)(() => _layoutDownView?.Invoke()));
            }
        }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }
        void CaptionDrag(object s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); }
        }
        void ToggleMax()
        {
            WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
            if (_wmax != null)
            {
                bool max = WindowState == FormWindowState.Maximized;
                _wmax.Text = max ? "\uE923" : "\uE922";
                _wmax.AccessibleName = max ? "还原" : "最大化";
                _wmax.Invalidate();
            }
        }
    }
}