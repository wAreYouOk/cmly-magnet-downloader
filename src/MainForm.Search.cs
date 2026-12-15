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
        // ── 搜索视图 ──
        void BuildSearchView()
        {
            _vSearch = new BufferedPanel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            var head = new Label { Text = "磁力搜索", Font = Theme.FHead, ForeColor = Theme.Text, BackColor = Color.Transparent, Dock = DockStyle.Top, Height = 34 };
            var bar = new BufferedPanel { Dock = DockStyle.Top, Height = 48, BackColor = Theme.Bg };
            _q = new InputBox("输入关键词，如：ubuntu / 纪录片 / 电影名") { Location = new Point(0, 5), Size = new Size(430, 38) };
            _q.Inner.KeyDown += async (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await DoSearch(); } };
            _srcCombo = new DarkPicker { Location = new Point(440, 6), Size = new Size(120, 32), Items = new[] { "全部来源", "BTSOW", "BT磁力天堂", "海盗湾" }, SelectedIndex = 0 };
            _pageCombo = new DarkPicker { Location = new Point(568, 6), Size = new Size(76, 32), Items = new[] { "1 页", "2 页", "3 页" }, SelectedIndex = 0 };
            var bs = new FlatButton { Text = "搜索", Glyph = "\uE721", Kind = "accent", Location = new Point(654, 6), AutoSize = true };
            bs.Click += async (s, e) => await DoSearch();
            var bc = new FlatButton { Text = "清空", Location = new Point(758, 6), AutoSize = true };
            bc.Click += (s, e) => { _results.Clear(); _lvSearch.Items.Clear(); _searchInfo.Text = "已清空"; };
            bar.Controls.AddRange(new Control[] { _q, _srcCombo, _pageCombo, bs, bc });
            bar.Resize += (s, e) => { _q.Width = Math.Max(240, bar.Width - 420); _srcCombo.Left = _q.Right + 10; _pageCombo.Left = _srcCombo.Right + 8; bs.Left = _pageCombo.Right + 10; bc.Left = bs.Right + 8; };
            _lvSearch = new DarkList { Dock = DockStyle.Fill, View = View.Details };
            _lvSearch.Columns.Add("标题", 520);
            _lvSearch.Columns.Add("大小", 90);
            _lvSearch.Columns.Add("做种", 60);
            _lvSearch.Columns.Add("下载", 60);
            _lvSearch.Columns.Add("日期", 92);
            _lvSearch.Columns.Add("来源", 92);
            WireDraw(_lvSearch, -1, -1);
            _lvSearch.DoubleClick += async (s, e) => await DownloadSelectedSearch();
            var foot = new BufferedPanel { Dock = DockStyle.Bottom, Height = 46, BackColor = Theme.Bg };
            var bd = new FlatButton { Text = "下载选中", Glyph = "\uE896", Kind = "accent", Location = new Point(0, 6), AutoSize = true };
            bd.Click += async (s, e) => await DownloadSelectedSearch();
            var bm = new FlatButton { Text = "复制磁链", Location = new Point(128, 6), AutoSize = true };
            bm.Click += (s, e) =>
            {
                var ms = _lvSearch.SelectedItems.Cast<ListViewItem>().Select(i => ((TorrentItem)i.Tag).Magnet).ToList();
                if (ms.Count == 0) { Toast("先选中结果"); return; }
                Clipboard.SetText(string.Join("\n", ms));
                Toast("已复制 " + ms.Count + " 条磁链");
            };
            _searchInfo = new Label { Location = new Point(240, 14), AutoSize = true, ForeColor = Theme.Sub, Font = Theme.FSmall, BackColor = Color.Transparent, Text = "三源聚合：BTSOW · BT磁力天堂 · 海盗湾" };
            foot.Controls.AddRange(new Control[] { bd, bm, _searchInfo });
            foot.Resize += (s, e) => { bm.Left = bd.Right + 8; _searchInfo.Left = bm.Right + 16; };
            _vSearch.Controls.Add(_lvSearch);
            _vSearch.Controls.Add(foot);
            _vSearch.Controls.Add(bar);
            _vSearch.Controls.Add(head);
            _content.Controls.Add(_vSearch);
        }

        async Task DoSearch()
        {
            string kw = _q.Inner.Text.Trim();
            if (kw.Length == 0) { Toast("输入关键词再搜索"); return; }
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _results.Clear(); _lvSearch.Items.Clear();
            _searchInfo.Text = "搜索中…";
            _lastKw = kw.ToLowerInvariant();
            int pages = _pageCombo.SelectedIndex + 1;
            var sources = new List<ISource>();
            string pick = _srcCombo.SelectedItem;
            var btsow = new BtsowSource(); var cltt = new BtclttSource(); var tpb = new TpbSource();
            if (pick == "全部来源" || pick == "BTSOW") sources.Add(btsow);
            if (pick == "全部来源" || pick == "BT磁力天堂") sources.Add(cltt);
            if (pick == "全部来源" || pick == "海盗湾") sources.Add(tpb);
            try { await Task.WhenAll(btsow.RefreshDomainAsync(ct), cltt.RefreshDomainAsync(ct)); } catch { }
            var bag = new System.Collections.Concurrent.ConcurrentBag<SourceResult>();
            var tasks = sources.Select(async src =>
            {
                try
                {
                    var rs = await src.SearchAsync(kw, pages, p => UiInvoke(() => _searchInfo.Text = src.Name + " " + p), ct);
                    foreach (var r in rs) { r.Source = src.Name; bag.Add(r); }
                    return rs.Count;
                }
                catch (OperationCanceledException) { return 0; }
                catch (Exception ex) { UiInvoke(() => _searchInfo.Text = src.Name + " 失败: " + ex.Message); return 0; }
            }).ToArray();
            await Task.WhenAll(tasks);
            if (ct.IsCancellationRequested || _closing || !IsHandleCreated) return;
            var seen = new HashSet<string>();
            foreach (var r in bag)
            {
                if (!seen.Add(r.Hash)) continue;
                string src = !string.IsNullOrEmpty(r.Source) ? r.Source : (r.Added.Length > 0 ? "海盗湾" : (r.Seeders >= 0 ? "海盗湾" : "BTSOW/天堂"));
                _results.Add(new TorrentItem { Hash = r.Hash, Title = r.Title, SizeBytes = r.SizeBytes, Seeders = r.Seeders, Leechers = r.Leechers, Source = src, Added = ParseDate(r.Added) });
            }
            FillSearch();
        }

        static DateTime? ParseDate(string s) { DateTime d; return DateTime.TryParse(s, out d) ? d : (DateTime?)null; }

        void FillSearch()
        {
            // 相关性过滤：标题含完整关键词=2，含任一分词=1，其余=0；有匹配时只展示匹配，杜绝无关热门刷屏
            string kw = (_lastKw ?? "").Trim().ToLowerInvariant();
            var tokens = kw.Split(new[] { ' ', '\t', '　' }, StringSplitOptions.RemoveEmptyEntries).Where(t => t.Length >= 2).ToArray();
            Func<TorrentItem, int> rel = x =>
            {
                if (kw.Length == 0) return 1;
                string t = (x.Title ?? "").ToLowerInvariant();
                if (t.Contains(kw)) return 2;
                return tokens.Any(tk => t.Contains(tk)) ? 1 : 0;
            };
            var matched = _results.Where(x => rel(x) > 0).ToList();
            bool filtered = kw.Length > 0 && matched.Count > 0 && matched.Count < _results.Count;
            var show = filtered ? matched : _results;
            _lvSearch.BeginUpdate();
            _lvSearch.Items.Clear();
            foreach (var it in show.OrderByDescending(rel).ThenByDescending(x => x.Seeders).ThenByDescending(x => x.SizeBytes))
            {
                var li = new ListViewItem(it.Title) { Tag = it };
                li.SubItems.Add(it.SizeText);
                li.SubItems.Add(it.Seeders >= 0 ? it.Seeders.ToString() : "-");
                li.SubItems.Add(it.Leechers >= 0 ? it.Leechers.ToString() : "-");
                li.SubItems.Add(it.Added.HasValue ? it.Added.Value.ToString("yyyy-MM-dd") : "-");
                li.SubItems.Add(it.Source);
                _lvSearch.Items.Add(li);
            }
            _lvSearch.EndUpdate();
            FitCols(_lvSearch);
            _searchInfo.Text = filtered
                ? "共 " + matched.Count + " 条标题匹配 · 已过滤 " + (_results.Count - matched.Count) + " 条无关结果 · 双击或选中后点\"下载选中\""
                : (kw.Length > 0 && matched.Count == 0 && _results.Count > 0
                    ? "无标题匹配，以下为各源热门候选 " + _results.Count + " 条 · 双击或选中后点\"下载选中\""
                    : "共 " + _results.Count + " 条结果 · 双击或选中后点\"下载选中\"");
        }

        async Task DownloadSelectedSearch()
        {
            var sel = _lvSearch.SelectedItems.Cast<ListViewItem>().Select(i => (TorrentItem)i.Tag).ToList();
            if (sel.Count == 0) { Toast("先选中搜索结果"); return; }
            await AddLines(sel.Select(x => x.Magnet));
            Toast("已添加 " + sel.Count + " 个下载任务");
            ShowView("down");
        }
    }
}