using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MagnetDownloader
{
    // ── 设计语言：深色（默认）/ 浅色 双调色板 ─────────────────────
    public static class Theme
    {
        public static Color Bg { get; private set; }
        public static Color Panel { get; private set; }
        public static Color Card { get; private set; }
        public static Color CardHover { get; private set; }
        public static Color Border { get; private set; }
        public static Color Text { get; private set; }
        public static Color Sub { get; private set; }
        public static Color Accent { get; private set; }
        public static Color Accent2 { get; private set; }
        public static Color Green { get; private set; }
        public static Color Amber { get; private set; }
        public static Color Red { get; private set; }
        public static Color Violet { get; private set; }
        public static bool IsDark { get; private set; } = true;

        public static readonly Font FBody = new Font("Microsoft YaHei UI", 9F);
        public static readonly Font FSmall = new Font("Microsoft YaHei UI", 8.25F);
        public static readonly Font FHead = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold);
        public static readonly Font FTitle = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
        public static readonly Font FIcon = new Font("Segoe MDL2 Assets", 10F);
        public static readonly Font FIconBig = new Font("Segoe MDL2 Assets", 16F);

        static Theme() { Apply(true); }

        public static void Apply(bool dark)
        {
            IsDark = dark;
            if (dark)
            {
                Bg = Color.FromArgb(15, 17, 21);
                Panel = Color.FromArgb(22, 25, 31);
                Card = Color.FromArgb(28, 32, 40);
                CardHover = Color.FromArgb(36, 41, 51);
                Border = Color.FromArgb(38, 43, 54);
                Text = Color.FromArgb(232, 234, 240);
                Sub = Color.FromArgb(148, 158, 172);
                Accent = Color.FromArgb(79, 140, 255);
                Accent2 = Color.FromArgb(0, 194, 255);
                Green = Color.FromArgb(46, 204, 143);
                Amber = Color.FromArgb(255, 176, 32);
                Red = Color.FromArgb(255, 92, 122);
                Violet = Color.FromArgb(122, 92, 255);
            }
            else
            {
                Bg = Color.FromArgb(243, 245, 248);
                Panel = Color.FromArgb(255, 255, 255);
                Card = Color.FromArgb(255, 255, 255);
                CardHover = Color.FromArgb(232, 237, 243);
                Border = Color.FromArgb(214, 220, 229);
                Text = Color.FromArgb(26, 29, 35);
                Sub = Color.FromArgb(107, 114, 128);
                Accent = Color.FromArgb(37, 99, 235);
                Accent2 = Color.FromArgb(8, 145, 178);
                Green = Color.FromArgb(5, 150, 105);
                Amber = Color.FromArgb(217, 119, 6);
                Red = Color.FromArgb(220, 38, 38);
                Violet = Color.FromArgb(124, 58, 237);
            }
        }

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // 透明底标签（避免浅色系统色块透出）
    public static class Ui
    {
        public static Label Lbl(string text, Font font, Color fore)
        {
            return new Label { Text = text, Font = font, ForeColor = fore, BackColor = Color.Transparent, AutoSize = true };
        }
    }

    // 双缓冲容器：消除视图切换残影与闪烁
    public class BufferedPanel : Panel
    {
        public BufferedPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
    }
    public class BufferedFlow : FlowLayoutPanel
    {
        public BufferedFlow()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
    }

    // 圆角卡片面板
    public class CardPanel : Panel
    {
        public int Radius = 12;
        public Color Fill = Theme.Card;
        public Color Stroke = Theme.Border;
        public CardPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var p = Theme.Round(r, Radius))
            using (var b = new SolidBrush(Fill))
            using (var pen = new Pen(Stroke))
            {
                e.Graphics.FillPath(b, p);
                e.Graphics.DrawPath(pen, p);
            }
            base.OnPaint(e);
        }
    }

    // 扁平圆角按钮：accent=主操作, ghost=次操作, danger=危险, nav=侧栏
    public class FlatButton : Button
    {
        public string Kind = "ghost";
        public int Radius = 9;
        public string Glyph = "";
        bool _hover, _down;
        public FlatButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.FBody;
            Cursor = Cursors.Hand;
            Height = 32;
        }
        // 自绘图标占位必须计入自动尺寸；注意 Button 基类 GetPreferredSize 返回当前尺寸，
        // 在其上累加会导致每次布局越涨越大，故这里直接按文字+图标实测
        public override Size GetPreferredSize(Size proposedSize)
        {
            var ts = TextRenderer.MeasureText(Text ?? "", Font);
            int w = ts.Width + 24;
            int h = Math.Max(32, ts.Height + 10);
            if (Glyph.Length > 0)
            {
                var gs = TextRenderer.MeasureText(Glyph, Theme.FIcon);
                w += gs.Width + 5;
                h = Math.Max(h, gs.Height + 10);
            }
            return new Size(w, h);
        }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            // 卡片上的自绘控件：圆角外必须露卡片填充色而非页面底色，否则出现"黑色小角"
            var bg = Parent is CardPanel cp ? cp.Fill : (Parent != null ? Parent.BackColor : Theme.Bg);
            g.Clear(bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color fill, fore = Theme.Text, stroke = Color.Transparent;
            if (Kind == "accent")
            {
                fill = _down ? ControlPaint.Dark(Theme.Accent, 0.1f) : (_hover ? ControlPaint.Light(Theme.Accent, 0.08f) : Theme.Accent);
                fore = Color.White;
            }
            else if (Kind == "danger")
            {
                fill = _hover ? Mix(Theme.Red, Theme.Card, 0.28f) : Mix(Theme.Red, Theme.Card, 0.16f);
                fore = Theme.Red;
            }
            else if (Kind == "nav")
            {
                fill = _hover ? Theme.CardHover : (Tag as string == "active" ? Theme.Card : Theme.Panel);
                fore = Tag as string == "active" ? Theme.Text : Theme.Sub;
                if (Tag as string == "active") stroke = Theme.Border;
            }
            else
            {
                fill = _down ? Theme.Card : (_hover ? Theme.CardHover : Theme.Card);
                stroke = Theme.Border;
            }
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var p = Theme.Round(r, Radius))
            using (var b = new SolidBrush(fill))
            {
                g.FillPath(b, p);
                if (stroke != Color.Transparent) using (var pen = new Pen(stroke)) g.DrawPath(pen, p);
            }
            using (var gf = new SolidBrush(fore))
            {
                if (Glyph.Length > 0)
                {
                    // 图标+文字作为整体居中，任何宽度/缩放下都不重叠
                    var gs = g.MeasureString(Glyph, Theme.FIcon);
                    var ts = g.MeasureString(Text, Font);
                    float total = gs.Width + 5 + ts.Width;
                    float sx = Math.Max(6, (Width - total) / 2);
                    g.DrawString(Glyph, Theme.FIcon, gf, sx, (Height - gs.Height) / 2);
                    g.DrawString(Text, Font, gf, sx + gs.Width + 5, (Height - ts.Height) / 2);
                }
                else
                {
                    var ts = g.MeasureString(Text, Font);
                    g.DrawString(Text, Font, gf, (Width - ts.Width) / 2, (Height - ts.Height) / 2);
                }
            }
        }
        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb(
                (int)(a.R * t + b.R * (1 - t)),
                (int)(a.G * t + b.G * (1 - t)),
                (int)(a.B * t + b.B * (1 - t)));
        }
    }

    // 深色菜单渲染器（下拉选项用）
    public class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Theme.Panel;
        public override Color ImageMarginGradientBegin => Theme.Panel;
        public override Color ImageMarginGradientMiddle => Theme.Panel;
        public override Color ImageMarginGradientEnd => Theme.Panel;
        public override Color MenuBorder => Theme.Border;
        public override Color MenuItemBorder => Theme.Border;
        public override Color MenuItemSelected => Theme.CardHover;
        public override Color MenuItemSelectedGradientBegin => Theme.CardHover;
        public override Color MenuItemSelectedGradientEnd => Theme.CardHover;
        public override Color MenuItemPressedGradientBegin => Theme.Card;
        public override Color MenuItemPressedGradientEnd => Theme.Card;
        public override Color SeparatorDark => Theme.Border;
        public override Color SeparatorLight => Theme.Border;
        public override Color CheckBackground => Theme.Accent;
        public override Color CheckSelectedBackground => Theme.Accent;
    }
    public class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable()) { }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = Theme.Text;
            base.OnRenderItemText(e);
        }
    }

    // 自绘深色下拉选择器（替代系统 ComboBox，观感统一）
    public class DarkPicker : Panel
    {
        public string[] Items = new string[0];
        public int SelectedIndex;
        public event EventHandler Changed;
        bool _hover;
        public DarkPicker()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = 32;
            Cursor = Cursors.Hand;
            BackColor = Theme.Bg;
        }
        public string SelectedItem => SelectedIndex >= 0 && SelectedIndex < Items.Length ? Items[SelectedIndex] : "";
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var menu = new ContextMenuStrip { Renderer = new DarkMenuRenderer(), BackColor = Theme.Panel, ForeColor = Theme.Text, Font = Theme.FBody, ShowImageMargin = false };
            for (int i = 0; i < Items.Length; i++)
            {
                int idx = i;
                var it = new ToolStripMenuItem(Items[i]) { Checked = i == SelectedIndex, CheckOnClick = false };
                it.Click += (s, ev) =>
                {
                    SelectedIndex = idx;
                    Invalidate();
                    Changed?.Invoke(this, EventArgs.Empty);
                };
                menu.Items.Add(it);
            }
            // 每次点击新建菜单：关闭即释放，避免句柄随使用次数累积
            menu.Closed += (s, ev) => menu.Dispose();
            menu.Show(this, new Point(0, Height + 2));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            // 卡片上的自绘控件：圆角外必须露卡片填充色而非页面底色，否则出现"黑色小角"
            var bg = Parent is CardPanel cp ? cp.Fill : (Parent != null ? Parent.BackColor : Theme.Bg);
            g.Clear(bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var p = Theme.Round(r, 9))
            using (var b = new SolidBrush(_hover ? Theme.CardHover : Theme.Card))
            using (var pen = new Pen(Theme.Border))
            {
                g.FillPath(b, p);
                g.DrawPath(pen, p);
            }
            using (var f = new SolidBrush(Theme.Text))
                g.DrawString(SelectedItem, Font, f, 10, (Height - g.MeasureString(SelectedItem, Font).Height) / 2);
            using (var f = new SolidBrush(Theme.Sub))
            {
                var gs = g.MeasureString("\uE70D", Theme.FIcon);
                g.DrawString("\uE70D", Theme.FIcon, f, Width - gs.Width - 8, (Height - gs.Height) / 2);
            }
        }
    }

    // 深色双缓冲列表（自绘由使用方处理）
    public class DarkList : ListView
    {
        // 客户区宽变化（滚动条出现/消失）不触发 Resize，这里补触发列宽重排
        public Action Refit;
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (Refit != null && (m.Msg == 0x05 || m.Msg == 0x47 || m.Msg == 0x115 || m.Msg == 0x20A)) Refit();
        }
        public DarkList()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            typeof(ListView).InvokeMember("DoubleBuffered",
                System.Reflection.BindingFlags.SetProperty | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                null, this, new object[] { true });
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            BorderStyle = BorderStyle.None;
            Font = Theme.FBody;
            OwnerDraw = true;
            FullRowSelect = true;
            GridLines = false;
            HideSelection = false;
            MultiSelect = true;
            HeaderStyle = ColumnHeaderStyle.Clickable; // 点击排序开放；拖拽调宽/换序由 HeaderLock 拦截
            ColumnWidthChanging += (s, e) => { e.Cancel = true; e.NewWidth = Columns[e.ColumnIndex].Width; }; // 双保险：禁拖拽调宽
        }
    }

    // 圆角输入框容器
    public class InputBox : CardPanel
    {
        public TextBox Inner;
        public InputBox(string cue)
        {
            Radius = 10;
            Fill = Theme.Panel;
            Height = 38;
            Inner = new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = Theme.Panel,
                ForeColor = Theme.Text,
                Font = Theme.FBody,
                Dock = DockStyle.Fill
            };
            Inner.HandleCreated += (s, e) =>
                SendMessage(Inner.Handle, 0x1501, (IntPtr)1, cue);
            Controls.Add(Inner);
            Padding = new Padding(12, 9, 12, 6);
        }
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
    }
}