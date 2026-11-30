using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace MyGeoBrowser2
{
    public enum NetMode
    {
        LocalTransparent = 0,   // 本地 / 系统代理 / 软路由透明代理
        IndependentSocks = 1    // 独立 SOCKS5（或 HTTP）代理，浏览器与下载器都只走它
    }

    /// <summary>
    /// 启动时一次性锁定的网络策略。运行期间不可变：
    /// 浏览器参数、下载器、IP 检测、网页翻译全部只读这一份，界面上的下拉框只代表“待保存的设置”。
    /// 这样两种模式不可能在同一次运行里混用。
    /// </summary>
    public sealed class NetPolicy
    {
        public NetMode Mode { get; }
        /// <summary>独立模式：socks5://host:port 或 http://host:port；本地模式恒为空字符串。</summary>
        public string ProxyUrl { get; }
        public string ProxyHost { get; }
        public bool IsValid { get; }
        public string Error { get; }

        /// <summary>浏览器真实 UA（由 RefreshBrowserUserAgentAsync 回填），下载器用同一个 UA，避免会话被风控。</summary>
        public static string BrowserUserAgent { get; private set; } = "";

        private NetPolicy(NetMode mode, string proxyUrl, string proxyHost, bool isValid, string error)
        {
            Mode = mode;
            ProxyUrl = proxyUrl;
            ProxyHost = proxyHost;
            IsValid = isValid;
            Error = error;
        }

        public string ModeText => Mode == NetMode.IndependentSocks ? "独立 SOCKS5 模式" : "本地 / 透明代理模式";

        /// <summary>两种模式使用各自独立的浏览器资料目录：登录态、缓存、Service Worker 互不串用，也避免重启时新旧环境参数冲突。</summary>
        public string UserDataFolderName => Mode == NetMode.IndependentSocks ? "BrowserData_socks" : "BrowserData";

        public static NetPolicy Create(NetMode mode, string? scheme, string? address)
        {
            if (mode == NetMode.LocalTransparent)
                return new NetPolicy(mode, "", "", true, "");

            address = (address ?? "").Trim();
            if (address.Length == 0)
                return new NetPolicy(mode, "", "", false, "已选择“独立 SOCKS5 模式”，但没有填写代理地址。");

            string full = address.Contains("://", StringComparison.Ordinal)
                ? address
                : $"{(string.IsNullOrWhiteSpace(scheme) ? "socks5" : scheme.Trim())}://{address}";
            if (full.StartsWith("socks5h://", StringComparison.OrdinalIgnoreCase))
                full = "socks5://" + full.Substring("socks5h://".Length);

            if (!Uri.TryCreate(full, UriKind.Absolute, out Uri? uri) ||
                string.IsNullOrWhiteSpace(uri.Host) ||
                uri.Port <= 0 ||
                !(uri.Scheme is "socks5" or "http" or "https"))
            {
                return new NetPolicy(mode, "", "", false, $"代理地址格式无效：{address}（应为 host:port）。");
            }

            return new NetPolicy(mode, full, uri.Host, true, "");
        }

        /// <summary>读取 proxy_config.txt（三行：是否启用 / 类型 / 地址），不依赖任何界面控件，可在构造函数最开头调用。</summary>
        public static NetPolicy LoadFromConfig(string path)
        {
            bool useProxy = false;
            string type = "socks5";
            string addr = "";
            try
            {
                if (File.Exists(path))
                {
                    string[] lines = File.ReadAllLines(path);
                    if (lines.Length >= 3)
                    {
                        bool.TryParse(lines[0].Trim(), out useProxy);
                        type = lines[1].Trim();
                        addr = lines[2].Trim();
                    }
                }
            }
            catch { }
            return Create(useProxy ? NetMode.IndependentSocks : NetMode.LocalTransparent, type, addr);
        }

        /// <summary>WebView2 浏览器启动参数。独立模式下：只走指定代理，并禁止本机 DNS 解析（域名交给代理端解析）。</summary>
        public string BuildBrowserArguments()
        {
            var sb = new StringBuilder();
            // 注意是 force- 前缀；不要再加 --disable-features=WebRtcHideLocalIpsWithMdns（那会暴露局域网 IP）
            sb.Append("--force-webrtc-ip-handling-policy=disable_non_proxied_udp");
            sb.Append(" --disk-cache-size=209715200");

            if (Mode == NetMode.IndependentSocks)
            {
                sb.Append($" --proxy-server={ProxyUrl}");
                sb.Append($" --host-resolver-rules=\"MAP * ~NOTFOUND , EXCLUDE {ProxyHost}\"");
            }
            // 本地模式：不传任何 --proxy-server，沿用系统代理 / 透明网关
            return sb.ToString();
        }

        private static readonly string[] ProxyEnvNames =
        {
            "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY", "FTP_PROXY",
            "http_proxy", "https_proxy", "all_proxy", "no_proxy", "ftp_proxy"
        };

        /// <summary>
        /// 给 yt-dlp / gallery-dl 子进程准备代理环境。
        /// 独立模式：清空一切继承来的代理变量，只允许命令行 --proxy 生效。
        /// 本地模式：保持原有行为（环境变量没有时，注入系统 HTTP(S) 代理）。
        /// </summary>
        public static void PrepareChildProcess(ProcessStartInfo psi, string proxyUrl)
        {
            if (!string.IsNullOrWhiteSpace(proxyUrl))
            {
                foreach (string n in ProxyEnvNames) psi.Environment.Remove(n);
                return;
            }

            bool hasEnvProxy = false;
            foreach (string n in ProxyEnvNames)
            {
                if (psi.Environment.TryGetValue(n, out string? v) && !string.IsNullOrWhiteSpace(v)) { hasEnvProxy = true; break; }
            }
            if (hasEnvProxy) return;

            string? sys = ProxyHelper.GetSystemProxyUrl("https://www.instagram.com/");
            if (string.IsNullOrWhiteSpace(sys)) return;
            foreach (string n in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "http_proxy", "https_proxy", "all_proxy" })
                psi.Environment[n] = sys;
        }

        /// <summary>命令行用 socks5h:// 让代理端解析域名。</summary>
        public static string ToCliProxy(string proxyUrl) =>
            proxyUrl.StartsWith("socks5://", StringComparison.OrdinalIgnoreCase)
                ? "socks5h://" + proxyUrl.Substring("socks5://".Length)
                : proxyUrl;

        public static string DownloaderUserAgent => string.IsNullOrWhiteSpace(BrowserUserAgent)
            ? "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/134.0.0.0 Safari/537.36"
            : BrowserUserAgent;

        public static async Task RefreshBrowserUserAgentAsync(CoreWebView2 core)
        {
            try
            {
                string raw = await core.ExecuteScriptAsync("navigator.userAgent");
                string? ua = JsonSerializer.Deserialize<string>(raw);
                if (!string.IsNullOrWhiteSpace(ua)) BrowserUserAgent = ua;
            }
            catch { }
        }

        /// <summary>
        /// 统计 sinceUtc 之后新创建的媒体文件数量。用“创建时间”而不是修改时间，
        /// 因为 yt-dlp 默认会把文件修改时间改成服务器 Last-Modified。
        /// 用它判断下载是否真的成功：退出码 0 但没有新文件（如被 archive 跳过）= 失败；退出码非 0 但已有新文件 = 部分成功。
        /// </summary>
        public static int CountNewFiles(string root, DateTime sinceUtc)
        {
            try
            {
                if (!Directory.Exists(root)) return 0;
                int count = 0;
                foreach (string f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext is ".part" or ".ytdl" or ".tmp" or ".temp") continue;
                    if (File.GetCreationTimeUtc(f) >= sinceUtc) count++;
                }
                return count;
            }
            catch { return 0; }
        }
    }
}
