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
        // ── 下载视图 ──
        void BuildDownView()
        {
            _vDown = new BufferedPanel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            var head = new Label { Text = "下载任务", Font = Theme.FHead, ForeColor = Theme.Text, BackColor = Color.Transparent, Height = 34 };
            var bar = new BufferedPanel { Height = 48, BackColor = Theme.Bg };
            _link = new InputBox("粘贴 magnet / ed2k / 种子URL，多条换行；也可拖入 .torrent 文件") { Location = new Point(0, 5), Size = new Size(520, 38) };
            _link.Inner.KeyDown += async (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await AddFromBox(); } };
            var ba = new FlatButton { Text = "添加", Glyph = "\uE710", Kind = "accent", Location = new Point(530, 6), AutoSize = true };
            ba.Click += async (s, e) => await AddFromBox();
            var bp = new FlatButton { Text = "选择文件夹", Location = new Point(626, 6), AutoSize = true };
            bp.Click += (s, e) => PickDir();
            var bo = new FlatButton { Text = "打开目录", Location = new Point(738, 6), AutoSize = true };
            bo.Click += (s, e) => { try { Directory.CreateDirectory(_saveDir); Process.Start("explorer.exe", _saveDir); } catch { } };
            bar.Controls.AddRange(new Control[] { _link, ba, bp, bo });
            bar.Resize += (s, e) => { _link.Width = Math.Max(240, bar.Width - 320); ba.Left = _link.Right + 10; bp.Left = ba.Right + 8; bo.Left = bp.Right + 8; };
            _lvDown = new DarkList { View = View.Details };
            _lvDown.Columns.Add("名称", 380);
            _lvDown.Columns.Add("大小", 84);
            _lvDown.Columns.Add("进度", 150);
            _lvDown.Columns.Add("速度", 92);
            _lvDown.Columns.Add("剩余", 84);
            _lvDown.Columns.Add("做种/连", 76);
            _lvDown.Columns.Add("状态", 120);
            WireDraw(_lvDown, 2, 6);
            _lvDown.DoubleClick += (s, e) => { try { Process.Start("explorer.exe", _saveDir); } catch { } };
            var foot = new BufferedPanel { Height = 84, BackColor = Theme.Bg };
            // 手动排布操作按钮：FlowLayoutPanel 在自动尺寸下会把按钮拉成整行宽并裁掉换行
            var footBtns = new BufferedPanel { Height = 40, BackColor = Theme.Bg };
            void LayoutFoot()
            {
                int avail = Math.Max(200, foot.ClientSize.Width - 2);
                int x = 0, y = 4;
                foreach (Control c in footBtns.Controls)
                {
                    var b = (FlatButton)c;
                    int w = b.GetPreferredSize(Size.Empty).Width;
                    if (x > 0 && x + w > avail) { x = 0; y += 38; }
                    b.Location = new Point(x, y);
                    b.Size = new Size(w, 32);
                    x += w + 6;
                }
                int hBtns = y + 36;
                footBtns.SetBounds(0, 4, foot.ClientSize.Width, hBtns);
                foot.Height = hBtns + 34;
            }
            foreach (var mb in new[] {
                Mk("暂停", "\uE769", async (s, e) => await ForSelected(async (eng, id) => { _autoPaused.Remove(eng + ":" + id); if (eng == "bt") await _qbit.PauseAsync(id); else await Task.Run(() => _amule.Pause(id)); })),
                Mk("继续", "\uE768", async (s, e) => await ForSelected(async (eng, id) => { _autoPaused.Remove(eng + ":" + id); if (eng == "bt") await _qbit.ResumeAsync(id); else await Task.Run(() => _amule.Resume(id)); })),
                Mk("删除任务", "\uE74D", async (s, e) => await DelSelected(false)),
                Mk("删除+文件", "", async (s, e) => await DelSelected(true), "danger"),
                Mk("顺序下载", "", async (s, e) => await ForSelected(async (eng, id) => { if (eng == "bt") await _qbit.ToggleSequentialAsync(id); else Toast("ed2k 不支持顺序下载"); })),
                Mk("首尾优先", "", async (s, e) => await ForSelected(async (eng, id) => { if (eng == "bt") await _qbit.ToggleFirstLastAsync(id); else Toast("ed2k 不支持首尾优先"); })),
                Mk("重新汇报", "", async (s, e) => await ForSelected(async (eng, id) => { if (eng == "bt") await _qbit.ReannounceAsync(id); else Toast("ed2k 无需汇报"); })),
                Mk("清空已完成", "", async (s, e) => await ClearDone()) })
            { mb.AutoSize = false; footBtns.Controls.Add(mb); }
            _downInfo = new Label { Height = 30, ForeColor = Theme.Sub, Font = Theme.FSmall, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft, Text = "保存目录: " + _saveDir };
            foot.Controls.Add(_downInfo);
            foot.Controls.Add(footBtns);
            // 下载页改用手动定界，不再依赖 Dock 布局引擎：最小化/恢复后嵌套 Dock 的面板
            // 会被引擎按陈旧边界重排，导致底栏整块掉到列表中间被覆盖（按钮“消失”）。
            void LayoutDown()
            {
                int w = _vDown.ClientSize.Width, h = _vDown.ClientSize.Height;
                head.SetBounds(0, 0, w, 34);
                bar.SetBounds(0, 34, w, 48);
                foot.Width = w; // 先固定底栏宽度，供 LayoutFoot 判换行（避免读到残留的窄宽度导致整列换行）
                LayoutFoot();
                int footH = foot.Height;
                int listH = h - 34 - 48 - footH;
                foot.SetBounds(0, 34 + 48 + listH, w, footH);
                _lvDown.SetBounds(0, 34 + 48, w, listH);
                _downInfo.SetBounds(0, footH - 30, w, 30);
            }
            _layoutDownView = LayoutDown;
            _vDown.Resize += (s, e) => LayoutDown();
            _vDown.Controls.Add(_lvDown);
            _vDown.Controls.Add(foot);
            _vDown.Controls.Add(bar);
            _vDown.Controls.Add(head);
            _content.Controls.Add(_vDown);
        }

        FlatButton Mk(string t, string glyph, EventHandler h, string kind = "ghost")
        {
            var b = new FlatButton { Text = t, Glyph = glyph, Kind = kind, AutoSize = true, Margin = new Padding(0, 0, 6, 0), Height = 32 };
            b.Click += h;
            return b;
        }

        async Task AddFromBox()
        {
            var lines = _link.Inner.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            _link.Inner.Clear();
            await AddLines(lines);
        }
    }
}