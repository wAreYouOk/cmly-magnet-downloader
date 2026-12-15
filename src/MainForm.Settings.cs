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
        // ── 设置视图 ──
        void BuildSetView()
        {
            _vSet = new BufferedPanel { Dock = DockStyle.Fill, BackColor = Theme.Bg, AutoScroll = true };
            _vSet.HandleCreated += (s, e) => { try { SetWindowTheme(_vSet.Handle, _themeDark ? "DarkMode_Explorer" : "Explorer", null); } catch { } };
            var head = Ui.Lbl("设置与引擎", Theme.FHead, Theme.Text);
            head.Dock = DockStyle.Top; head.Height = 34; head.AutoSize = false;
            var flow = new BufferedFlow { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Bg, Padding = new Padding(0, 6, 0, 0) };
            flow.HandleCreated += (s, e) => { try { SetWindowTheme(flow.Handle, _themeDark ? "DarkMode_Explorer" : "Explorer", null); } catch { } };
            // 主题切换
            var c0 = new CardPanel { Size = new Size(760, 92), Margin = new Padding(0, 0, 0, 12) };
            var t0 = Ui.Lbl("界面主题", Theme.FTitle, Theme.Text); t0.Location = new Point(16, 12); c0.Controls.Add(t0);
            var bDark = new FlatButton { Text = "深色", Glyph = "\uE708", Kind = _themeDark ? "accent" : "ghost", Location = new Point(16, 44), AutoSize = true };
            var bLight = new FlatButton { Text = "浅色", Glyph = "\uE706", Kind = _themeDark ? "ghost" : "accent", Location = new Point(120, 44), AutoSize = true };
            bDark.Click += (s, e) => SwitchTheme(true);
            bLight.Click += (s, e) => SwitchTheme(false);
            var t0h = Ui.Lbl("默认深色；切换后自动重启生效", Theme.FSmall, Theme.Sub); t0h.Location = new Point(120 + bLight.PreferredSize.Width + 16, 52); c0.Controls.Add(t0h);
            c0.Controls.AddRange(new Control[] { bDark, bLight });
            // 保存目录
            var c1 = new CardPanel { Size = new Size(760, 92), Margin = new Padding(0, 0, 0, 12) };
            var t1 = Ui.Lbl("保存目录", Theme.FTitle, Theme.Text); t1.Location = new Point(16, 12); c1.Controls.Add(t1);
            _setDir = new TextBox { Location = new Point(16, 44), Size = new Size(520, 28), BorderStyle = BorderStyle.None, BackColor = Theme.Bg, ForeColor = Theme.Text, Text = _saveDir, ReadOnly = true };
            var pick = new FlatButton { Text = "选择文件夹", Glyph = "\uE8B7", Location = new Point(548, 42), AutoSize = true };
            pick.Click += (s, e) => PickDir();
            var open = new FlatButton { Text = "打开", Glyph = "\uE8E5", Location = new Point(548 + pick.PreferredSize.Width + 8, 42), AutoSize = true };
            open.Click += (s, e) => { try { Process.Start("explorer.exe", _saveDir); } catch { } };
            c1.Controls.AddRange(new Control[] { _setDir, pick, open });
            // 限速
            var c2 = new CardPanel { Size = new Size(760, 92), Margin = new Padding(0, 0, 0, 12) };
            var t2 = Ui.Lbl("全局限速（KB/s，0 = 不限；默认不限）", Theme.FTitle, Theme.Text); t2.Location = new Point(16, 12); c2.Controls.Add(t2);
            _limD = new TextBox { Location = new Point(16, 46), Size = new Size(110, 26), BorderStyle = BorderStyle.None, BackColor = Theme.Bg, ForeColor = Theme.Text, Text = "0" };
            _limU = new TextBox { Location = new Point(180, 46), Size = new Size(110, 26), BorderStyle = BorderStyle.None, BackColor = Theme.Bg, ForeColor = Theme.Text, Text = "0" };
            var ld = Ui.Lbl("下载", Theme.FBody, Theme.Sub); ld.Location = new Point(132, 50); c2.Controls.Add(ld);
            var lu = Ui.Lbl("上传", Theme.FBody, Theme.Sub); lu.Location = new Point(296, 50); c2.Controls.Add(lu);
            var apply = new FlatButton { Text = "应用", Kind = "accent", Location = new Point(360, 44), Size = new Size(88, 32) };
            apply.Click += async (s, e) =>
            {
                try
                {
                    if (_qbit == null) { Toast("BT 引擎未就绪"); return; }
                    await _qbit.SetGlobalLimitsAsync(long.Parse(_limD.Text) * 1024, long.Parse(_limU.Text) * 1024);
                    Toast("限速已应用");
                }
                catch (Exception ex) { Toast(ex.Message); }
            };
            c2.Controls.AddRange(new Control[] { _limD, _limU, apply });
            // 并发下载个数
            var c2b = new CardPanel { Size = new Size(760, 92), Margin = new Padding(0, 0, 0, 12) };
            var t2b = Ui.Lbl("并发下载个数（同时下载的任务数，超出自动排队等待；默认 3）", Theme.FTitle, Theme.Text); t2b.Location = new Point(16, 12); c2b.Controls.Add(t2b);
            _maxDlBox = new TextBox { Location = new Point(16, 46), Size = new Size(110, 26), BorderStyle = BorderStyle.None, BackColor = Theme.Bg, ForeColor = Theme.Text, Text = _maxDl.ToString() };
            var ln = Ui.Lbl("个（1~16）", Theme.FBody, Theme.Sub); ln.Location = new Point(132, 50); c2b.Controls.Add(ln);
            var applyN = new FlatButton { Text = "应用", Kind = "accent", Location = new Point(240, 44), Size = new Size(88, 32) };
            applyN.Click += (s, e) =>
            {
                int v;
                if (!int.TryParse(_maxDlBox.Text.Trim(), out v) || v < 1 || v > 16) { Toast("请输入 1~16 的整数"); return; }
                _maxDl = v; _maxDlBox.Text = v.ToString(); SaveSettings();
                Toast("并发下载个数已设为 " + v + "，超出部分自动排队");
            };
            c2b.Controls.AddRange(new Control[] { _maxDlBox, ln, applyN });
            // 引擎状态
            var c3 = new CardPanel { Size = new Size(760, 232), Margin = new Padding(0, 0, 0, 12) };
            _engCard = c3;
            var t3 = Ui.Lbl("引擎状态", Theme.FTitle, Theme.Text); t3.Location = new Point(16, 12); c3.Controls.Add(t3);
            _engInfo = new TextBox { Location = new Point(16, 42), Size = new Size(640, 172), Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Theme.Bg, ForeColor = Theme.Sub, Font = Theme.FSmall };
            var refresh = new FlatButton { Text = "刷新", Glyph = "\uE72C", Location = new Point(668, 42), AutoSize = true };
            refresh.Click += (s, e) => RefreshEngineInfo();
            c3.Controls.AddRange(new Control[] { _engInfo, refresh });
            // 关于
            var c4 = new CardPanel { Size = new Size(760, 110), Margin = new Padding(0, 0, 0, 12) };
            var t4 = Ui.Lbl("关于 Cmly 下载 v0.1 正式版", Theme.FTitle, Theme.Text); t4.Location = new Point(16, 12); c4.Controls.Add(t4);
            var t4b = Ui.Lbl("搜索聚合 BTSOW / BT磁力天堂 / 海盗湾；下载内置 qBittorrent 5.3.1 (libtorrent) 与 aMule 3.2.0。\n引擎以开源协议 (GPLv2+/GPLv3) 分发；数据目录 %LOCALAPPDATA%\\MagnetDL。", Theme.FSmall, Theme.Sub);
            t4b.Location = new Point(16, 44); t4b.AutoSize = false; t4b.Size = new Size(720, 50); c4.Controls.Add(t4b);
            flow.Controls.AddRange(new Control[] { c0, c1, c2, c2b, c3, c4 });
            // 卡片宽度随窗口自适应；内部控件右对齐链式排布，任何 DPI/窗口宽度都不裁切
            void LayoutSet()
            {
                int cw = Math.Max(560, flow.ClientSize.Width - 24);
                c0.Width = c1.Width = c2.Width = c2b.Width = c3.Width = c4.Width = cw;
                // 右侧按钮按实际宽度回推，留 16px 内边距（与左侧对称），高 DPI 加宽也不贴边/裁切
                open.Left = cw - 16 - open.Width;
                pick.Left = open.Left - 10 - pick.Width;
                _setDir.Width = Math.Max(160, pick.Left - 12 - 16);
                refresh.Left = cw - 16 - refresh.Width;
                _engInfo.Width = Math.Max(200, refresh.Left - 12 - 16);
                t4b.Width = cw - 40;
            }
            flow.Resize += (s, e) => LayoutSet();
            LayoutSet();
            _vSet.Controls.Add(flow);
            _vSet.Controls.Add(head);
            _content.Controls.Add(_vSet);
        }

        void SwitchTheme(bool dark)
        {
            if (dark == _themeDark) return;
            _themeDark = dark;
            SaveSettings();
            Application.Restart();
        }

        async void RefreshEngineInfo()
        {
            string s = "BT 引擎 (qBittorrent / libtorrent)\r\n";
            try { s += "  版本 " + await _qbit.VersionAsync() + "   运行中=" + _qbit.IsRunning + "\r\n"; } catch (Exception ex) { s += "  " + ex.Message + "\r\n"; }
            // aMule REST 为同步阻塞调用，放后台线程，避免卡 UI
            string ed = _amule != null ? await Task.Run(() => _amule.StatusText()) : "未启动";
            if (_closing || !IsHandleCreated) return;
            s += "\r\ned2k 引擎 (aMule)\r\n  " + ed + "\r\n";
            s += "\r\n保存目录: " + _saveDir + "\r\n数据目录: " + EnginePack.DataRoot;
            _engInfo.Text = s;
            int lines = s.Split('\n').Length;
            _engInfo.Height = lines * (_engInfo.Font.Height + 4) + 12;
            if (_engCard != null) _engCard.Height = _engInfo.Bottom + 16;
        }
    }
}