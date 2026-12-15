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
        IEnumerable<string[]> Selected()
        {
            foreach (ListViewItem it in _lvDown.SelectedItems) yield return (string[])it.Tag;
        }
        async Task ForSelected(Func<string, string, Task> act)
        {
            foreach (var t in Selected().ToList())
            {
                try { await act(t[0], t[1]); } catch (Exception ex) { Toast(ex.Message); }
            }
        }
        async Task DelSelected(bool withFiles)
        {
            var sel = Selected().ToList();
            if (sel.Count == 0) { Toast("先选中任务"); return; }
            if (withFiles && MessageBox.Show(this, "删除 " + sel.Count + " 个任务及其文件？", "确认", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            var bt = sel.Where(t => t[0] == "bt").Select(t => t[1]).ToList();
            var ed = sel.Where(t => t[0] == "ed").Select(t => t[1]).ToList();
            try { if (bt.Count > 0) await _qbit.DeleteAsync(string.Join("|", bt), withFiles); } catch (Exception ex) { Toast(ex.Message); }
            foreach (var h in ed) { try { await Task.Run(() => _amule.Delete(h)); } catch (Exception ex) { Toast(ex.Message); } }
        }
        async Task ClearDone()
        {
            try
            {
                if (_qbit != null)
                {
                    var list = await _qbit.ListAsync();
                    var done = list.Where(x => D(x, "progress") >= 1).Select(x => S(x, "hash")).ToList();
                    if (done.Count > 0) await _qbit.DeleteAsync(string.Join("|", done), false);
                }
                if (_amule != null)
                {
                    var done = await Task.Run(() => _amule.Downloads().Where(x => S(x, "status") == "completed").Select(x => S(x, "hash")).ToList());
                    foreach (var h in done) await Task.Run(() => _amule.Delete(h));
                }
                Toast("已清空完成任务（文件保留）");
            }
            catch (Exception ex) { Toast(ex.Message); }
        }
        static string S(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? v.ToString() : ""; }
        static double D(Dictionary<string, object> d, string k) { double x; return double.TryParse(S(d, k), out x) ? x : 0; }
        internal static string FmtSize(double b)
        {
            if (b <= 0) return "-";
            string[] u = { "B", "KB", "MB", "GB", "TB" };
            int i = 0;
            while (b >= 1024 && i < u.Length - 1) { b /= 1024; i++; }
            return b.ToString(i == 0 ? "0" : "0.0") + u[i];
        }
        static string FmtEta(double sec)
        {
            if (sec <= 0 || sec > 3599999) return "-";
            var t = TimeSpan.FromSeconds(sec);
            return t.TotalHours >= 1 ? ((int)t.TotalHours) + "时" + t.Minutes + "分" : t.Minutes + "分" + t.Seconds + "秒";
        }

        async Task RefreshTasks()
        {
            if (!_ready || _refreshing) return;
            _refreshing = true;
            try
            {
                var activeBt = new List<string>();
                var activeEd = new List<string>();
                var seen = new HashSet<string>();
                long total = 0;
                if (_qbit != null && System.Threading.Interlocked.CompareExchange(ref _qbitBusy, 1, 0) == 0)
                {
                    try
                    {
                        var ql = await Task.Run(async () => { try { return await _qbit.ListAsync(); } finally { System.Threading.Interlocked.Exchange(ref _qbitBusy, 0); } });
                        foreach (var x in ql)
                        {
                            string id = "bt:" + S(x, "hash"); seen.Add(id);
                            double speed = D(x, "dlspeed"); total += (long)speed;
                            double seeds = D(x, "num_seeds"), allSeeds = D(x, "num_complete");
                            string stTxt = StateBt(S(x, "state"));
                            // 做种数为 0 时把"没有完整源"直接写在状态里，避免用户误以为程序没在干活
                            if ((stTxt == "等待 peers" || stTxt == "获取元数据") && seeds <= 0) stTxt = "无做种·等待";
                            Upsert(id, S(x, "name"), FmtSize(D(x, "size")), (D(x, "progress") * 100).ToString("0.0") + "%",
                                speed > 0 ? FmtSize(speed) + "/s" : "-", FmtEta(D(x, "eta")),
                                "种 " + seeds.ToString("0") + "/" + allSeeds.ToString("0"), stTxt, "bt", S(x, "hash"));
                            var stB = StateBt(S(x, "state"));
                            if (stB == "下载中" || stB == "强制下载") activeBt.Add(id);
                            // 卡在 0 做种时每 5 分钟补一次汇报，让新挂上的 tracker 有机会吐出 peers
                            if (stB == "等待 peers" && seeds <= 0 && S(x, "state") == "stalledDL" && _qbit != null)
                            {
                                DateTime last;
                                if (!_reannounced.TryGetValue(id, out last) || (DateTime.UtcNow - last).TotalSeconds > 300)
                                {
                                    _reannounced[id] = DateTime.UtcNow;
                                    string hh = S(x, "hash");
                                    Task.Run(async () => { try { await _qbit.ReannounceAsync(hh); } catch { } });
                                }
                            }
                        }
                        btOkSet(true);
                    }
                    catch { btOkSet(false); }
                }
                if (_amule != null && System.Threading.Interlocked.CompareExchange(ref _amuleBusy, 1, 0) == 0)
                {
                    try
                    {
                        var dl = await Task.Run(() => { try { return _amule.Downloads(); } finally { System.Threading.Interlocked.Exchange(ref _amuleBusy, 0); } });
                        foreach (var x in dl)
                        {
                            string id = "ed:" + S(x, "hash"); seen.Add(id);
                            double size = D(x, "size_bytes"), done = D(x, "completed_bytes"), speed = D(x, "speed_bytes_per_second");
                            total += (long)speed;
                            var src = x.ContainsKey("sources") ? x["sources"] as Dictionary<string, object> : null;
                            double pct = 0;
                            var pr = x.ContainsKey("progress") ? x["progress"] as Dictionary<string, object> : null;
                            if (pr != null) pct = D(pr, "percent");
                            Upsert(id, S(x, "name"), FmtSize(size), pct.ToString("0.0") + "%",
                                speed > 0 ? FmtSize(speed) + "/s" : "-", FmtEta(speed > 0 ? (size - done) / speed : 0),
                                src != null ? S(src, "transferring") : "0", StateEd(S(x, "status")), "ed", S(x, "hash"));
                            if (S(x, "status") == "downloading") activeEd.Add(id);
                        }
                        edOkSet(true);
                    }
                    catch { edOkSet(false); }
                }
                foreach (var key in _rows.Keys.Where(k => !seen.Contains(k)).ToList())
                {
                    _lvDown.Items.Remove(_rows[key]); _rows.Remove(key);
                    _addOrder.Remove(key); _autoPaused.Remove(key); _reannounced.Remove(key);
                }
                _stSpeed.Text = "总下载 " + (total > 0 ? FmtSize(total) : "0 KB") + "/s   ·   任务 " + _rows.Count + " 个";
                bool btOk = _btOk, edOk = _edOk;
                _stEngine.ForeColor = btOk && edOk ? Theme.Green : (btOk || edOk ? Theme.Amber : Theme.Red);
                _stEngine.Text = (btOk && edOk ? "● 双引擎就绪 · BT + ed2k" : btOk ? "● BT 就绪 · ed2k 未连接" : edOk ? "● ed2k 就绪 · BT 未连接" : "● 引擎未连接");
                _downInfo.Text = "保存目录: " + _saveDir + "   ·   默认不限速 · 下完即停";
                FitCols(_lvDown); // 任务增删引起滚动条出现/消失时客户区宽变化，Resize 不触发，这里补重排
                await EnforceLimitAsync(activeBt, activeEd);
            }
            finally { _refreshing = false; }
        }

        // 引擎健康防抖：单次查询失败/被单飞跳过不改变状态，连续 3 次失败才判掉线
        void btOkSet(bool ok) { if (ok) { _btOk = true; _btFail = 0; } else if (++_btFail >= 3) _btOk = false; }
        void edOkSet(bool ok) { if (ok) { _edOk = true; _edFail = 0; } else if (++_edFail >= 3) _edOk = false; }

        static string StateBt(string s)
        {
            switch (s)
            {
                case "downloading": return "下载中";
                case "stalledDL": return "等待 peers";
                case "metaDL": return "获取元数据";
                case "forcedDL": return "强制下载";
                case "pausedDL": case "stoppedDL": return "已暂停";
                case "uploading": case "stalledUP": case "pausedUP": case "stoppedUP": case "forcedUP": return "已完成";
                case "checkingDL": case "checkingUP": case "checkingResumeData": return "校验中";
                case "queuedDL": case "queuedUP": return "排队";
                case "error": case "missingFiles": return "错误";
                default: return s;
            }
        }
        static string StateEd(string s)
        {
            switch (s)
            {
                case "downloading": return "下载中";
                case "paused": return "已暂停";
                case "completed": return "已完成";
                case "waiting": return "排队";
                case "hashing": return "校验中";
                case "error": return "错误";
                default: return s;
            }
        }

        // 并发下载个数：两引擎合计同时下载的任务数不超过 _maxDl；超出按添加顺序暂停最新的，空位按添加顺序恢复自动暂停的
        async Task EnforceLimitAsync(List<string> activeBt, List<string> activeEd)
        {
            if (_closing || !_ready) return;
            var active = activeBt.Concat(activeEd).ToList();
            active.Sort((a, b) => _addOrder.IndexOf(a).CompareTo(_addOrder.IndexOf(b)));
            int n = _maxDl;
            var toPause = active.Count > n ? active.Skip(n).Where(id => !_autoPaused.Contains(id)).ToList() : new List<string>();
            var toResume = active.Count < n ? _addOrder.Where(id => _autoPaused.Contains(id)).Take(n - active.Count).ToList() : new List<string>();
            foreach (var id in toPause) _autoPaused.Add(id);
            foreach (var id in toResume) _autoPaused.Remove(id);
            foreach (var id in _autoPaused.Where(id => !_rows.ContainsKey(id)).ToList()) _autoPaused.Remove(id);
            if (toPause.Count == 0 && toResume.Count == 0) return;
            await Task.Run(() =>
            {
                foreach (var id in toPause)
                {
                    try { if (id.StartsWith("bt:")) { var t = _qbit?.PauseAsync(id.Substring(3)); if (t != null) t.Wait(3000); } else _amule?.Pause(id.Substring(3)); } catch { }
                }
                foreach (var id in toResume)
                {
                    try { if (id.StartsWith("bt:")) { var t = _qbit?.ResumeAsync(id.Substring(3)); if (t != null) t.Wait(3000); } else _amule?.Resume(id.Substring(3)); } catch { }
                }
            });
        }

        void Upsert(string key, string name, string size, string pct, string speed, string eta, string conn, string state, string eng, string hash)
        {
            ListViewItem it;
            if (!_rows.TryGetValue(key, out it))
            {
                it = new ListViewItem(name) { Tag = new[] { eng, hash } };
                for (int i = 0; i < 6; i++) it.SubItems.Add("");
                _rows[key] = it;
                _lvDown.Items.Add(it);
                _addOrder.Add(key);
            }
            bool changed = false;
            string[] vals = { name, size, pct, speed, eta, conn, (eng == "ed" ? "[ed2k] " : "") + state };
            for (int i = 0; i < 7; i++)
                if (it.SubItems[i].Text != vals[i]) { it.SubItems[i].Text = vals[i]; changed = true; }
            if (changed && _lvDown.Visible) _lvDown.Invalidate(it.Bounds);
        }
    }
}