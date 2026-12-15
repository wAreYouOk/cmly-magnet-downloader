using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace MagnetDownloader
{
    // aMule 3.2.0 引擎：amuled（无头守护）+ amuleapi（本地 REST）双进程。
    // 配置目录必须 ASCII 路径（amuleapi 在中文路径下写配置会失败）。
    // amule.conf 由守护进程按系统 ANSI(中文系统=GBK) 读写，故写配置用 936 编码。
    public class AmuleClient : IDisposable
    {
        const string EcPass = "doubao-amule-ec";
        const string ApiPass = "doubao-api-pass";
        const int ApiPort = 4713;

        readonly string _binDir, _cfgDir;
        string _incoming, _temp;
        Process _daemon, _api;
        HttpClient _http;
        CookieContainer _jar;
        readonly JavaScriptSerializer _js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        bool _loggedIn;

        public bool Running { get { return _daemon != null && !_daemon.HasExited && _api != null && !_api.HasExited; } }
        public string ConfigDir { get { return _cfgDir; } }

        public AmuleClient(string binDir, string cfgDir, string incomingDir)
        {
            _binDir = binDir;
            _cfgDir = cfgDir;
            _incoming = incomingDir;
            _temp = Path.Combine(incomingDir, ".ed2k_parts");
            Directory.CreateDirectory(_cfgDir);
            Directory.CreateDirectory(_incoming);
            Directory.CreateDirectory(_temp);
            WriteConfs();
            SeedFiles();
            RefreshLists();
            EnsureApiConf();
            EnsureAdminPass();
            StartProcesses();
            NewHttp();
        }

        static string Md5(string s)
        {
            using (var m = MD5.Create())
            {
                var b = m.ComputeHash(Encoding.UTF8.GetBytes(s));
                var sb = new StringBuilder();
                foreach (var x in b) sb.Append(x.ToString("x2"));
                return sb.ToString();
            }
        }

        void WriteConfs()
        {
            string amuleConf = Path.Combine(_cfgDir, "amule.conf");
            var gbk = Encoding.GetEncoding(936);
            if (!File.Exists(amuleConf))
            {
                // 先让 amuled 生成完整默认配置（保留全部原生键），再补丁关键项
                var psi = new ProcessStartInfo
                {
                    FileName = Path.Combine(_binDir, "amuled.exe"),
                    Arguments = "-c \"" + _cfgDir + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = _binDir
                };
                var p = Process.Start(psi);
                for (int i = 0; i < 40 && !File.Exists(amuleConf); i++) Thread.Sleep(400);
                Thread.Sleep(1500);
                try { if (!p.HasExited) { p.Kill(); p.WaitForExit(4000); } } catch { }
            }
            var want = new Dictionary<string, Dictionary<string, string>>
            {
                ["eMule"] = new Dictionary<string, string>
                {
                    ["TempDir"] = _temp,
                    ["IncomingDir"] = _incoming,
                    ["MaxDownload"] = "0",
                    ["MaxUpload"] = "0",
                    ["Autoconnect"] = "1",
                    ["ConnectToKad"] = "1",
                    ["ConnectToED2K"] = "1",
                    ["MaxSourcesPerFile"] = "500",
                    ["UPnPEnabled"] = "1"
                },
                ["ExternalConnect"] = new Dictionary<string, string>
                {
                    ["AcceptExternalConnections"] = "1",
                    ["ECAddress"] = "127.0.0.1",
                    ["ECPort"] = "4712",
                    ["ECPassword"] = Md5(EcPass)
                }
            };
            var lines = File.Exists(amuleConf) ? new List<string>(File.ReadAllLines(amuleConf, gbk)) : new List<string>();
            foreach (var sec in want)
            {
                int start = -1, end = lines.Count;
                for (int i = 0; i < lines.Count; i++)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("["))
                    {
                        if (start >= 0) { end = i; break; }
                        if (t == "[" + sec.Key + "]") start = i;
                    }
                }
                if (start < 0) { start = lines.Count; lines.Add("[" + sec.Key + "]"); end = lines.Count; }
                foreach (var kv in sec.Value)
                {
                    // aMule conf 以反斜杠为转义符，路径必须双写
                    string val = kv.Value.Replace(@"\", @"\\");
                    int at = -1;
                    for (int i = start + 1; i < end; i++)
                        if (lines[i].Trim().StartsWith(kv.Key + "=")) { at = i; break; }
                    if (at >= 0) lines[at] = kv.Key + "=" + val;
                    else { lines.Insert(end, kv.Key + "=" + val); end++; }
                }
            }
            File.WriteAllLines(amuleConf, lines, gbk);
        }

        void RefreshLists()
        {
            // 服务器列表/Kad 节点会过期：启动时尝试在线刷新，失败保留本地旧表（不阻塞启动超过 ~10s）
            foreach (var f in new[] { "server.met", "nodes.dat" })
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create("http://upd.emule-security.org/" + f);
                    req.Timeout = 5000;
                    using (var resp = req.GetResponse())
                    using (var src = resp.GetResponseStream())
                    using (var ms = new MemoryStream())
                    {
                        src.CopyTo(ms);
                        var data = ms.ToArray();
                        if (data.Length > 1000) File.WriteAllBytes(Path.Combine(_cfgDir, f), data);
                    }
                }
                catch { }
            }
        }

        void EnsureApiConf()
        {
            string apiConf = Path.Combine(_cfgDir, "amuleapi.conf");
            if (!File.Exists(apiConf))
            {
                var psi = new ProcessStartInfo
                {
                    FileName = Path.Combine(_binDir, "amuleapi.exe"),
                    Arguments = "--config-dir \"" + _cfgDir + "\" --set-ec-pass-stdin",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    WorkingDirectory = _binDir
                };
                using (var p = Process.Start(psi))
                {
                    p.StandardInput.WriteLine(EcPass);
                    p.StandardInput.Close();
                    p.WaitForExit(8000);
                }
            }
            // stdin 哈希可能带换行差异：统一覆盖为与 amule.conf 相同的 MD5
            if (File.Exists(apiConf))
            {
                string txt = File.ReadAllText(apiConf);
                txt = System.Text.RegularExpressions.Regex.Replace(txt, @"PasswordMD5=[^\r\n]*", "PasswordMD5=" + Md5(EcPass));
                File.WriteAllText(apiConf, txt, Encoding.UTF8);
            }
        }

        void SeedFiles()
        {
            // 引擎包自带服务器列表与 Kad 节点，首启拷入配置目录
            string root = Path.GetDirectoryName(_binDir);
            foreach (var f in new[] { "server.met", "nodes.dat" })
            {
                string dst = Path.Combine(_cfgDir, f);
                string src = Path.Combine(root, f);
                if (!File.Exists(dst) && File.Exists(src)) File.Copy(src, dst);
            }
        }

        void EnsureAdminPass()
        {
            string pf = Path.Combine(_cfgDir, "amuleapi-passwords");
            if (File.Exists(pf) && System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(pf), @"admin=\S")) return;
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(_binDir, "amuleapi.exe"),
                Arguments = "--config-dir \"" + _cfgDir + "\" --set-admin-pass-stdin",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                WorkingDirectory = _binDir
            };
            using (var p = Process.Start(psi))
            {
                // 该命令读两行：密码 + 确认（管道下同样如此）
                p.StandardInput.WriteLine(ApiPass);
                p.StandardInput.WriteLine(ApiPass);
                p.StandardInput.Close();
                p.WaitForExit(8000);
            }
        }

        Process Launch(string exe, string args)
        {
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(_binDir, exe),
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = _binDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            var p = Process.Start(psi);
            p.OutputDataReceived += (s, e) => { };
            p.ErrorDataReceived += (s, e) => { };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            return p;
        }

        void StartProcesses()
        {
            _daemon = Launch("amuled.exe", "-c \"" + _cfgDir + "\"");
            // 等 EC 端口就绪
            for (int i = 0; i < 30; i++)
            {
                Thread.Sleep(400);
                try
                {
                    using (var c = new System.Net.Sockets.TcpClient())
                    {
                        var ar = c.BeginConnect("127.0.0.1", 4712, null, null);
                        if (ar.AsyncWaitHandle.WaitOne(300) && c.Connected) { c.EndConnect(ar); break; }
                    }
                }
                catch { }
            }
            _api = Launch("amuleapi.exe", "--config-dir \"" + _cfgDir + "\" --bind 127.0.0.1 --http-port " + ApiPort);
            Thread.Sleep(1200);
        }

        void NewHttp()
        {
            _jar = new CookieContainer();
            var handler = new HttpClientHandler { CookieContainer = _jar, UseCookies = true };
            _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
            _http.BaseAddress = new Uri("http://127.0.0.1:" + ApiPort + "/");
            _loggedIn = false;
        }

        void Login()
        {
            var body = _js.Serialize(new { username = "admin", password = ApiPass });
            using (var resp = _http.PostAsync("api/v1/auth/login", new StringContent(body, Encoding.UTF8, "application/json")).ConfigureAwait(false).GetAwaiter().GetResult())
            {
                resp.EnsureSuccessStatusCode();
            }
            _loggedIn = true;
        }

        string Req(HttpMethod m, string path, object body)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (!_loggedIn) Login();
                using (var req = new HttpRequestMessage(m, path))
                {
                    if (body != null)
                        req.Content = new StringContent(_js.Serialize(body), Encoding.UTF8, "application/json");
                    using (var resp = _http.SendAsync(req).ConfigureAwait(false).GetAwaiter().GetResult())
                    {
                        if (resp.StatusCode == HttpStatusCode.Unauthorized && attempt == 0) { _loggedIn = false; continue; }
                        string txt = resp.Content.ReadAsStringAsync().ConfigureAwait(false).GetAwaiter().GetResult();
                        if (!resp.IsSuccessStatusCode)
                            throw new Exception("aMule API " + (int)resp.StatusCode + ": " + txt);
                        return txt;
                    }
                }
            }
            throw new Exception("aMule 登录失败");
        }

        public string AddLinks(IEnumerable<string> links)
        {
            var list = new List<string>(links);
            return Req(HttpMethod.Post, "api/v1/downloads", new { links = list });
        }

        public List<Dictionary<string, object>> Downloads()
        {
            string txt = Req(HttpMethod.Get, "api/v1/downloads?limit=500", null);
            var root = _js.Deserialize<Dictionary<string, object>>(txt);
            var arr = root.ContainsKey("downloads") ? root["downloads"] as System.Collections.ArrayList : null;
            var outp = new List<Dictionary<string, object>>();
            if (arr != null) foreach (var o in arr) outp.Add(o as Dictionary<string, object>);
            return outp;
        }

        public void Pause(string hash) { Req(new HttpMethod("PATCH"), "api/v1/downloads/" + hash, new { action = "pause" }); }
        public void Resume(string hash) { Req(new HttpMethod("PATCH"), "api/v1/downloads/" + hash, new { action = "resume" }); }
        public void Delete(string hash) { Req(HttpMethod.Delete, "api/v1/downloads/" + hash, null); }

        public int Search(string query)
        {
            string txt = Req(HttpMethod.Post, "api/v1/search", new { query = query });
            var d = _js.Deserialize<Dictionary<string, object>>(txt);
            return Convert.ToInt32(d["search_id"]);
        }

        public List<Dictionary<string, object>> SearchResults(int id)
        {
            string txt = Req(HttpMethod.Get, "api/v1/search/" + id + "/results", null);
            var root = _js.Deserialize<Dictionary<string, object>>(txt);
            var arr = root.ContainsKey("results") ? root["results"] as System.Collections.ArrayList : null;
            var outp = new List<Dictionary<string, object>>();
            if (arr != null) foreach (var o in arr) outp.Add(o as Dictionary<string, object>);
            return outp;
        }

        public string StatusText()
        {
            try
            {
                string txt = Req(HttpMethod.Get, "api/v1/status", null);
                var d = _js.Deserialize<Dictionary<string, object>>(txt);
                var ed = d.ContainsKey("ed2k") ? d["ed2k"] as Dictionary<string, object> : null;
                var kad = d.ContainsKey("kad") ? d["kad"] as Dictionary<string, object> : null;
                string es = ed != null && ed.ContainsKey("state") ? ed["state"].ToString() : "?";
                string ks = kad != null && kad.ContainsKey("state") ? kad["state"].ToString() : "?";
                string srv = ed != null && ed.ContainsKey("server_name") ? ed["server_name"].ToString() : "";
                return "ed2k服务器=" + es + (srv == "" ? "" : "(" + srv + ")") + "  Kad=" + ks;
            }
            catch (Exception ex) { return "ed2k引擎未就绪: " + ex.Message; }
        }

        public void SetIncoming(string dir)
        {
            _incoming = dir;
            _temp = Path.Combine(dir, ".ed2k_parts");
            Directory.CreateDirectory(_temp);
            StopProcesses();
            WriteConfs();
            StartProcesses();
            NewHttp();
        }

        void StopProcesses()
        {
            foreach (var p in new[] { _api, _daemon })
            {
                try { if (p != null && !p.HasExited) { p.Kill(); p.WaitForExit(4000); } } catch { }
            }
            _api = null; _daemon = null;
        }

        public void Dispose()
        {
            StopProcesses();
            if (_http != null) _http.Dispose();
        }
    }
}