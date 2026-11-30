using System;
using System.Diagnostics;
using System.Windows.Forms;

namespace MyGeoBrowser2
{
    internal static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            ApplicationConfiguration.Initialize();

            // “保存代理并重启”：等旧实例彻底退出（释放 WebView2 用户数据目录锁）后再继续
            int waitPid = 0;
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "--wait-pid" && int.TryParse(args[i + 1], out int pid)) waitPid = pid;
            if (waitPid > 0)
            {
                try
                {
                    using var oldProc = Process.GetProcessById(waitPid);
                    oldProc.WaitForExit(8000);
                }
                catch (ArgumentException) { }          // 旧进程已先一步退出
                catch (InvalidOperationException) { }
            }

            try
            {
                Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString();
            }
            catch
            {
                var res = MessageBox.Show(
                    "检测到当前精简版 Windows 系统缺少 Microsoft WebView2 运行时组件。\n" +
                    "由于精简系统可能阉割了在线更新服务，建议下载【独立离线安装包】。\n\n" +
                    "点击【是】下载离线安装包（推荐精简系统使用）\n" +
                    "点击【否】下载在线引导安装包（仅约 1.8MB）",
                    "缺少 WebView2 运行组件", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

                if (res == DialogResult.Yes)
                {
                    // 微软官方 WebView2 独立离线安装包直链（x64）
                    Process.Start(new ProcessStartInfo("https://msedge.sf.dl.delivery.mp.microsoft.com/filestreamingservice/files/c1336fd6-a2eb-4669-9b03-949fc70ace0e/MicrosoftEdgeWebView2RuntimeInstallerX64.exe") { UseShellExecute = true });
                }
                else if (res == DialogResult.No)
                {
                    Process.Start(new ProcessStartInfo("https://go.microsoft.com/fwlink/p/?LinkId=2124703") { UseShellExecute = true });
                }
                return;
            }

            Application.Run(new Form1());
        }
    }
}