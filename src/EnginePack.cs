using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;

namespace MagnetDownloader
{
    // v2.1 单文件化：双引擎整包以资源形式嵌在本 exe 内，
    // 首次运行（或版本升级）时解出到 %LOCALAPPDATA%\MagnetDL\engines\，
    // 用户目录里只看到一个 exe，引擎全程无窗口无托盘。
    public static class EnginePack
    {
        public const string Version = "2.1";

        public static string DataRoot
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MagnetDL"); }
        }
        public static string EngineRoot
        {
            get { return Path.Combine(DataRoot, "engines"); }
        }

        public static string Ensure()
        {
            Directory.CreateDirectory(DataRoot);
            string marker = Path.Combine(EngineRoot, "pack.version");
            bool ok = File.Exists(marker)
                && File.ReadAllText(marker).Trim() == Version
                && File.Exists(Path.Combine(EngineRoot, "engine", "qbittorrent.exe"))
                && File.Exists(Path.Combine(EngineRoot, "engine_amule", "bin", "amuled.exe"));
            if (ok) return EngineRoot;
            if (Directory.Exists(EngineRoot)) Directory.Delete(EngineRoot, true);
            Directory.CreateDirectory(EngineRoot);
            Extract("engine.zip", EngineRoot);
            Extract("engine_amule.zip", EngineRoot);
            File.WriteAllText(marker, Version);
            return EngineRoot;
        }

        static void Extract(string resName, string dest)
        {
            var asm = Assembly.GetExecutingAssembly();
            using (var s = asm.GetManifestResourceStream(resName))
            {
                if (s == null) throw new Exception("内置引擎资源缺失: " + resName);
                string tmp = Path.Combine(Path.GetTempPath(), "mdl_" + resName);
                using (var f = File.Create(tmp)) s.CopyTo(f);
                try { ZipFile.ExtractToDirectory(tmp, dest); }
                finally { File.Delete(tmp); }
            }
        }

        // 发布加固：首启一次性为三个引擎注册入站允许规则（一次 UAC 确认），
        // 避免干净机器上系统防火墙弹窗拦截入站连接、拖慢 BT/ed2k。
        // 用户拒绝 UAC 时不阻塞启动，回退为系统防火墙弹窗自行选择。
        public static void EnsureFirewall(string root)
        {
            try
            {
                string marker = Path.Combine(DataRoot, "fw.rules.v1");
                if (File.Exists(marker)) return;
                var exes = new[]
                {
                    Path.Combine(root, "engine", "qbittorrent.exe"),
                    Path.Combine(root, "engine_amule", "bin", "amuled.exe"),
                    Path.Combine(root, "engine_amule", "bin", "amuleapi.exe")
                };
                var sb = new StringBuilder();
                foreach (var exe in exes)
                {
                    if (!File.Exists(exe)) continue;
                    string name = "MagnetX-" + Path.GetFileNameWithoutExtension(exe);
                    // 按程序路径清掉全部入站旧规则（含用户曾点"取消"留下的 Block），再添加允许：幂等且不叠加
                    sb.Append("netsh advfirewall firewall delete rule name=all dir=in program=\"").Append(exe).Append("\" >nul 2>&1 & ");
                    sb.Append("netsh advfirewall firewall add rule name=\"").Append(name).Append("\" dir=in action=allow program=\"").Append(exe).Append("\" enable=yes profile=any & ");
                }
                if (sb.Length == 0) return;
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/c " + sb.ToString(),
                    Verb = "runas",
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (var p = Process.Start(psi))
                {
                    if (p.WaitForExit(90000) && p.ExitCode == 0) File.WriteAllText(marker, "1");
                }
            }
            catch { }
        }
    }
}