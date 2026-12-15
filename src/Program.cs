using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MagnetDownloader
{
    internal static class Program
    {
        [DllImport("shell32.dll", SetLastError = true)]
        private static extern int SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string appId);

        [STAThread]
        private static void Main()
        {
            try { SetCurrentProcessExplicitAppUserModelID("Cmly.Download.1"); } catch { } // 任务栏按本程序自己的图标/分组，不继承宿主
            bool created;
            using (var mutex = new Mutex(true, "MagnetX_v3_SingleInstance", out created))
            {
                // 主题切换会 Application.Restart：给旧进程最多 3 秒释放互斥体
                for (int i = 0; i < 30 && !created; i++)
                {
                    try { created = mutex.WaitOne(100); }
                    catch (AbandonedMutexException) { created = true; } // 上次崩溃遗留：接管而非崩溃
                }
                if (!created)
                {
                    MessageBox.Show("Cmly 下载 已在运行，请勿重复启动（引擎端口会冲突）。", "Cmly 下载", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
                GC.KeepAlive(mutex);
            }
        }
    }
}
