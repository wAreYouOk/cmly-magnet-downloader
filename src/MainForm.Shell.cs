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
        void BuildShell()
        {
            // 顶部细条：无系统标题栏，拖动/双击最大化/窗口按钮均在此
            _top = new BufferedPanel { Dock = DockStyle.Top, Height = 34, BackColor = Theme.Bg };
            _top.MouseDown += CaptionDrag;
            _top.DoubleClick += (s, e) => ToggleMax();
            var wclose = new FlatButton { Text = "\uE8BB", Kind = "ghost", Size = new Size(42, 26), Anchor = AnchorStyles.Top | AnchorStyles.Right, Font = Theme.FIcon, Radius = 6, AccessibleName = "关闭" };
            wclose.Click += (s, e) => Close();
            wclose.MouseEnter += (s, e) => wclose.Kind = "danger";
            wclose.MouseLeave += (s, e) => wclose.Kind = "ghost";
            var wmax = new FlatButton { Text = "\uE922", Kind = "ghost", Size = new Size(42, 26), Anchor = AnchorStyles.Top | AnchorStyles.Right, Font = Theme.FIcon, Radius = 6, AccessibleName = "最大化" };
            wmax.Click += (s, e) => ToggleMax();
            _wmax = wmax;
            var wmin = new FlatButton { Text = "\uE921", Kind = "ghost", Size = new Size(42, 26), Anchor = AnchorStyles.Top | AnchorStyles.Right, Font = Theme.FIcon, Radius = 6, AccessibleName = "最小化" };
            wmin.Click += (s, e) => WindowState = FormWindowState.Minimized;
            _top.Controls.AddRange(new Control[] { wclose, wmax, wmin });
            _top.Resize += (s, e) =>
            {
                wclose.Location = new Point(_top.Width - 48, 4);
                wmax.Location = new Point(_top.Width - 92, 4);
                wmin.Location = new Point(_top.Width - 136, 4);
            };
            Controls.Add(_top);

            _status = new BufferedPanel { Dock = DockStyle.Bottom, Height = 30, BackColor = Theme.Panel };
            _stEngine = new Label { Dock = DockStyle.Left, AutoSize = false, Width = 460, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Sub, Font = Theme.FSmall, BackColor = Color.Transparent, Padding = new Padding(14, 0, 0, 0) };
            _stSpeed = new Label { Dock = DockStyle.Right, AutoSize = false, Width = 420, TextAlign = ContentAlignment.MiddleRight, ForeColor = Theme.Sub, Font = Theme.FSmall, BackColor = Color.Transparent, Padding = new Padding(0, 0, 14, 0) };
            _status.Controls.AddRange(new Control[] { _stEngine, _stSpeed });
            Controls.Add(_status);

            _sidebar = new BufferedPanel { Dock = DockStyle.Left, Width = 196, BackColor = Theme.Panel, Padding = new Padding(10, 12, 10, 12) };
            _navSearch = Nav("\uE721", "磁力搜索", "search");
            _navDown = Nav("\uE896", "下载任务", "down");
            _navSet = Nav("\uE713", "设置与引擎", "set");
            var sideFlow = new BufferedFlow { Dock = DockStyle.Top, Height = 158, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Panel };
            sideFlow.Controls.AddRange(new Control[] { _navSearch, _navDown, _navSet });
            var sideTip = new Label { Dock = DockStyle.Bottom, Height = 96, ForeColor = Theme.Sub, Font = Theme.FSmall, BackColor = Color.Transparent, Text = "内置 qBittorrent 5.3.1\n+ aMule 3.2.0 双引擎\n默认不限速 · 下完即停", Padding = new Padding(6, 0, 0, 0) };
            var brand = new BufferedPanel { Dock = DockStyle.Top, Height = 62, BackColor = Theme.Panel };
            var brandIcon = new PictureBox { Size = new Size(28, 28), Location = new Point(6, 8), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent };
            try { using (var ic = Icon.ExtractAssociatedIcon(Application.ExecutablePath)) brandIcon.Image = ic.ToBitmap(); } catch { }
            brand.Controls.Add(brandIcon);
            brand.Controls.Add(new Label { Text = "Cmly 下载", Font = Theme.FTitle, ForeColor = Theme.Text, BackColor = Color.Transparent, AutoSize = true, Location = new Point(38, 6) });
            brand.Controls.Add(new Label { Text = "搜索 · 下载 一体 v0.1 正式版", Font = Theme.FSmall, ForeColor = Theme.Sub, BackColor = Color.Transparent, AutoSize = true, Location = new Point(40, 28) });
            _sidebar.Controls.Add(sideFlow);
            _sidebar.Controls.Add(sideTip);
            _sidebar.Controls.Add(brand);
            Controls.Add(_sidebar);

            _content = new BufferedPanel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(16, 12, 16, 12) };
            Controls.Add(_content);
            _content.BringToFront();

            _toast = new Label { AutoSize = true, MaximumSize = new Size(460, 0), TextAlign = ContentAlignment.MiddleCenter, BackColor = Theme.Card, ForeColor = Theme.Text, Font = Theme.FBody, Visible = false, Anchor = AnchorStyles.Top | AnchorStyles.Right, Padding = new Padding(14, 8, 14, 8) };
            _content.Controls.Add(_toast);
            _content.Resize += (s, e) => { if (_toast.Visible) _toast.Location = new Point(Math.Max(8, _content.Width - _toast.Width - 20), 8); };
        }

        FlatButton Nav(string glyph, string text, string view)
        {
            var b = new FlatButton { Glyph = glyph, Text = text, Kind = "nav", Size = new Size(172, 42), Margin = new Padding(0, 0, 0, 6), Tag = "" };
            b.Click += (s, e) => ShowView(view);
            return b;
        }

        void ShowView(string v)
        {
            _activeView = v;
            _navSearch.Tag = v == "search" ? "active" : "";
            _navDown.Tag = v == "down" ? "active" : "";
            _navSet.Tag = v == "set" ? "active" : "";
            foreach (var n in new[] { _navSearch, _navDown, _navSet }) n.Invalidate();
            _vSearch.Visible = v == "search";
            _vDown.Visible = v == "down";
            _vSet.Visible = v == "set";
            if (v == "set") RefreshEngineInfo();
            if (v == "search") FitCols(_lvSearch);
            else if (v == "down") { _layoutDownView?.Invoke(); FitCols(_lvDown); }
            _content.Invalidate(true);
            _content.Update();
        }

        void Toast(string msg)
        {
            if (_closing || !IsHandleCreated) return;
            _toast.Text = msg;
            _toast.Visible = true;
            _toast.BringToFront();
            _toast.Location = new Point(Math.Max(8, _content.Width - _toast.Width - 20), 8);
            _toastTimer.Stop(); _toastTimer.Start();
        }

        // 跨线程 UI 调用统一入口：窗口已关闭/未建句柄时静默丢弃，避免异步回调碰已释放控件
        void UiInvoke(Action a)
        {
            if (_closing || !IsHandleCreated) return;
            try { BeginInvoke(a); } catch { }
        }
    }
}