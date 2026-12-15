using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MagnetDownloader
{
    public class SourceResult
    {
        public string Hash;
        public string Title;
        public long SizeBytes;
        public int Seeders = -1;
        public int Leechers = -1;
        public string Source;
        public string Added = "";
    }

    public interface ISource
    {
        string Name { get; }
        Task<List<SourceResult>> SearchAsync(string keyword, int pages, Action<string> progress, CancellationToken ct);
    }

    public static class Http
    {
        private static readonly HttpClient Client;

        static Http()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = 32;
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                UseProxy = true,
                Proxy = WebRequest.DefaultWebProxy,
                AllowAutoRedirect = true
            };
            Client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
            Client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/136.0.0.0 Safari/537.36");
            Client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("zh-CN,zh;q=0.9,en;q=0.8");
        }

        public static async Task<string> GetAsync(string url, CancellationToken ct)
        {
            using (var resp = await Client.GetAsync(url, HttpCompletionOption.ResponseContentRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                return await resp.Content.ReadAsStringAsync();
            }
        }

        public static async Task<string> PostFormAsync(string url, string body, CancellationToken ct)
        {
            using (var content = new StringContent(body, Encoding.UTF8, "application/x-www-form-urlencoded"))
            using (var resp = await Client.PostAsync(url, content, ct))
            {
                resp.EnsureSuccessStatusCode();
                return await resp.Content.ReadAsStringAsync();
            }
        }

        public static string CleanTitle(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, "<[^>]+>", "");
            s = WebUtility.HtmlDecode(s);
            s = s.Replace("\u200b", "").Replace("\u200c", "").Replace("\ufeff", "");
            return s.Trim();
        }
    }

    // ── BTSOW：JSON API，每页 50 条 ─────────────────────────────
    public class BtsowSource : ISource
    {
        public string Name => "BTSOW";
        private string _domain = "https://btsow.yachts";

        private static readonly Regex RxItem = new Regex(
            "\"hash\":\"(?<hash>[A-Fa-f0-9]{40})\",\"name\":\"(?<title>[^\"]+)\",\"size\":(?<size>\\d+)",
            RegexOptions.Compiled);
        private static readonly Regex RxDomain = new Regex(
            "class=\"tm-brand\"\\s+href=\"(https://[^\"]+)\"", RegexOptions.Compiled);

        public async Task RefreshDomainAsync(CancellationToken ct)
        {
            try
            {
                string html = await Http.GetAsync("https://tellme.pw/btsow", ct);
                var m = RxDomain.Match(html.Replace("\r", "").Replace("\n", ""));
                if (m.Success) _domain = m.Groups[1].Value.TrimEnd('/');
            }
            catch { /* 保留默认域名 */ }
        }

        public async Task<List<SourceResult>> SearchAsync(string keyword, int pages, Action<string> progress, CancellationToken ct)
        {
            var list = new List<SourceResult>();
            string esc = keyword.Replace("\\", "\\\\").Replace("\"", "\\\"");
            for (int p = 1; p <= pages; p++)
            {
                ct.ThrowIfCancellationRequested();
                progress($"第 {p} 页…");
                string json = await Http.PostFormAsync(_domain + "/bts/data/api/search",
                    $"[{{\"search\":\"{esc}\"}},50,{p}]", ct);
                var ms = RxItem.Matches(json);
                foreach (Match m in ms)
                {
                    list.Add(new SourceResult
                    {
                        Hash = m.Groups["hash"].Value.ToUpperInvariant(),
                        Title = Http.CleanTitle(m.Groups["title"].Value),
                        SizeBytes = long.Parse(m.Groups["size"].Value)
                    });
                }
                if (ms.Count < 50) break;
            }
            return list;
        }
    }

    // ── BT磁力天堂：随机子域名 + HTML 页，每页 20 条 ─────────────
    public class BtclttSource : ISource
    {
        public string Name => "BT磁力天堂";
        private string[] _domains = { "691099.xyz", "691105.xyz", "691109.xyz" };
        private static readonly Random Rnd = new Random();

        private static readonly Regex RxItem = new Regex(
            "href=\"/hash/(?<hash>[A-Fa-f0-9]{40})\\.html\"[^>]*>(?<title>.+?)</a></h2>.+?大小：(?<size>\\d+(?:\\.\\d+)?)\\s*(?<unit>[KMGT]B)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxCategory = new Regex(
            "<span class=\"zsky-result-category[^>]*>.*?</span></span>", RegexOptions.Compiled);
        private static readonly Regex RxDomain = new Regex("data-domain=\"([^\"]+)\"", RegexOptions.Compiled);
        private static readonly Regex RxBackup = new Regex(
            "备用地址\\w+：<a href=\"(https://[^\"]+)\"", RegexOptions.Compiled);

        public async Task RefreshDomainAsync(CancellationToken ct)
        {
            try
            {
                string html = await Http.GetAsync("https://xn--bt-yq5cy8rerbq21h.com/", ct);
                var ms = RxDomain.Matches(html);
                if (ms.Count > 0)
                {
                    var ds = new List<string>();
                    foreach (Match m in ms) ds.Add(m.Groups[1].Value);
                    _domains = ds.ToArray();
                    return;
                }
                foreach (Match b in RxBackup.Matches(html))
                {
                    try
                    {
                        string page = await Http.GetAsync(b.Groups[1].Value, ct);
                        var ds2 = RxDomain.Matches(page);
                        if (ds2.Count > 0)
                        {
                            var ds = new List<string>();
                            foreach (Match m in ds2) ds.Add(m.Groups[1].Value);
                            _domains = ds.ToArray();
                            return;
                        }
                    }
                    catch { }
                }
            }
            catch { /* 保留默认域名 */ }
        }

        private static string RandomSub()
        {
            var chars = new char[8];
            lock (Rnd) { for (int i = 0; i < 8; i++) chars[i] = (char)('a' + Rnd.Next(26)); }
            return new string(chars);
        }

        public async Task<List<SourceResult>> SearchAsync(string keyword, int pages, Action<string> progress, CancellationToken ct)
        {
            string domain, sub;
            lock (Rnd) { domain = _domains[Rnd.Next(_domains.Length)]; }
            sub = RandomSub();
            var list = new List<SourceResult>();
            for (int p = 1; p <= pages; p++)
            {
                ct.ThrowIfCancellationRequested();
                progress($"第 {p} 页…");
                string url = $"https://{sub}.{domain}/search-{Uri.EscapeDataString(keyword)}-0-0-{p}.html";
                string html = (await Http.GetAsync(url, ct)).Replace("\r", "").Replace("\n", "");
                foreach (Match m in RxItem.Matches(html))
                {
                    double size = double.Parse(m.Groups["size"].Value);
                    switch (m.Groups["unit"].Value.ToUpperInvariant())
                    {
                        case "KB": size *= 1024; break;
                        case "MB": size *= 1024 * 1024; break;
                        case "GB": size *= 1024L * 1024 * 1024; break;
                        case "TB": size *= 1024L * 1024 * 1024 * 1024; break;
                    }
                    string title = RxCategory.Replace(m.Groups["title"].Value, "");
                    list.Add(new SourceResult
                    {
                        Hash = m.Groups["hash"].Value.ToUpperInvariant(),
                        Title = Http.CleanTitle(title),
                        SizeBytes = (long)size
                    });
                }
                if (!html.Contains("下一页")) break;
            }
            return list;
        }
    }

    // ── 海盗湾（apibay JSON API，单次最多 100 条，带做种数）─────
    public class TpbSource : ISource
    {
        public string Name => "海盗湾";

        private static readonly Regex RxObj = new Regex("\\{[^{}]*\\}", RegexOptions.Compiled);
        private static readonly Regex RxField = new Regex(
            "\"(?<k>info_hash|name|size|seeders|leechers|added)\":\"(?<v>[^\"]*)\"", RegexOptions.Compiled);

        public async Task<List<SourceResult>> SearchAsync(string keyword, int pages, Action<string> progress, CancellationToken ct)
        {
            progress("请求中…");
            string json = await Http.GetAsync("https://apibay.org/q.php?q=" + Uri.EscapeDataString(keyword), ct);
            var list = new List<SourceResult>();
            foreach (Match obj in RxObj.Matches(json))
            {
                string hash = null, name = null, size = null, seeders = null, leechers = null, added = null;
                foreach (Match f in RxField.Matches(obj.Value))
                {
                    switch (f.Groups["k"].Value)
                    {
                        case "info_hash": hash = f.Groups["v"].Value; break;
                        case "name": name = f.Groups["v"].Value; break;
                        case "size": size = f.Groups["v"].Value; break;
                        case "seeders": seeders = f.Groups["v"].Value; break;
                        case "leechers": leechers = f.Groups["v"].Value; break;
                        case "added": added = f.Groups["v"].Value; break;
                    }
                }
                if (hash == null || hash.Length != 40 || hash == new string('0', 40)) continue;
                long.TryParse(size, out long sz);
                int.TryParse(seeders, out int sd);
                int.TryParse(leechers, out int lc);
                long.TryParse(added, out long ts);
                list.Add(new SourceResult
                {
                    Hash = hash.ToUpperInvariant(),
                    Title = Http.CleanTitle(name ?? ""),
                    SizeBytes = sz,
                    Seeders = sd,
                    Leechers = lc,
                    Added = ts > 0 ? DateTimeOffset.FromUnixTimeSeconds(ts).LocalDateTime.ToString("yyyy-MM-dd") : ""
                });
            }
            return list;
        }
    }
}
