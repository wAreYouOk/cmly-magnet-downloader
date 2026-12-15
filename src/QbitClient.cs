using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace MagnetDownloader
{
    /// <summary>
    /// v2.0 引擎客户端：qBittorrent 5.3.1（libtorrent 2.0）无头运行 + WebUI API。
    /// 能力：DHT/PEX/LSD/uTP/UPnP/NAT-PMP/顺序下载/首尾优先/文件级选择/限速/强制汇报。
    /// 引擎以独立 profile 启动，窗口由本程序隐藏，用户只看到自研 GUI。
    /// </summary>
    public class QbitClient : IDisposable
    {
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        private const int SW_HIDE = 0;

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);

        // 引擎任何窗口（含迟到的对话框）一律隐藏，保证用户只看到自研 GUI
        public void HideWindows()
        {
            if (proc == null) return;
            uint target = (uint)proc.Id;
            EnumWindows((h, l) =>
            {
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid == target && IsWindowVisible(h)) ShowWindow(h, SW_HIDE);
                return true;
            }, IntPtr.Zero);
        }

        private Process proc;
        private readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 };
        private string baseUrl;
        private string engineDir;
        private string profileDir;

        public string DownloadDir { get; private set; }
        public bool IsRunning => proc != null && !proc.HasExited;
        public int Port { get; private set; }

        // 内置兜底 tracker 列表（2025 年快照，实测仅 2~4 条仍返回 peers，仅作离线兜底）
        private static readonly string[] BuiltinTrackers =
        {
            "udp://open.stealth.si:80/announce",
            "udp://retracker.hotplug.ru:2710/announce",
            "udp://tracker.torrent.eu.org:451/announce",
            "udp://tracker.qu.ax:6969/announce",
            "udp://evan.im:6969/announce",
            "udp://martin-gebhardt.eu:25/announce",
            "udp://seedpeer.net:6969/announce",
            "udp://torrent.tracker.durukanbal.com:6969/announce",
            "http://wegkxfcivgx.ydns.eu:80/announce",
            "http://tracker.23794.top:6969/announce",
            "http://tracker.renfei.net:8080/announce",
            "https://t.213891.xyz:443/announce",
            "udp://ns575949.ip-51-222-82.net:6969/announce",
            "udp://tracker.corpscorp.online:80/announce",
            "https://tracker.7471.top:443/announce",
            "udp://tracker.wildkat.net:6969/announce",
            "udp://tracker.nyaa.vc:6969/announce",
            "udp://mail.segso.net:6969/announce",
            "udp://tracker.peerfect.org:6969/announce",
            "udp://tracker.opentrackr.com:6969/announce",
            "udp://tracker.ilibr.org:6969/announce",
            "https://1.tracker.eu.org:443/announce",
            "udp://tracker.torrents.observer:80/announce",
            "udp://tracker.willy.pro:6969/announce",
            "udp://tracker.transfur.org:6969/announce",
            "udp://discover.curiousfacts.blog:6969/announce",
            "udp://tracker.evergarden.uk:1914/announce",
            "udp://tracker.dler.com:6969/announce",
            "http://bt1.archive.org:6969/announce",
            "udp://tracker.ducks.party:1984/announce",
            "udp://announce.augrains.com:6969/announce",
            "udp://stairs.lat:6969/announce",
            "https://tracker.vectahosting.eu:443/announce",
            "udp://t1.itrus.su:1212/announce",
            "udp://t.overflow.biz:6969/announce",
            "https://004430.xyz:443/announce",
            "udp://tracker.cn.nyaa.net:6969/announce",
            "udp://t2.itrus.su:1212/announce",
            "http://tracker.ipv6tracker.ru:80/announce",
            "http://tracker.mywaifu.best:6969/announce",
            "udp://open.demonii.com:1337/announce",
            "http://tracker.dhitechnical.com:6969/announce",
            "udp://open.ftorrent.com:443/announce",
            "udp://tracker.nyaa.net:6969/announce",
            "https://tracker.yume-hatsuyuki.moe:443/announce",
            "https://tracker.qingwapt.org:443/announce",
            "udp://su-data.com:6969/announce",
            "https://tracker.pmman.tech:443/announce",
            "http://bt2.archive.org:6969/announce",
            "udp://tracker-udp.gbitt.info:80/announce",
            "udp://tracker.okade.pro:1337/announce",
            "https://tracker.nekomi.cn:443/announce",
            "https://tracker.foreverpirates.co:443/announce",
            "udp://kolankoalastree.newtrackon.co.nz:1337/announce",
            "https://tracker.augrains.com:443/announce",
            "http://echostar.ddnsfree.com:8080/announce",
            "udp://tracker.bunk.im:6969/announce",
            "udp://tracker.ixuexi.click:6969/announce",
            "udp://tr4ck3r.duckdns.org:6969/announce",
            "udp://bittorrent-tracker.e-n-c-r-y-p-t.net:1337/announce",
            "http://tracker.beeimg.com:6969/announce",
            "http://tracker.internetwarriors.net:1337/announce",
            "udp://v2.iperson.xyz:6969/announce",
            "udp://tracker.opentrackr.org:1337/announce",
            "udp://tracker.alt.cx:6969/announce"
        };

        // v3.16 速度修复：内置 68 条 tracker 实测 63 条从不返回 peers，
        // 改为启动时从公开活跃列表拉取（12 小时缓存），并保留内置列表兜底。
        static readonly string[] TrackerSources =
        {
            "https://trackerslist.com/best.txt",
            "https://trackerslist.com/all.txt",
            "https://cdn.jsdelivr.net/gh/ngosang/trackerslist@master/trackers_best.txt",
            "https://raw.githubusercontent.com/ngosang/trackerslist/master/trackers_best.txt"
        };

        /// <summary>运行期生效的 tracker 列表（在线列表 + 内置兜底，去重）</summary>
        public static readonly List<string> Trackers = new List<string>();

        static string TrackerCacheFile
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MagnetDL", "trackers.txt"); }
        }

        /// <summary>读取缓存或在线拉取活跃 tracker；失败时退回内置列表，绝不抛异常。</summary>
        public static async Task<List<string>> LoadTrackersAsync()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            Action<string> add = u =>
            {
                if (string.IsNullOrWhiteSpace(u)) return;
                u = u.Trim();
                if (!(u.StartsWith("udp://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase))) return;
                if (seen.Add(u)) list.Add(u);
            };

            bool needFetch = true;
            try
            {
                if (File.Exists(TrackerCacheFile))
                {
                    var lines = File.ReadAllLines(TrackerCacheFile);
                    long ts = 0;
                    if (lines.Length > 1 && long.TryParse(lines[0].TrimStart('#'), out ts)
                        && (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - ts) < 12 * 3600)
                    {
                        for (int i = 1; i < lines.Length; i++) add(lines[i]);
                        if (list.Count >= 10) needFetch = false;
                    }
                }
            }
            catch { }

            if (needFetch)
            {
                // 四个源并发拉取，总预算 6 秒；拿不到就退回内置列表，绝不阻塞启动
                using (var wc = new HttpClient { Timeout = TimeSpan.FromSeconds(6) })
                {
                    wc.DefaultRequestHeaders.UserAgent.ParseAdd("CmlyDownload/0.1");
                    var tasks = new List<Task<string>>();
                    foreach (var src in TrackerSources)
                        tasks.Add(Task.Run(async () => { try { return await wc.GetStringAsync(src); } catch { return null; } }));
                    try { await Task.WhenAll(tasks); } catch { }
                    var best = new List<string>();
                    var bestSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var tk in tasks)
                    {
                        if (tk.Status != TaskStatus.RanToCompletion || string.IsNullOrEmpty(tk.Result)) continue;
                        foreach (var raw in tk.Result.Split('\n'))
                        {
                            string u = raw.Trim();
                            if (u.Length == 0 || u[0] == '#') continue;
                            if (u.StartsWith("udp://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                                if (bestSeen.Add(u) && best.Count < 120) best.Add(u);
                        }
                    }
                    if (best.Count >= 10)
                    {
                        foreach (var u in best) add(u);
                        try
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(TrackerCacheFile));
                            var sb = new StringBuilder();
                            sb.Append('#').Append(DateTimeOffset.UtcNow.ToUnixTimeSeconds()).Append('\n');
                            foreach (var u in list) sb.Append(u).Append('\n');
                            File.WriteAllText(TrackerCacheFile, sb.ToString(), new UTF8Encoding(false));
                        }
                        catch { }
                    }
                }
            }

            foreach (var u in BuiltinTrackers) add(u);   // 兜底：在线失败也保证有列表

            lock (Trackers) { Trackers.Clear(); Trackers.AddRange(list); }
            return list;
        }

        public static string TrackerListText
        {
            get { lock (Trackers) return string.Join("\n", Trackers); }
        }

        private static int GetFreePort()
        {
            var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        public async Task StartAsync(string exeDir, string downloadDir)
        {
            engineDir = Path.Combine(exeDir, "engine");
            string exe = Path.Combine(engineDir, "qbittorrent.exe");
            if (!File.Exists(exe))
                throw new FileNotFoundException("缺少下载引擎 engine\\qbittorrent.exe，请保持安装包完整解压。");
            Directory.CreateDirectory(downloadDir);
            DownloadDir = downloadDir;
            profileDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MagnetDL", "qbit_profile");
            Directory.CreateDirectory(profileDir);
            Port = GetFreePort();
            baseUrl = $"http://127.0.0.1:{Port}";

            WriteConf(downloadDir);

            // tracker 列表与引擎启动并行准备，正常情况不增加启动时间
            var trackerTask = LoadTrackersAsync();

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = $"--profile=\"{profileDir}\" --webui-port={Port}",
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = engineDir
            };
            proc = Process.Start(psi);

            // 隐藏引擎自身窗口（自研 GUI 是唯一界面）
            for (int i = 0; i < 40; i++)
            {
                await Task.Delay(250);
                try
                {
                    proc.Refresh();
                    if (proc.MainWindowHandle != IntPtr.Zero) { ShowWindow(proc.MainWindowHandle, SW_HIDE); break; }
                }
                catch { }
            }

            // 等 WebUI 就绪
            bool ready = false;
            for (int i = 0; i < 120; i++)
            {
                try { await GetRawAsync("/api/v2/app/version"); ready = true; break; }
                catch { await Task.Delay(500); }
            }
            if (!ready) throw new Exception("引擎 WebUI 启动超时");

            // 不限速 + 连接数拉满 + 自动附加 tracker（ini 不便表达的多行值走 API）
            var trackerList = await trackerTask;
            var prefs = new Dictionary<string, object>
            {
                ["dl_limit"] = 0,
                ["up_limit"] = 0,
                ["max_connec"] = 1000,
                ["max_connec_per_torrent"] = 200,
                ["max_uploads"] = -1,
                ["max_uploads_per_torrent"] = -1,
                ["max_active_downloads"] = 100,
                ["max_active_uploads"] = 100,
                ["max_active_torrents"] = 200,
                ["dont_count_slow_torrents"] = true,
                ["add_trackers_enabled"] = true,
                ["add_trackers"] = string.Join("\n", trackerList),
                // 显式走 API 落实监听端口与打洞，不再依赖 4.x 旧 ini 键名
                ["listen_port"] = 6881,
                ["random_port"] = false,
                ["upnp"] = true,
                ["natpmp"] = true,
                ["dht"] = true,
                ["pex"] = true,
                ["lsd"] = true,
                ["anonymous_mode"] = false,
                ["max_ratio_enabled"] = false,
                ["max_ratio"] = -1,
                ["queueing_enabled"] = false
            };
            await PostFormAsync("/api/v2/app/setPreferences", new Dictionary<string, string> { ["json"] = json.Serialize(prefs) });
        }

        // qBittorrent 凭据格式：@ByteArray(base64(salt16):base64(PBKDF2-HMAC-SHA512,100000,64))
        private static string Pbkdf2Ini(string password)
        {
            var salt = new byte[16];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(salt);
            using (var k = new System.Security.Cryptography.Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(password), salt, 100000, System.Security.Cryptography.HashAlgorithmName.SHA512))
            {
                var key = k.GetBytes(64);
                return "@ByteArray(" + Convert.ToBase64String(salt) + ":" + Convert.ToBase64String(key) + ")";
            }
        }

        private void WriteConf(string downloadDir)
        {
            var sb = new StringBuilder();
            sb.AppendLine("[Preferences]");
            sb.AppendLine("General\\Locale=zh_CN");
            sb.AppendLine("Downloads\\SavePath=" + downloadDir.Replace('\\', '/'));
            sb.AppendLine("Downloads\\TempPathEnabled=false");
            sb.AppendLine("Downloads\\PreAllocation=false");
            sb.AppendLine("Connection\\PortRangeMin=6881");
            sb.AppendLine("Connection\\UPnP=true");
            sb.AppendLine("Connection\\NATPMP=true");
            sb.AppendLine("Connection\\RandomPort=false");
            sb.AppendLine("Bittorrent\\DHT=true");
            sb.AppendLine("Bittorrent\\PeX=true");
            sb.AppendLine("Bittorrent\\LSD=true");
            sb.AppendLine("Bittorrent\\MaxRatio=0");
            sb.AppendLine("Bittorrent\\MaxRatioAction=0");
            sb.AppendLine("Queueing\\IgnoreSlowTorrents=true");
            sb.AppendLine("WebUI\\Enabled=true");
            sb.AppendLine("WebUI\\Address=127.0.0.1");
            sb.AppendLine("WebUI\\Port=" + Port);
            sb.AppendLine("WebUI\\LocalHostAuth=false");
            sb.AppendLine("WebUI\\Username=admin");
            sb.AppendLine("WebUI\\Password_PBKDF2=" + Pbkdf2Ini("cmly-webui-local"));
            sb.AppendLine("GUI\\StartMinimized=true");
            sb.AppendLine("General\\SystrayEnabled=false");
            sb.AppendLine("General\\MinimizeToTray=false");
            sb.AppendLine("General\\CloseToTray=false");
            sb.AppendLine("[LegalNotice]");
            sb.AppendLine("Accepted=true");
            // qBittorrent 5.x 的真实配置位于 <profile>\qBittorrent\config\qBittorrent.ini
            string iniDir = Path.Combine(profileDir, "qBittorrent", "config");
            Directory.CreateDirectory(iniDir);
            File.WriteAllText(Path.Combine(iniDir, "qBittorrent.ini"), sb.ToString(), new UTF8Encoding(false));
        }

        private async Task<string> GetRawAsync(string path)
        {
            using (var resp = await http.GetAsync(baseUrl + path))
            {
                string text = await resp.Content.ReadAsStringAsync();
                if (!resp.IsSuccessStatusCode) throw new Exception($"HTTP {(int)resp.StatusCode}: {text}");
                return text;
            }
        }

        private async Task<string> PostFormAsync(string path, Dictionary<string, string> form)
        {
            using (var content = new FormUrlEncodedContent(form))
            using (var resp = await http.PostAsync(baseUrl + path, content))
            {
                string text = await resp.Content.ReadAsStringAsync();
                if (!resp.IsSuccessStatusCode) throw new Exception($"HTTP {(int)resp.StatusCode}: {text}");
                return text;
            }
        }

        public async Task<string> VersionAsync() => await GetRawAsync("/api/v2/app/version");

        public async Task<List<Dictionary<string, object>>> ListAsync()
        {
            string text = await GetRawAsync("/api/v2/torrents/info");
            return json.Deserialize<List<Dictionary<string, object>>>(text) ?? new List<Dictionary<string, object>>();
        }

        public async Task<Dictionary<string, object>> TransferAsync()
            => json.Deserialize<Dictionary<string, object>>(await GetRawAsync("/api/v2/transfer/info"));

        public async Task<Dictionary<string, object>> PreferencesAsync()
            => json.Deserialize<Dictionary<string, object>>(await GetRawAsync("/api/v2/app/preferences"));

        public static string HashOfMagnet(string magnet)
        {
            var m = System.Text.RegularExpressions.Regex.Match(magnet, @"btih:([A-Za-z0-9]{40})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
        }

        public async Task AddMagnetAsync(string magnet, string savePath, bool sequential, bool firstLast)
        {
            var form = new Dictionary<string, string>
            {
                ["urls"] = magnet,
                ["savepath"] = savePath,
                ["autoTMM"] = "false",
                ["paused"] = "false",
                ["sequentialDownload"] = sequential ? "true" : "false",
                ["firstLastPiecePrio"] = firstLast ? "true" : "false"
            };
            await PostFormAsync("/api/v2/torrents/add", form);

            // 搜索源给的磁链被重建过（只有 btih+dn，丢了源站 tr），新任务补挂在线 tracker 并立刻汇报一次
            var list = new List<string>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(magnet ?? "", @"btih:([A-Fa-f0-9]{40})"))
                list.Add(m.Groups[1].Value.ToLowerInvariant());
            if (list.Count > 0)
            {
                string tr = TrackerListText;
                foreach (var h in list)
                {
                    try { await AddTrackersAsync(h, tr); } catch { }
                }
                _ = Task.Run(async () =>
                {
                    await Task.Delay(9000);
                    foreach (var h in list) { try { await ReannounceAsync(h); } catch { } }
                });
            }
        }

        public async Task AddTorrentFileAsync(string filePath, string savePath, bool sequential, bool firstLast)
        {
            using (var mp = new MultipartFormDataContent())
            {
                mp.Add(new StringContent(savePath), "savepath");
                mp.Add(new StringContent("false"), "autoTMM");
                mp.Add(new StringContent("false"), "paused");
                mp.Add(new StringContent(sequential ? "true" : "false"), "sequentialDownload");
                mp.Add(new StringContent(firstLast ? "true" : "false"), "firstLastPiecePrio");
                var fc = new ByteArrayContent(File.ReadAllBytes(filePath));
                fc.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/x-bittorrent");
                mp.Add(fc, "torrents", Path.GetFileName(filePath));
                using (var resp = await http.PostAsync(baseUrl + "/api/v2/torrents/add", mp))
                {
                    string text = await resp.Content.ReadAsStringAsync();
                    if (!resp.IsSuccessStatusCode) throw new Exception($"HTTP {(int)resp.StatusCode}: {text}");
                }
            }
        }

        private async Task PauseResumeAsync(string hashes, bool stop)
        {
            string primary = stop ? "/api/v2/torrents/stop" : "/api/v2/torrents/start";
            string legacy = stop ? "/api/v2/torrents/pause" : "/api/v2/torrents/resume";
            try { await PostFormAsync(primary, new Dictionary<string, string> { ["hashes"] = hashes }); }
            catch { await PostFormAsync(legacy, new Dictionary<string, string> { ["hashes"] = hashes }); }
        }

        public Task PauseAsync(string hashes) => PauseResumeAsync(hashes, true);
        public Task ResumeAsync(string hashes) => PauseResumeAsync(hashes, false);

        public Task DeleteAsync(string hashes, bool deleteFiles)
            => PostFormAsync("/api/v2/torrents/delete", new Dictionary<string, string> { ["hashes"] = hashes, ["deleteFiles"] = deleteFiles ? "true" : "false" });

        public async Task<List<Dictionary<string, object>>> FilesAsync(string hash)
            => json.Deserialize<List<Dictionary<string, object>>>(await GetRawAsync("/api/v2/torrents/files?hash=" + hash));

        public Task SetFilePrioAsync(string hash, string ids, int prio)
            => PostFormAsync("/api/v2/torrents/filePrio", new Dictionary<string, string> { ["hash"] = hash, ["id"] = ids, ["priority"] = prio.ToString() });

        public Task ToggleSequentialAsync(string hashes)
            => PostFormAsync("/api/v2/torrents/toggleSequentialDownload", new Dictionary<string, string> { ["hashes"] = hashes });

        public Task ToggleFirstLastAsync(string hashes)
            => PostFormAsync("/api/v2/torrents/toggleFirstLastPiecePrio", new Dictionary<string, string> { ["hashes"] = hashes });

        public Task ReannounceAsync(string hashes)
            => PostFormAsync("/api/v2/torrents/reannounce", new Dictionary<string, string> { ["hashes"] = hashes });

        public async Task SetGlobalLimitsAsync(long dlBytes, long upBytes)
        {
            await PostFormAsync("/api/v2/transfer/setDownloadLimit", new Dictionary<string, string> { ["limit"] = dlBytes.ToString() });
            await PostFormAsync("/api/v2/transfer/setUploadLimit", new Dictionary<string, string> { ["limit"] = upBytes.ToString() });
        }

        public async Task SetTorrentLimitsAsync(string hashes, long dlBytes, long upBytes)
        {
            await PostFormAsync("/api/v2/torrents/setDownloadLimit", new Dictionary<string, string> { ["hashes"] = hashes, ["limit"] = dlBytes.ToString() });
            await PostFormAsync("/api/v2/torrents/setUploadLimit", new Dictionary<string, string> { ["hashes"] = hashes, ["limit"] = upBytes.ToString() });
        }

        public Task SetSavePathAsync(string dir)
        {
            DownloadDir = dir;
            return PostFormAsync("/api/v2/app/setPreferences", new Dictionary<string, string>
            {
                ["json"] = json.Serialize(new Dictionary<string, object> { ["save_path"] = dir })
            });
        }

        public Task AddTrackersAsync(string hash, string urls)
            => PostFormAsync("/api/v2/torrents/addTrackers", new Dictionary<string, string> { ["hash"] = hash, ["urls"] = urls });

        public async Task ShutdownAsync()
        {
            try { await PostFormAsync("/api/v2/app/shutdown", new Dictionary<string, string>()); } catch { }
        }

        public void Dispose()
        {
            try
            {
                if (IsRunning)
                {
                    var t = ShutdownAsync();
                    t.Wait(4000);
                }
            }
            catch { }
            try { if (proc != null && !proc.HasExited) { proc.Kill(); proc.WaitForExit(3000); } } catch { }
            try { http.Dispose(); } catch { }
        }
    }
}