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
        // ── 引擎与任务逻辑（沿用 v2.1）──
        string LoadSettings()
        {
            try
            {
                string p = Path.Combine(EnginePack.DataRoot, "settings.json");
                if (File.Exists(p))
                {
                    var js = new System.Web.Script.Serialization.JavaScriptSerializer();
                    var d = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(p));
                    if (d.ContainsKey("maxDl")) { int v; if (int.TryParse(d["maxDl"].ToString(), out v) && v >= 1 && v <= 16) _maxDl = v; }
                    if (d.ContainsKey("saveDir")) return d["saveDir"].ToString();
                }
            }
            catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "MagnetDL");
        }
        void SaveSettings()
        {
            try
            {
                var js = new System.Web.Script.Serialization.JavaScriptSerializer();
                File.WriteAllText(Path.Combine(EnginePack.DataRoot, "settings.json"), js.Serialize(new Dictionary<string, object> { { "saveDir", _saveDir }, { "theme", _themeDark ? "dark" : "light" }, { "maxDl", _maxDl } }));
            }
            catch { }
        }

        bool LoadTheme()
        {
            try
            {
                string p = Path.Combine(EnginePack.DataRoot, "settings.json");
                if (File.Exists(p))
                {
                    var js = new System.Web.Script.Serialization.JavaScriptSerializer();
                    var d = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(p));
                    if (d.ContainsKey("theme")) return d["theme"].ToString() != "light";
                }
            }
            catch { }
            return true;
        }

        async Task StartEngines()
        {
            _stEngine.Text = "● 正在部署内置引擎…";
            _stEngine.ForeColor = Theme.Amber;
            var errs = new System.Collections.Concurrent.ConcurrentBag<string>();
            await Task.Run(async () =>
            {
                string root = null;
                // 先清孤儿引擎再解包/启动：避免旧进程锁住文件导致解包失败或 profile 冲突
                CleanupStray(EnginePack.EngineRoot);
                try { root = EnginePack.Ensure(); } catch (Exception ex) { errs.Add("解包: " + ex.Message); }
                if (root == null) return;
                EnginePack.EnsureFirewall(root);
                var tq = Task.Run(async () =>
                {
                    try { var q = new QbitClient(); await q.StartAsync(root, _saveDir); q.HideWindows(); _qbit = q; }
                    catch (Exception ex) { errs.Add("BT: " + ex.Message); }
                });
                var ta = Task.Run(() =>
                {
                    try { _amule = new AmuleClient(Path.Combine(root, "engine_amule", "bin"), Path.Combine(EnginePack.DataRoot, "amule"), _saveDir); }
                    catch (Exception ex) { errs.Add("ed2k: " + ex.Message); }
                });
                await Task.WhenAll(tq, ta);
            });
            if (_closing || !IsHandleCreated) return;
            _ready = true;
            _btOk = !errs.Any(x => x.StartsWith("BT"));
            _edOk = !errs.Any(x => x.StartsWith("ed2k"));
            _timer.Start(); _watch.Start();
            if (errs.IsEmpty) { _stEngine.ForeColor = Theme.Green; _stEngine.Text = "● 双引擎就绪 · BT + ed2k"; Toast("双引擎就绪，开始搜索或添加链接"); }
            else { _stEngine.ForeColor = Theme.Red; _stEngine.Text = "● 引擎异常: " + string.Join(" ", errs); }
        }

        // 清理上次崩溃/退出竞态遗留的孤儿引擎（仅认本数据目录下的可执行文件，不误杀用户自装软件）
        static void CleanupStray(string root)
        {
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    string n = p.ProcessName.ToLowerInvariant();
                    if (n != "qbittorrent" && n != "amuled" && n != "amuleapi") continue;
                    string path = p.MainModule.FileName;
                    if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    {
                        p.Kill();
                        p.WaitForExit(3000);
                    }
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
        }

        async Task WatchEngines()
        {
            if (!_ready || _closing) return;
            // 单飞：重启引擎可能耗时 >10s，禁止看门狗重叠触发导致双实例抢 profile
            if (System.Threading.Interlocked.CompareExchange(ref _watchBusy, 1, 0) != 0) return;
            try
            {
                if (_qbit != null) _qbit.HideWindows();
                if (_qbit != null && !_qbit.IsRunning)
                {
                    _qbit.Dispose();
                    var q = new QbitClient(); await q.StartAsync(EnginePack.EngineRoot, _saveDir); q.HideWindows(); _qbit = q;
                }
                if (_amule != null && !_amule.Running)
                {
                    _amule.Dispose();
                    _amule = await Task.Run(() => new AmuleClient(Path.Combine(EnginePack.EngineRoot, "engine_amule", "bin"), Path.Combine(EnginePack.DataRoot, "amule"), _saveDir));
                }
            }
            catch { }
            finally { System.Threading.Interlocked.Exchange(ref _watchBusy, 0); }
        }

        async Task OnDrop(DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                var tor = files.Where(f => f.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (tor.Length > 0 && _qbit != null)
                {
                    try { foreach (var f in tor) await _qbit.AddTorrentFileAsync(f, _saveDir, false, false); Toast("已添加 " + tor.Length + " 个种子"); ShowView("down"); }
                    catch (Exception ex) { Toast(ex.Message); }
                }
                var links = new string[0];
                try { links = files.Where(f => f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)).SelectMany(f => File.ReadAllLines(f)).ToArray(); }
                catch (Exception ex) { Toast("读取链接文件失败: " + ex.Message); }
                if (links.Length > 0) await AddLines(links);
            }
            else if (e.Data.GetDataPresent(DataFormats.Text)) await AddLines(new[] { (string)e.Data.GetData(DataFormats.Text) });
        }

        async Task AddLines(IEnumerable<string> lines)
        {
            if (!_ready) { Toast("引擎尚未就绪"); return; }
            var bt = new List<string>(); var ed = new List<string>();
            foreach (var raw in lines)
            {
                string s = raw.Trim();
                if (s.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) || s.StartsWith("http", StringComparison.OrdinalIgnoreCase)) bt.Add(s);
                else if (s.StartsWith("ed2k://", StringComparison.OrdinalIgnoreCase)) ed.Add(s);
            }
            var errs = new List<string>();
            if (bt.Count > 0 && _qbit != null) { try { await _qbit.AddMagnetAsync(string.Join("\n", bt), _saveDir, false, false); } catch (Exception ex) { errs.Add(ex.Message); } }
            if (ed.Count > 0 && _amule != null) { try { await Task.Run(() => _amule.AddLinks(ed)); } catch (Exception ex) { errs.Add(ex.Message); } }
            if (errs.Count > 0) Toast(string.Join(" ", errs));
            else if (bt.Count + ed.Count > 0) Toast("已提交 " + (bt.Count + ed.Count) + " 条链接");
        }

        void PickDir()
        {
            using (var d = new FolderBrowserDialog { SelectedPath = _saveDir, Description = "选择下载保存目录" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                _saveDir = d.SelectedPath;
                _setDir.Text = _saveDir;
                _downInfo.Text = "保存目录: " + _saveDir;
                Directory.CreateDirectory(_saveDir);
                SaveSettings();
                var dir = _saveDir;
                Task.Run(async () =>
                {
                    try { if (_qbit != null) await _qbit.SetSavePathAsync(dir); } catch { }
                    try { if (_amule != null) _amule.SetIncoming(dir); } catch { }
                });
                Toast("保存目录已切换");
            }
        }
    }
}