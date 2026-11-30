
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Numerics;


namespace MyGeoBrowser2
{
    public class ScrapedMediaItem
    {
        public string Title { get; set; } = "";
        public string Url { get; set; } = "";
        public string MediaType { get; set; } = Lang.T("帖子/视频", "Post/Video");
    }

    public class DownloadHistoryItem
    {
        public string Time { get; set; } = "";
        public string Platform { get; set; } = "";
        public string Account { get; set; } = "";
        public string Title { get; set; } = "";
        public string Url { get; set; } = "";
        public string MediaType { get; set; } = "";
        public string SaveFolder { get; set; } = "";
    }

    public class DownloadManagerForm : Form
    {
        private Button btnStartChecked;
        private Button btnPauseStop;
        private Button btnUpdatePlugins;
        private TextBox txtManualUrls;
        private ListView listTasks;
        private TextBox txtLog;
        private string ToolsDir => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Tools");
        private string YtDlpExePath => Path.Combine(ToolsDir, "yt-dlp.exe");
        private string GalleryDlExePath => Path.Combine(ToolsDir, "gallery-dl.exe");
        private string FfmpegExePath => Path.Combine(ToolsDir, "ffmpeg.exe");
        private string FfprobeExePath => Path.Combine(ToolsDir, "ffprobe.exe");
        private string DenoExePath => Path.Combine(ToolsDir, "deno.exe");
        private ComboBox cmbEngineMode;
        private Label lblPluginStatus;
        private string downloadDir;
        private string proxyUrl;
        // yt-dlp 进度行：[download]  45.2% of ... ETA ...
        private static readonly Regex YtDlpProgressRegex = new Regex(@"^\[download\]\s+(\d+(?:\.\d+)?)%", RegexOptions.Compiled);
        private bool isDownloading = false;
        private Func<Task<List<ScrapedMediaItem>>>? scrapeCallback;
        private Func<string, Task>? exportCookieCallback;   // 参数：本次任务专用 cookie 文件路径
        private string? taskCookieFile;                      // 当前任务的临时 cookie 文件，任务结束即删
        private Process? currentProcess;
        private ListViewItem? currentTaskItem;
        private CancellationTokenSource? downloadCts;
        private readonly object procLock = new object();
        // gallery-dl 对“本地已存在而跳过”的文件会在 stdout 输出以 "# " 开头的行；每次启动子进程前清零
        private int skippedLineCount;

        private readonly string historyFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "download_history.json");
        private readonly object historyLock = new object();
        public event Action<int, int>? OnAllTasksFinished;

        public void ForceShutdown()
        {
            CancelCurrentDownloadProcess();
            this.FormClosing -= DownloadManagerForm_FormClosing;
            this.Close();
            this.Dispose();
        }

        private void CancelCurrentDownloadProcess()
        {
            try { downloadCts?.Cancel(); } catch { }
            lock (procLock)
            {
                try
                {
                    if (currentProcess != null && !currentProcess.HasExited)
                    {
                        currentProcess.Kill(entireProcessTree: true);
                    }
                }
                catch { }
            }
        }

        public DownloadManagerForm(
            string saveFolder,
            string currentProxy,
            Func<Task<List<ScrapedMediaItem>>>? callback = null,
            Func<string, Task>? cookieCallback = null)
        {
            this.downloadDir = saveFolder;
            this.proxyUrl = currentProxy;
            this.scrapeCallback = callback;
            this.exportCookieCallback = cookieCallback;
            // 旧版本遗留的全量明文 cookies.txt：启动即清掉，避免被误用
            try { string legacy = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "cookies.txt"); if (File.Exists(legacy)) File.Delete(legacy); } catch { }

            this.Text = Lang.T("精准多媒体下载管理器 (支持暂停/删除/全平台自动归档)", "Precision Media Download Manager (Pause/Delete/Auto-Archive)");
            this.Size = new Size(1220, 710);
            this.StartPosition = FormStartPosition.CenterScreen;
            Icon? exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (exeIcon != null) this.Icon = exeIcon;

            Panel pluginBar = new Panel { Dock = DockStyle.Top, Height = 38, BackColor = Color.FromArgb(240, 248, 255), Padding = new Padding(8, 5, 8, 5) };
            lblPluginStatus = new Label { Text = Lang.T("正在检查组件状态...", "Checking plugin status..."), AutoSize = true, Dock = DockStyle.Left, Font = new Font("Segoe UI", 9f, FontStyle.Bold), Padding = new Padding(0, 4, 10, 0) };
            btnUpdatePlugins = new Button { Text = Lang.T("一键环境更新", "Update All Tools"), Width = 210, Dock = DockStyle.Right, BackColor = Color.FromArgb(111, 66, 193), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            btnUpdatePlugins.Click += async (s, e) => await UpdateAllToolsAsync(this.proxyUrl); pluginBar.Controls.Add(btnUpdatePlugins);
            pluginBar.Controls.Add(lblPluginStatus);

            Panel manualPanel = new Panel { Dock = DockStyle.Top, Height = 68, Padding = new Padding(5) };
            Label lblManual = new Label { Text = Lang.T("手动添加链接（可选，支持批量粘贴多行链接）：", "Manual URLs (Optional, supports multiple lines):"), Dock = DockStyle.Top, Height = 20, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            txtManualUrls = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9.5f) };
            Button btnAddManual = new Button { Text = Lang.T("添加到下方列表", "Add to List"), Width = 120, Dock = DockStyle.Right };
            btnAddManual.Click += (s, e) => AddManualTextToList();
            manualPanel.Controls.Add(txtManualUrls);
            manualPanel.Controls.Add(btnAddManual);
            manualPanel.Controls.Add(lblManual);

            Panel actionPanel = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Color.FromArgb(248, 249, 250), Padding = new Padding(5) };
            Button btnScrapeClean = new Button { Text = Lang.T("⚡ 抓当前页", "⚡ Extract"), Width = 92, Dock = DockStyle.Left, BackColor = Color.FromArgb(23, 162, 184), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            Button btnSelectAll = new Button { Text = Lang.T("全选", "All"), Width = 48, Dock = DockStyle.Left };
            Button btnUnselectAll = new Button { Text = Lang.T("全不选", "None"), Width = 58, Dock = DockStyle.Left };
            Button btnDeleteChecked = new Button { Text = Lang.T("🗑️ 删除已勾选", "🗑️ Delete"), Width = 96, Dock = DockStyle.Left, BackColor = Color.FromArgb(220, 53, 69), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            Button btnClearAll = new Button { Text = Lang.T("清空列表", "Clear"), Width = 72, Dock = DockStyle.Left };
            btnStartChecked = new Button { Text = Lang.T("▶ 开始/继续下载", "▶ Start/Resume"), Width = 122, Dock = DockStyle.Left, BackColor = Color.FromArgb(0, 120, 215), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            btnPauseStop = new Button { Text = Lang.T("⏸ 暂停下载", "⏸ Pause"), Width = 92, Dock = DockStyle.Left, BackColor = Color.FromArgb(255, 140, 0), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Enabled = false };

            cmbEngineMode = new ComboBox { Width = 180, Dock = DockStyle.Right, DropDownStyle = ComboBoxStyle.DropDownList, Font = new Font("Segoe UI", 9f) };
            cmbEngineMode.Items.Add(Lang.T("智能单引擎分流 (防429)", "Smart Single Engine (No 429)"));
            cmbEngineMode.Items.Add(Lang.T("仅用 yt-dlp (视频)", "yt-dlp Only (Video)"));
            cmbEngineMode.Items.Add(Lang.T("仅用 gallery-dl (图集/INS)", "gallery-dl Only (Gallery/INS)"));
            cmbEngineMode.SelectedIndex = 0;

            Button btnOpenFolder = new Button { Text = Lang.T("打开文件夹", "Open Folder"), Width = 95, Dock = DockStyle.Right };
            Button btnHistory = new Button { Text = Lang.T("📜 下载历史", "📜 History"), Width = 95, Dock = DockStyle.Right, BackColor = Color.FromArgb(108, 117, 125), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            btnHistory.Click += (s, e) => ShowDownloadHistoryDialog();

            btnScrapeClean.Click += async (s, e) => await ScrapeCleanItemsAsync();
            btnSelectAll.Click += (s, e) => { foreach (ListViewItem item in listTasks.Items) item.Checked = true; };
            btnUnselectAll.Click += (s, e) => { foreach (ListViewItem item in listTasks.Items) item.Checked = false; };
            btnDeleteChecked.Click += (s, e) => DeleteCheckedTasks();
            btnClearAll.Click += (s, e) => ClearAllTasks();
            btnStartChecked.Click += async (s, e) => await StartCheckedTasksAsync();
            btnPauseStop.Click += (s, e) => PauseDownloadQueue();
            btnOpenFolder.Click += (s, e) => Process.Start("explorer.exe", downloadDir);

            actionPanel.Controls.Add(btnOpenFolder);
            actionPanel.Controls.Add(btnHistory);
            actionPanel.Controls.Add(cmbEngineMode);
            actionPanel.Controls.Add(btnPauseStop);
            actionPanel.Controls.Add(btnStartChecked);
            actionPanel.Controls.Add(btnClearAll);
            actionPanel.Controls.Add(btnDeleteChecked);
            actionPanel.Controls.Add(btnUnselectAll);
            actionPanel.Controls.Add(btnSelectAll);
            actionPanel.Controls.Add(btnScrapeClean);

            listTasks = new ListView { View = View.Details, CheckBoxes = true, FullRowSelect = true, GridLines = true, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9.5f) };
            listTasks.Columns.Add(Lang.T("勾选 / 标题摘要", "Select / Title"), 250);
            listTasks.Columns.Add(Lang.T("用户名 / 账号", "Account / User"), 145);
            listTasks.Columns.Add(Lang.T("精准链接", "Target URL"), 370);
            listTasks.Columns.Add(Lang.T("状态", "Status"), 135);
            listTasks.Columns.Add(Lang.T("类型", "Type"), 120);

            txtLog = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Bottom, Height = 135, BackColor = Color.Black, ForeColor = Color.LightGreen, Font = new Font("Consolas", 9f) };

            this.Controls.Add(listTasks);
            this.Controls.Add(txtLog);
            this.Controls.Add(actionPanel);
            this.Controls.Add(manualPanel);
            this.Controls.Add(pluginBar);

            CheckPluginsStatus();
            this.FormClosing += DownloadManagerForm_FormClosing;
        }

        private void DownloadManagerForm_FormClosing(object? sender, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                this.Hide();
            }
        }

        private void PauseDownloadQueue()
        {
            if (!isDownloading) return;
            AppendLog(Lang.T(">>> [用户操作] 正在暂停并终止当前下载进程...", ">>> [User] Pausing and stopping current download process..."));
            btnPauseStop.Enabled = false;
            CancelCurrentDownloadProcess();
        }

        private void DeleteCheckedTasks()
        {
            var checkedItems = listTasks.Items.Cast<ListViewItem>().Where(i => i.Checked).ToList();
            if (checkedItems.Count == 0)
            {
                AppendLog(Lang.T("[提示] 请先勾选需要删除的任务。", "[Notice] Please check items to delete first."));
                return;
            }

            if (isDownloading && currentTaskItem != null && checkedItems.Any(i => ReferenceEquals(i, currentTaskItem)))
            {
                CancelCurrentDownloadProcess();
            }

            foreach (var item in checkedItems)
            {
                listTasks.Items.Remove(item);
            }
            AppendLog(Lang.T($"[已删除] 已从列表移除 {checkedItems.Count} 条任务。", $"[Deleted] Removed {checkedItems.Count} tasks."));
        }

        private void ClearAllTasks()
        {
            if (listTasks.Items.Count == 0) return;
            if (isDownloading)
            {
                CancelCurrentDownloadProcess();
            }
            listTasks.Items.Clear();
            AppendLog(Lang.T("[已清空] 任务列表已全部清空。", "[Cleared] All tasks cleared."));
        }

        private void CheckPluginsStatus()
        {
            bool hasYt = File.Exists(YtDlpExePath);
            bool hasFf = File.Exists(FfmpegExePath) && File.Exists(FfprobeExePath);
            bool hasGl = File.Exists(GalleryDlExePath);
            bool hasDeno = File.Exists(DenoExePath);

            lblPluginStatus.Text = Lang.T(
                $"组件检测: yt-dlp {(hasYt ? "✅" : "❌")} | ffmpeg {(hasFf ? "✅" : "❌")} | gallery-dl {(hasGl ? "✅" : "❌")} | deno {(hasDeno ? "✅" : "❌")}",
                $"Plugins: yt-dlp {(hasYt ? "✅" : "❌")} | ffmpeg {(hasFf ? "✅" : "❌")} | gallery-dl {(hasGl ? "✅" : "❌")} | deno {(hasDeno ? "✅" : "❌")}"
            );
        }
        public void UpdateProxy(string newProxy)
        {
            this.proxyUrl = newProxy;
            CheckPluginsStatus();
        }

        private (string cleanTitle, string accountName) ParseTitleAndAccount(string rawTitle, string url)
        {
            string account = "Unknown";
            string title = string.IsNullOrWhiteSpace(rawTitle) ? "单个媒体任务" : rawTitle.Trim();

            if (title.StartsWith("[") && title.Contains("]"))
            {
                int endIdx = title.IndexOf(']');
                if (endIdx > 1)
                {
                    string candidate = SanitizeFolderName(title.Substring(1, endIdx - 1).Trim().TrimStart('@'));
                    if (!string.IsNullOrWhiteSpace(candidate))
                    {
                        account = candidate;
                    }
                    string restTitle = title.Substring(endIdx + 1).Trim();
                    if (!string.IsNullOrWhiteSpace(restTitle)) title = restTitle;
                }
            }

            if (account == "Unknown")
            {
                try
                {
                    var uri = new Uri(url);
                    string[] segs = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                    if (segs.Length > 0)
                    {
                        string firstSeg = segs[0].TrimStart('@');
                        string[] reserved = { "reel", "reels", "watch", "photo", "photos", "videos", "posts", "permalink", "groups", "story.php", "profile.php", "p", "status", "explore", "shorts", "share" };
                        if (!reserved.Contains(firstSeg.ToLower()))
                        {
                            string cleaned = SanitizeFolderName(firstSeg);
                            if (!string.IsNullOrWhiteSpace(cleaned)) account = cleaned;
                        }
                    }
                }
                catch { }
            }

            return (title, account);
        }

        public void AddItemToList(string title, string url, string mediaType, bool autoChecked)
        {
            foreach (ListViewItem existing in listTasks.Items)
            {
                if (existing.SubItems.Count > 2 && existing.SubItems[2].Text == url)
                    return;
            }

            var (cleanTitle, accountName) = ParseTitleAndAccount(title, url);

            var item = new ListViewItem(cleanTitle);
            item.SubItems.Add(accountName);
            item.SubItems.Add(url);
            item.SubItems.Add(Lang.T("等待下载", "Pending"));
            item.SubItems.Add(mediaType);
            item.Checked = autoChecked;
            listTasks.Items.Add(item);
        }

        public async Task AddSingleAndStartNow(string title, string url, string mediaType)
        {
            AddItemToList(title, url, mediaType, true);
            await StartCheckedTasksAsync();
        }

        private void AddManualTextToList()
        {
            var rawLines = txtManualUrls.Text.Split(new string[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in rawLines)
            {
                string cleanUrl = line.Trim();
                if (cleanUrl.StartsWith("http"))
                {
                    AddItemToList("手动添加", cleanUrl, DetectPlatformName(cleanUrl), true);
                }
            }
            txtManualUrls.Clear();
        }

        private async Task ScrapeCleanItemsAsync()
        {
            if (scrapeCallback == null) return;
            AppendLog(">>> 正在原地提取当前页面已加载的纯净内容...");
            var items = await scrapeCallback.Invoke();
            if (items.Count == 0)
            {
                AppendLog("[提示] 当前页面可视区域未找到可提取的帖子或视频，请向下稍微滚动加载后再试。");
                return;
            }

            foreach (var media in items)
            {
                AddItemToList(media.Title, media.Url, media.MediaType, true);
            }
            AppendLog($"[成功] 已提取 {items.Count} 条纯净内容，可在列表中核对账号与链接。");
        }

        /// <summary>流式下载到磁盘：先写 .tmp，完成后原子替换。内存占用恒定（约 80KB 缓冲），不会产生 LOH 大数组。</summary>
        private static async Task<long> DownloadToFileAsync(HttpClient http, string url, string destPath, CancellationToken token = default)
        {
            string tmp = destPath + ".tmp";
            try
            {
                using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
                resp.EnsureSuccessStatusCode();
                await using (var src = await resp.Content.ReadAsStreamAsync(token))
                await using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    await src.CopyToAsync(fs, 81920, token);
                }
                long size = new FileInfo(tmp).Length;
                File.Move(tmp, destPath, overwrite: true);
                return size;
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        private static string MaskProxyCredentials(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return "";
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.UserInfo))
                return $"{uri.Scheme}://***:***@{uri.Authority}{uri.PathAndQuery}";
            return url;
        }

        private async Task UpdateAllToolsAsync(string? proxyUrl)
        {
            Directory.CreateDirectory(ToolsDir);
            AppendLog(">>> 开始执行一键环境更新，目标目录: " + ToolsDir);

            // 与软件其他请求共用同一套代理策略（socks5 走远端 DNS 解析）
            var handler = ProxyHelper.CreateHandler(proxyUrl);
            if (!string.IsNullOrWhiteSpace(proxyUrl))
                AppendLog($">>> 已启用独立代理通道: {MaskProxyCredentials(proxyUrl)}");
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("GeoBrowser-Updater/1.0");

            // 1. 更新 yt-dlp.exe
            try
            {
                AppendLog(">>> 正在更新 yt-dlp.exe ...");
                long ytSize = await DownloadToFileAsync(http, "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe", YtDlpExePath);
                AppendLog($"[成功] yt-dlp.exe 更新完成！({ytSize / 1024.0 / 1024.0:F2} MB)");
            }
            catch (Exception ex)
            {
                AppendLog($"[失败] yt-dlp.exe 更新出错: {ex.Message}");
            }

            // 2. 动态解析 Codeberg 最新版本并更新 gallery-dl.exe
            try
            {
                AppendLog(">>> 正在从 Codeberg 获取 gallery-dl 最新版本...");
                string apiJson = await http.GetStringAsync("https://codeberg.org/api/v1/repos/mikf/gallery-dl/releases/latest");
                using var doc = System.Text.Json.JsonDocument.Parse(apiJson);

                string? downloadUrl = null;
                if (doc.RootElement.TryGetProperty("assets", out var assets))
                {
                    foreach (var asset in assets.EnumerateArray())
                    {
                        string? name = asset.GetProperty("name").GetString();
                        if (name != null && name.Equals("gallery-dl.exe", StringComparison.OrdinalIgnoreCase))
                        {
                            downloadUrl = asset.GetProperty("browser_download_url").GetString();
                            break;
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(downloadUrl))
                    throw new Exception("未在最新 Release 中找到 gallery-dl_windows.exe");

                AppendLog($">>> 正在下载 gallery-dl.exe ...");
                long glSize = await DownloadToFileAsync(http, downloadUrl!, GalleryDlExePath);
                AppendLog($"[成功] gallery-dl.exe 更新完成！({glSize / 1024.0 / 1024.0:F2} MB)");
            }
            catch (Exception ex)
            {
                AppendLog($"[失败] gallery-dl.exe 更新出错: {ex.Message}");
            }
            // 2. 更新 deno.exe (ZIP 解压至 Tools)
            try
            {
                AppendLog(">>> 正在更新 deno.exe (YouTube JS 运行时) ...");
                string denoZip = Path.Combine(Path.GetTempPath(), "deno_update.zip");
                try
                {
                    await DownloadToFileAsync(http, "https://github.com/denoland/deno/releases/latest/download/deno-x86_64-pc-windows-msvc.zip", denoZip);
                    System.IO.Compression.ZipFile.ExtractToDirectory(denoZip, ToolsDir, overwriteFiles: true);
                }
                finally { try { if (File.Exists(denoZip)) File.Delete(denoZip); } catch { } }
                AppendLog("[成功] deno.exe 更新完成！");
            }
            catch (Exception ex)
            {
                AppendLog($"[失败] deno.exe 更新出错: {ex.Message}");
            }

            // 3. 更新 ffmpeg.exe 与 ffprobe.exe (ZIP 提取 bin/ 下两文件至 Tools)
            try
            {
                AppendLog(">>> 正在更新 ffmpeg.exe 与 ffprobe.exe (体积较大，请稍候) ...");
                string ffZip = Path.Combine(Path.GetTempPath(), "ffmpeg_update.zip");
                try
                {
                    // 流式落盘（不再把 80MB+ 的压缩包整个读进内存 / 大对象堆）
                    await DownloadToFileAsync(http, "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip", ffZip);

                    // 只从压缩包里取出需要的两个 exe，不再整包解压到临时目录
                    using var zip = System.IO.Compression.ZipFile.OpenRead(ffZip);
                    foreach (string exeName in new[] { "ffmpeg.exe", "ffprobe.exe" })
                    {
                        var entry = zip.Entries.FirstOrDefault(en => en.Name.Equals(exeName, StringComparison.OrdinalIgnoreCase));
                        if (entry == null) throw new FileNotFoundException("压缩包中未找到 " + exeName);
                        string dest = Path.Combine(ToolsDir, exeName);
                        string tmp = dest + ".tmp";
                        System.IO.Compression.ZipFileExtensions.ExtractToFile(entry, tmp, overwrite: true);
                        File.Move(tmp, dest, overwrite: true);
                    }
                }
                finally { try { if (File.Exists(ffZip)) File.Delete(ffZip); } catch { } }
                AppendLog("[成功] ffmpeg.exe 与 ffprobe.exe 更新完成！");
            }
            catch (Exception ex)
            {
                AppendLog($"[失败] FFmpeg 套件更新出错: {ex.Message}");
            }

            AppendLog("=== 一键环境更新全部执行完毕 ===");
        }


        private async Task<string> ResolveShortUrlAsync(string rawUrl, CancellationToken token)
        {
            rawUrl = CleanResolvedUrl(rawUrl);

            string lower = rawUrl.ToLower();
            bool needResolve = lower.Contains("facebook.com/share/") ||
                               lower.Contains("fb.watch/") ||
                               lower.Contains("vm.tiktok.com/") ||
                               lower.Contains("vt.tiktok.com/") ||
                               lower.Contains("t.co/") ||
                               lower.Contains("instagr.am/") ||
                               lower.Contains("youtu.be/");
            if (!needResolve) return rawUrl;

            try
            {
                var handler = ProxyHelper.CreateHandler(proxyUrl);
                string? cookieFile = taskCookieFile;
                if (cookieFile != null && File.Exists(cookieFile))
                {
                    var container = new CookieContainer();
                    foreach (var line in await File.ReadAllLinesAsync(cookieFile, token))
                    {
                        if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                        var parts = line.Split('\t');
                        if (parts.Length >= 7)
                        {
                            try { container.Add(new Cookie(parts[5], parts[6], parts[2], parts[0])); } catch { }
                        }
                    }
                    handler.CookieContainer = container;
                    handler.UseCookies = true;
                }

                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
                client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", NetPolicy.DownloaderUserAgent);
                client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
                client.DefaultRequestHeaders.TryAddWithoutValidation("Sec-Fetch-Mode", "navigate");

                using var resp = await client.GetAsync(rawUrl, token);
                string finalUrl = resp.RequestMessage?.RequestUri?.ToString() ?? rawUrl;

                if (finalUrl.Contains("/share/") || finalUrl.Contains("/login"))
                {
                    string html = await resp.Content.ReadAsStringAsync(token);
                    var ogMatch = Regex.Match(html,
                        @"<meta[^>]+property=[""']og:url[""'][^>]+content=[""']([^""']+)[""']|<meta[^>]+content=[""']([^""']+)[""'][^>]+property=[""']og:url[""']",
                        RegexOptions.IgnoreCase);
                    if (ogMatch.Success)
                    {
                        string ogUrl = ogMatch.Groups[1].Success ? ogMatch.Groups[1].Value : ogMatch.Groups[2].Value;
                        finalUrl = WebUtility.HtmlDecode(ogUrl).Replace("&amp;", "&");
                    }
                    else
                    {
                        var fbMatch = Regex.Match(html,
                            @"https?://(?:www\.|m\.)?facebook\.com/(?:[^/""'\s]+/posts/[^/""'\s?]+|permalink\.php\?[^/""'\s]+|story\.php\?[^/""'\s]+|photo\.php\?[^/""'\s]+)",
                            RegexOptions.IgnoreCase);
                        if (fbMatch.Success) finalUrl = WebUtility.HtmlDecode(fbMatch.Value).Replace("&amp;", "&");
                    }
                }

                finalUrl = CleanResolvedUrl(finalUrl);
                if (finalUrl != rawUrl && !finalUrl.Contains("/login"))
                {
                    AppendLog(Lang.T($"[短链还原] 已解析真实链接 -> {finalUrl}", $"[Resolved] {finalUrl}"));
                    return finalUrl;
                }
            }
            catch { }

            return rawUrl;
        }

        private static string CleanResolvedUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return url;
            try
            {
                if (url.Contains("facebook.com/permalink.php"))
                {
                    var uri = new Uri(url);
                    var q = System.Web.HttpUtility.ParseQueryString(uri.Query);
                    if (!string.IsNullOrEmpty(q["story_fbid"]) && !string.IsNullOrEmpty(q["id"]))
                        return $"https://www.facebook.com/permalink.php?story_fbid={q["story_fbid"]}&id={q["id"]}";
                }
                else if (url.Contains("facebook.com/") && (url.Contains("/posts/") || url.Contains("/reel/") || url.Contains("/videos/")))
                {
                    int qIdx = url.IndexOf('?');
                    if (qIdx > 0) return url.Substring(0, qIdx);
                }
                else if ((url.Contains("x.com/") || url.Contains("twitter.com/")) && url.Contains("/status/"))
                {
                    int qIdx = url.IndexOf('?');
                    if (qIdx > 0) return url.Substring(0, qIdx);
                }
                else if (url.Contains("tiktok.com/@") && (url.Contains("/video/") || url.Contains("/photo/")))
                {
                    int qIdx = url.IndexOf('?');
                    if (qIdx > 0) return url.Substring(0, qIdx);
                }
            }
            catch { }
            return url;
        }

        private string DetectPlatformName(string url)
        {
            string lower = url.ToLower();
            if (lower.Contains("tiktok.com")) return "TikTok";
            if (lower.Contains("instagram.com")) return "Instagram";
            if (lower.Contains("facebook.com") || lower.Contains("fb.watch")) return "Facebook";
            if (lower.Contains("youtube.com") || lower.Contains("youtu.be")) return "YouTube";
            if (lower.Contains("x.com") || lower.Contains("twitter.com")) return "X_Twitter";
            return "OtherMedia";
        }

        private string SanitizeFolderName(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName)) return "";
            rawName = Regex.Replace(rawName, @"^\(\d+\)\s*", "");
            foreach (char c in Path.GetInvalidFileNameChars())
                rawName = rawName.Replace(c.ToString(), "");
            rawName = rawName.Trim().TrimEnd('.');
            string[] invalidNames = { "Reels", "Facebook", "Watch", "Video", "Videos", "Posts", "Photos", "Instagram", "YouTube", "TikTok", "当前播放", "Unknown", "主页", "Home" };
            if (invalidNames.Contains(rawName, StringComparer.OrdinalIgnoreCase) || Regex.IsMatch(rawName, @"^\d+$"))
                return "";
            return rawName;
        }

        private string BuildAndEnsureTargetDirectory(string targetUrl, string accountName)
        {
            string platformFolder = DetectPlatformName(targetUrl);
            string cleanUser = SanitizeFolderName(accountName);
            if (string.IsNullOrWhiteSpace(cleanUser)) cleanUser = "Unknown_User";
            string dateFolder = DateTime.Now.ToString("yyyy-MM-dd");

            string finalFolder = Path.Combine(downloadDir, platformFolder, cleanUser, dateFolder);
            if (!Directory.Exists(finalFolder))
            {
                Directory.CreateDirectory(finalFolder);
            }
            return finalFolder;
        }

        private static bool IsSocialPostUrl(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
            string host = uri.Host.ToLowerInvariant();
            string path = uri.AbsolutePath.ToLowerInvariant();
            if (host.Contains("instagram.com")) return path.StartsWith("/p/") || path.StartsWith("/reel/") || path.StartsWith("/reels/") || path.StartsWith("/tv/");
            if (host.Contains("facebook.com") || host.Contains("fb.watch"))
                return path.StartsWith("/share/") || path.Contains("/posts/") || path.Contains("/permalink") || path.StartsWith("/photo") || path.Contains("/videos/") || path.StartsWith("/watch") || path.StartsWith("/reel/") || path.Contains("/story.php");
            if (host == "x.com" || host.EndsWith(".x.com") || host.Contains("twitter.com")) return path.Contains("/status/");
            if (host.Contains("tiktok.com")) return path.Contains("/video/") || path.Contains("/photo/") || path.StartsWith("/@");
            if (host.Contains("youtube.com") || host == "youtu.be") return path == "/watch" || path.StartsWith("/shorts/") || path.StartsWith("/playlist/");
            return false;
        }

        private static bool IsDirectImageTask(string url, string mediaType)
        {
            if (IsSocialPostUrl(url)) return false;
            bool explicitlySingle = mediaType.Equals("单张原图", StringComparison.OrdinalIgnoreCase) || mediaType.Equals("Single Image", StringComparison.OrdinalIgnoreCase);
            if (!explicitlySingle || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
            string path = uri.AbsolutePath.ToLowerInvariant();
            return path.EndsWith(".jpg") || path.EndsWith(".jpeg") || path.EndsWith(".png") || path.EndsWith(".webp") || path.EndsWith(".gif") || path.EndsWith(".avif") ||
                   uri.Host.Contains("fbcdn.net") || uri.Host.Contains("cdninstagram.com") || uri.Host.Contains("twimg.com") || uri.Host.Contains("tiktokcdn.com");
        }

        private async Task StartCheckedTasksAsync()
        {
            if (isDownloading) return;
            isDownloading = true;
            btnStartChecked.Enabled = false;
            btnPauseStop.Enabled = true;

            downloadCts?.Dispose();
            downloadCts = new CancellationTokenSource();
            var token = downloadCts.Token;

            int successCount = 0;
            int failCount = 0;
            bool wasPaused = false;

            try
            {

                // 运行与“一键更新”必须指向同一份 exe（Tools\），否则更新后仍在运行旧版本
                string ytdlpPath = YtDlpExePath;
                string galleryPath = GalleryDlExePath;
                int mode = cmbEngineMode.SelectedIndex;
                while (!token.IsCancellationRequested)
                {
                    ListViewItem? item = null;
                    foreach (ListViewItem it in listTasks.Items)
                    {
                        if (it.Checked) { item = it; break; }
                    }
                    if (item == null) break;
                    currentTaskItem = item;
                    // 每个任务开始前重新导出浏览器当前登录 cookie（FB/IG/X 没有登录态只能拿到首图或首个视频）
                    // 每个任务一个独立临时文件（仅含五大平台域名）；导出失败不沿用任何旧文件
                    CleanupTaskCookieFile();
                    if (exportCookieCallback != null)
                    {
                        string ckPath = Path.Combine(Path.GetTempPath(), $"geobrowser_ck_{Guid.NewGuid():N}.txt");
                        try { await exportCookieCallback(ckPath); } catch { }
                        if (File.Exists(ckPath)) taskCookieFile = ckPath;
                        else AppendLog(Lang.T("[警告] 浏览器 Cookie 导出失败，本次任务将不带登录态。", "[Warn] Cookie export failed; this task runs without login cookies."));
                    }

                    var accountSub = item.SubItems[1];
                    var urlSub = item.SubItems[2];
                    var statusSub = item.SubItems[3];
                    var typeSub = item.SubItems[4];

                    string rawTargetUrl = urlSub.Text;
                    string targetUrl = await ResolveShortUrlAsync(rawTargetUrl, token);
                    // 若链接带有 set=pcb.xxx / set=a.xxx / set=gm.xxx，剥离单张 fbid 锚点，强制拉取整套相册
                    if (targetUrl.Contains("facebook.com/photo") && targetUrl.Contains("set="))
                    {
                        var setMatch = Regex.Match(targetUrl, @"[?&]set=(pcb\.\d+|a\.\d+|gm\.\d+)");
                        if (setMatch.Success)
                        {
                            targetUrl = $"https://www.facebook.com/media/set/?set={setMatch.Groups[1].Value}";
                            if (item.ListView != null) urlSub.Text = targetUrl;
                            AppendLog($"[链接优化] 已将单图锚点转换为整套相册链接 -> {targetUrl}");
                        }
                    }

                    if (targetUrl != rawTargetUrl && item.ListView != null)
                        urlSub.Text = targetUrl;

                    string accountName = accountSub.Text;
                    if (accountName == "Unknown" || string.IsNullOrWhiteSpace(accountName))
                    {
                        var (_, parsedAcc) = ParseTitleAndAccount("", targetUrl);
                        if (parsedAcc == "Unknown" && targetUrl.Contains("id="))
                        {
                            var idMatch = Regex.Match(targetUrl, @"[?&]id=(\d+)");
                            if (idMatch.Success) parsedAcc = "FB_" + idMatch.Groups[1].Value;
                        }
                        if (parsedAcc != "Unknown")
                        {
                            accountName = parsedAcc;
                            if (item.ListView != null) accountSub.Text = accountName;
                        }
                    }

                    string exactSaveFolder = BuildAndEnsureTargetDirectory(targetUrl, accountName);

                    statusSub.Text = Lang.T("正在下载...", "Downloading...");
                    AppendLog(Lang.T($">>> 开始下载 [{accountName}] -> 保存至: {exactSaveFolder}", $">>> Downloading [{accountName}] -> {exactSaveFolder}"));

                    bool ok = false;
                    string lowerUrl = targetUrl.ToLower();

                    bool isDirectImage = IsDirectImageTask(targetUrl, typeSub.Text);
                    bool isYouTube = lowerUrl.Contains("youtube.com") || lowerUrl.Contains("youtu.be");
                    bool isInstagram = lowerUrl.Contains("instagram.com");
                    bool isFacebook = lowerUrl.Contains("facebook.com") || lowerUrl.Contains("fb.watch");
                    bool isX = lowerUrl.Contains("x.com") || lowerUrl.Contains("twitter.com");
                    bool isTikTok = lowerUrl.Contains("tiktok.com");
                    bool isTikTokPhoto = isTikTok && lowerUrl.Contains("/photo/");
                    bool isTikTokProfile = isTikTok && Regex.IsMatch(lowerUrl, @"tiktok\.com/@[^/?#]+/?$");
                    bool isSocialPostOrProfile = isInstagram || isX || isTikTokPhoto || isTikTokProfile ||
                        (isFacebook && (lowerUrl.Contains("/share/") || lowerUrl.Contains("/posts/") || lowerUrl.Contains("/permalink") ||
                         lowerUrl.Contains("/photo") || lowerUrl.Contains("story_fbid=") || typeSub.Text.Contains("图集") ||
                         typeSub.Text.Contains("帖子") || typeSub.Text.Contains("Gallery")));

                    if (isDirectImage)
                    {
                        AppendLog("[路由] 浏览器右键选中的独立图片，按单图下载。");
                        ok = await DownloadDirectImageAsync(targetUrl, exactSaveFolder, token);
                    }
                    else if (mode == 1)
                    {
                        ok = await RunYtDlpAsync(ytdlpPath, targetUrl, exactSaveFolder, token);
                    }
                    else if (mode == 2)
                    {
                        ok = await RunGalleryDlAsync(galleryPath, targetUrl, exactSaveFolder, token);
                    }
                    else if (isTikTokProfile)
                    {
                        AppendLog("[智能分流] TikTok 博主主页：双引擎联合抓取全部视频与图集...");
                        bool okYt = await RunYtDlpAsync(ytdlpPath, targetUrl, exactSaveFolder, token);
                        bool okGl = !token.IsCancellationRequested && await RunGalleryDlAsync(galleryPath, targetUrl, exactSaveFolder, token);
                        ok = okYt || okGl;
                    }
                    else if (isSocialPostOrProfile)
                    {
                        AppendLog(Lang.T("[智能分流] 整帖/图集优先使用 gallery-dl 解析全部媒体...", "[Smart Route] gallery-dl extracting full post/gallery..."));
                        ok = await RunGalleryDlAsync(galleryPath, targetUrl, exactSaveFolder, token);

                        if (!token.IsCancellationRequested && (isInstagram || isFacebook || isTikTok))
                        {
                            // gallery-dl 可能只成功保存帖子的部分媒体；“有文件”不代表整帖完整。
                            // 对支持的社交帖始终再让 yt-dlp 扫描一次，补齐视频/轮播条目。
                            AppendLog("[补全检查] gallery-dl 结束后继续扫描整帖媒体，避免部分成功被误判为完整...");
                            bool okYt = await RunYtDlpAsync(ytdlpPath, targetUrl, exactSaveFolder, token);
                            ok = ok || okYt;
                        }
                        if (!token.IsCancellationRequested && isX)
                        {
                            // X 的 syndication token 可能随 JS 数值转换细节变化；即使 gallery-dl 有结果，
                            // 仍运行直连接口和 yt-dlp，尽可能补齐图片与视频。
                            AppendLog("[补全检查] 继续调用 X/Twitter 接口及 yt-dlp 扫描整条推文...");
                            bool okDirect = await DownloadXTwitterMediaDirectAsync(targetUrl, exactSaveFolder, token);
                            bool okYt = !token.IsCancellationRequested && await RunYtDlpAsync(ytdlpPath, targetUrl, exactSaveFolder, token);
                            ok = ok || okDirect || okYt;
                        }
                    }
                    else
                    {
                        AppendLog(Lang.T("[智能分流] 视频链接优先使用 yt-dlp...", "[Smart Route] Using yt-dlp for video media..."));
                        ok = await RunYtDlpAsync(ytdlpPath, targetUrl, exactSaveFolder, token);
                        if (!ok && !token.IsCancellationRequested && !isYouTube)
                        {
                            AppendLog("[兜底] yt-dlp 未成功，尝试 gallery-dl 解析帖子媒体...");
                            ok = await RunGalleryDlAsync(galleryPath, targetUrl, exactSaveFolder, token);
                        }
                    }

                    CleanupTaskCookieFile();   // 阅后即焚：本任务引擎都已结束，删除临时 cookie

                    if (token.IsCancellationRequested)
                    {
                        wasPaused = true;
                        if (item.ListView != null)
                        {
                            statusSub.Text = Lang.T("已暂停 ⏸", "Paused ⏸");
                        }
                        AppendLog(Lang.T("[已暂停] 下载队列已中断，点击“开始/继续下载”可继续未完成任务。", "[Paused] Download paused. Click Start/Resume to continue."));
                        break;
                    }

                    if (item.ListView != null)
                    {
                        statusSub.Text = ok ? Lang.T("下载完成 ✅", "Completed ✅") : Lang.T("下载失败 ❌", "Failed ❌");
                        item.Checked = false;
                    }

                    if (ok)
                    {
                        successCount++;
                        RecordDownloadHistory(item.Text, accountName, targetUrl, typeSub.Text, exactSaveFolder);

                        bool hasMore = listTasks.Items.Cast<ListViewItem>().Any(it => it.Checked);
                        if (hasMore && !token.IsCancellationRequested)
                        {
                            int delaySec = Random.Shared.Next(4, 8);
                            AppendLog(Lang.T($"[防限流] 等待 {delaySec} 秒后处理下一条...", $"[Rate-Limit] Waiting {delaySec}s for next item..."));
                            try { await Task.Delay(delaySec * 1000, token); } catch (OperationCanceledException) { wasPaused = true; break; }
                        }
                    }
                    else
                    {
                        failCount++;
                    }
                }
            }
            finally
            {
                CleanupTaskCookieFile();
                currentTaskItem = null;
                isDownloading = false;
                btnStartChecked.Enabled = true;
                btnPauseStop.Enabled = false;
                if (!wasPaused && (successCount + failCount > 0))
                {
                    OnAllTasksFinished?.Invoke(successCount, failCount);
                }
            }
        }

        private async Task<bool> DownloadDirectImageAsync(string imageUrl, string exactSaveFolder, CancellationToken token)
        {
            try
            {
                var handler = ProxyHelper.CreateHandler(proxyUrl);
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
                client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", NetPolicy.DownloaderUserAgent);
                byte[] bytes = await client.GetByteArrayAsync(imageUrl, token);

                string ext = ".jpg";
                if (imageUrl.ToLower().Contains(".png")) ext = ".png";
                else if (imageUrl.ToLower().Contains(".webp")) ext = ".webp";
                string fileName = $"Image_{DateTime.Now:HHmmss_fff}{ext}";
                string fullPath = Path.Combine(exactSaveFolder, fileName);
                await File.WriteAllBytesAsync(fullPath, bytes, token);
                AppendLog("[成功] 单张原图已归档至: " + fullPath);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                AppendLog("[图片下载失败] " + ex.Message);
                return false;
            }
        }

        // 与 JavaScript Number.toString(36) 对齐：寻找最短的 36 进制表示，
        // 其值落在该 double 的 IEEE-754 舍入区间内，再执行原 JS 的零/小数点删除。
        private static string BuildSyndicationToken(long id)
        {
            double value = ((double)id / 1e15) * Math.PI;
            if (!double.IsFinite(value) || value <= 0) return "";

            var x = ExactPositiveDouble(value);
            var prev = ExactPositiveDouble(Math.BitDecrement(value));
            var next = ExactPositiveDouble(Math.BitIncrement(value));

            BigInteger lowN = x.N * prev.D + prev.N * x.D;
            BigInteger lowD = x.D * prev.D * 2;
            BigInteger highN = x.N * next.D + next.N * x.D;
            BigInteger highD = x.D * next.D * 2;
            bool includeBoundary = (BitConverter.DoubleToInt64Bits(value) & 1L) == 0;

            for (int digits = 0; digits <= 64; digits++)
            {
                BigInteger scale = BigInteger.Pow(36, digits);

                BigInteger lowScaledN = lowN * scale;
                BigInteger low = BigInteger.DivRem(lowScaledN, lowD, out BigInteger lowRem);
                if (!lowRem.IsZero || !includeBoundary) low++;

                BigInteger highScaledN = highN * scale;
                BigInteger high = BigInteger.DivRem(highScaledN, highD, out BigInteger highRem);
                if (highRem.IsZero && !includeBoundary) high--;

                if (low > high) continue;

                BigInteger xScaledN = x.N * scale;
                BigInteger candidate = BigInteger.DivRem(xScaledN, x.D, out BigInteger xRem);
                int cmp = (xRem * 2).CompareTo(x.D);
                if (cmp > 0 || (cmp == 0 && !candidate.IsEven)) candidate++;

                if (candidate < low) candidate = low;
                if (candidate > high) candidate = high;

                BigInteger integerPart = BigInteger.DivRem(candidate, scale, out BigInteger fractionalPart);
                string token = ToBase36(integerPart);
                if (digits > 0)
                {
                    string fraction = ToBase36(fractionalPart).PadLeft(digits, '0').TrimEnd('0');
                    if (fraction.Length > 0) token += "." + fraction;
                }

                token = token.Replace(".", "").Replace("0", "");
                return token.Length == 0 ? "1" : token;
            }

            return "";
        }

        private static (BigInteger N, BigInteger D) ExactPositiveDouble(double value)
        {
            ulong bits = unchecked((ulong)BitConverter.DoubleToInt64Bits(value));
            int exponentBits = (int)((bits >> 52) & 0x7FF);
            ulong fractionBits = bits & 0x000FFFFFFFFFFFFFUL;
            BigInteger mantissa;
            int exponent;
            if (exponentBits == 0)
            {
                mantissa = fractionBits;
                exponent = -1022 - 52;
            }
            else
            {
                mantissa = (1UL << 52) | fractionBits;
                exponent = exponentBits - 1023 - 52;
            }

            return exponent >= 0
                ? (mantissa << exponent, BigInteger.One)
                : (mantissa, BigInteger.One << -exponent);
        }

        private static string ToBase36(BigInteger value)
        {
            const string alphabet = "0123456789abcdefghijklmnopqrstuvwxyz";
            if (value.IsZero) return "0";
            var result = new StringBuilder();
            while (value > BigInteger.Zero)
            {
                value = BigInteger.DivRem(value, 36, out BigInteger remainder);
                result.Insert(0, alphabet[(int)remainder]);
            }
            return result.ToString();
        }

        private async Task<bool> DownloadXTwitterMediaDirectAsync(string tweetUrl, string exactSaveFolder, CancellationToken token)
        {
            try
            {
                var idMatch = Regex.Match(tweetUrl, @"/status/(\d+)");
                if (!idMatch.Success) return false;

                string tweetId = idMatch.Groups[1].Value;
                long idNum = long.Parse(tweetId);
                string synToken = BuildSyndicationToken(idNum);

                string apiUrl = $"https://cdn.syndication.twimg.com/tweet-result?id={tweetId}&lang=en&token={synToken}";

                var handler = ProxyHelper.CreateHandler(proxyUrl);
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
                client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", NetPolicy.DownloaderUserAgent);
                client.DefaultRequestHeaders.Add("Referer", "https://platform.twitter.com/");

                string json = await client.GetStringAsync(apiUrl, token);
                using var doc = JsonDocument.Parse(json);

                var mediaDownloadList = new List<(string Url, string Ext)>();

                if (doc.RootElement.TryGetProperty("mediaDetails", out var mediaArr) && mediaArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in mediaArr.EnumerateArray())
                    {
                        string mType = item.TryGetProperty("type", out var tp) ? (tp.GetString() ?? "") : "";
                        if (mType.Equals("photo", StringComparison.OrdinalIgnoreCase))
                        {
                            if (item.TryGetProperty("media_url_https", out var urlProp))
                            {
                                string? rawImg = urlProp.GetString();
                                if (!string.IsNullOrEmpty(rawImg))
                                {
                                    string origImg = rawImg.Contains("?") ? rawImg + "&name=orig" : rawImg + "?name=orig";
                                    string ext = origImg.Contains(".png", StringComparison.OrdinalIgnoreCase) ? ".png" : ".jpg";
                                    if (!mediaDownloadList.Any(x => x.Url == origImg))
                                        mediaDownloadList.Add((origImg, ext));
                                }
                            }
                        }
                        else if (mType.Equals("video", StringComparison.OrdinalIgnoreCase) || mType.Equals("animated_gif", StringComparison.OrdinalIgnoreCase))
                        {
                            if (item.TryGetProperty("video_info", out var vInfo) &&
                                vInfo.TryGetProperty("variants", out var variants) &&
                                variants.ValueKind == JsonValueKind.Array)
                            {
                                string bestMp4 = "";
                                long bestBitrate = -1;
                                foreach (var v in variants.EnumerateArray())
                                {
                                    string cType = v.TryGetProperty("content_type", out var ct) ? (ct.GetString() ?? "") : "";
                                    if (cType == "video/mp4" && v.TryGetProperty("url", out var vUrlProp))
                                    {
                                        long br = v.TryGetProperty("bitrate", out var brProp) ? brProp.GetInt64() : 0;
                                        if (br >= bestBitrate)
                                        {
                                            bestBitrate = br;
                                            bestMp4 = vUrlProp.GetString() ?? "";
                                        }
                                    }
                                }
                                if (!string.IsNullOrEmpty(bestMp4) && !mediaDownloadList.Any(x => x.Url == bestMp4))
                                    mediaDownloadList.Add((bestMp4, ".mp4"));
                            }
                        }
                    }
                }

                if (mediaDownloadList.Count == 0)
                {
                    AppendLog("[提示] 接口未返回公开媒体（若为敏感/受限推文，请确保已在浏览器中登录 X 账号）。");
                    return false;
                }

                int savedCount = 0;
                for (int i = 0; i < mediaDownloadList.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var (mUrl, ext) = mediaDownloadList[i];
                    string fileName = $"X_{tweetId}_{i + 1}{ext}";
                    string fullPath = Path.Combine(exactSaveFolder, fileName);
                    await DownloadToFileAsync(client, mUrl, fullPath, token);   // 流式落盘，视频不再整个进内存
                    savedCount++;
                    AppendLog($"[成功] 已保存推文媒体 ({savedCount}/{mediaDownloadList.Count}): {fileName}");
                }

                return savedCount > 0;
            }
            catch (OperationCanceledException) { return false; }
            catch (Exception ex)
            {
                AppendLog("[X/Twitter 媒体提取异常] " + ex.Message);
                return false;
            }
        }

        private async Task<bool> RunYtDlpAsync(string exePath, string url, string exactSaveFolder, CancellationToken token)
        {
            if (!File.Exists(exePath)) { AppendLog("[Error] Missing yt-dlp.exe"); return false; }

            string ffmpegDir = ToolsDir.TrimEnd('\\');
            string targetFolder = exactSaveFolder;
            string outputTpl = "%(title).45s_%(id)s.%(ext)s";

            if (exactSaveFolder.Contains("Unknown_User"))
            {
                string platformDir = Path.Combine(downloadDir, DetectPlatformName(url));
                string dateStr = DateTime.Now.ToString("yyyy-MM-dd");
                targetFolder = platformDir;
                outputTpl = $"%(uploader,channel,uploader_id|Unknown_User)s/{dateStr}/%(title).45s_%(id)s.%(ext)s";
            }

            bool explicitPlaylist = false;
            try
            {
                var parsedUrl = new Uri(url);
                string listId = System.Web.HttpUtility.ParseQueryString(parsedUrl.Query)["list"] ?? "";
                explicitPlaylist = !string.IsNullOrWhiteSpace(listId) && !listId.StartsWith("RD", StringComparison.OrdinalIgnoreCase);
            }
            catch { }

            // IG / FB / X / TikTok 的多视频帖在 yt-dlp 里是 playlist，--no-playlist 只会下第一个
            bool isSocialPost = Regex.IsMatch(url, @"instagram\.com|facebook\.com|fb\.watch|x\.com|twitter\.com|tiktok\.com", RegexOptions.IgnoreCase);
            string playlistArg = (explicitPlaylist || isSocialPost) ? "--yes-playlist" : "--no-playlist";

            string args = $"--ignore-config --no-warnings {playlistArg} -N 4 --windows-filenames --ffmpeg-location \"{ffmpegDir}\" -P \"{targetFolder}\" -S \"res,vcodec:h264,ext:mp4:m4a\" --merge-output-format mp4 -o \"{outputTpl}\"";
            args += $" --user-agent \"{NetPolicy.DownloaderUserAgent}\"";
            // SOCKS 代理下 ffmpeg 无法走代理拉 HLS 分片：改由 yt-dlp 原生下载器（走 --proxy）拉分片，再交给 ffmpeg 合并
            if (!string.IsNullOrEmpty(proxyUrl) && proxyUrl.StartsWith("socks", StringComparison.OrdinalIgnoreCase))
                args += " --hls-prefer-native";

            string? cookieFile = taskCookieFile;
            if (cookieFile != null && File.Exists(cookieFile)) args += $" --cookies \"{cookieFile}\"";

            if (!string.IsNullOrEmpty(proxyUrl))
                args += $" --proxy \"{NetPolicy.ToCliProxy(proxyUrl)}\"";
            args += $" \"{url}\"";

            DateTime startUtc = DateTime.UtcNow.AddSeconds(-2);
            bool exitOk = await RunProcessAsync(exePath, args, token);
            if (token.IsCancellationRequested) return false;

            // yt-dlp 对混合帖（图+视频）里的图片条目会报错退出 1，但视频可能已下载成功：以实际新增文件为准
            int added = NetPolicy.CountNewFiles(targetFolder, startUtc);
            AppendLog(Lang.T($"[校验] yt-dlp 本次新增文件 {added} 个", $"[Check] yt-dlp added {added} file(s)"));
            return added > 0 || exitOk;
        }

        // 排错时改成 true，可看到 gallery-dl 的完整调试日志（urllib3 等）；平时关闭，日志更干净
        private const bool GalleryDlVerbose = false;

        private async Task<bool> RunGalleryDlAsync(string exePath, string url, string exactSaveFolder, CancellationToken token)
        {
            if (!File.Exists(exePath)) { AppendLog("[错误] 缺少 gallery-dl.exe"); return false; }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string configPath = Path.Combine(baseDir, "gallery-dl.conf");
            string targetFolder = exactSaveFolder;
            string[] dirPattern = Array.Empty<string>();

            if (exactSaveFolder.Contains("Unknown_User"))
            {
                targetFolder = Path.Combine(downloadDir, DetectPlatformName(url));
                string dateStr = DateTime.Now.ToString("yyyy-MM-dd");
                dirPattern = new[] { "{username|author[name]|uploader|Unknown_User}", dateStr };
            }

            // 不再使用全局 archive：被 archive 跳过会“退出码 0 但一个文件都没下”，造成误报成功
            var configObj = new
            {
                extractor = new Dictionary<string, object>
                {
                    { "directory", dirPattern },
                    { "sleep-request", new[] { 2.5, 5.0 } },
                    { "retries", 3 },
                    { "user-agent", NetPolicy.DownloaderUserAgent },
                    {
                        "facebook", new Dictionary<string, object>
                        {
                            { "videos", true },
                            { "author-followups", true }
                        }
                    },
                    {
                        "twitter", new Dictionary<string, object>
                        {
                            { "cards", true },
                            { "conversations", false },
                            { "pinned", false },
                            { "quoted", false },
                            { "replies", false },
                            { "retweets", false },
                            { "videos", true },
                            { "logout", false }
                        }
                    }
                },
                downloader = new Dictionary<string, object>
                {
                    { "retries", 3 }
                },
                output = new Dictionary<string, object>
                {
                    { "ffmpeg", FfmpegExePath },
                    { "stdout", "utf-8" },
                    { "stderr", "utf-8" }
                }
            };

            string jsonConfig = JsonSerializer.Serialize(configObj, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(configPath, jsonConfig, new UTF8Encoding(false), token);

            // --config-ignore：不读默认位置的配置文件（日志里同一个 conf 被读了两遍），只用上面生成的这一份
            string args = $"{(GalleryDlVerbose ? "--verbose " : "")}--config-ignore --config \"{configPath}\" -d \"{targetFolder}\"";

            string? cookieFile = taskCookieFile;
            if (cookieFile != null && File.Exists(cookieFile)) args += $" --cookies \"{cookieFile}\"";

            if (!string.IsNullOrEmpty(proxyUrl))
                args += $" --proxy \"{NetPolicy.ToCliProxy(proxyUrl)}\"";
            args += $" \"{url}\"";

            DateTime startUtc = DateTime.UtcNow.AddSeconds(-2);
            bool exitOk = await RunProcessAsync(exePath, args, token);
            if (token.IsCancellationRequested) return false;

            int added = NetPolicy.CountNewFiles(targetFolder, startUtc);
            int skipped = Volatile.Read(ref skippedLineCount);
            AppendLog(Lang.T($"[校验] gallery-dl 本次新增文件 {added} 个，已存在被跳过 {skipped} 个",
                             $"[Check] gallery-dl added {added} file(s), skipped existing {skipped}"));
            // 有新文件即算成功（含“退出码非 0 的部分成功”）；
            // 没有新文件时，只有“退出码 0 且 gallery-dl 明确输出了 # 跳过行”才算成功（内容早已下载过）。
            // 其余情况（退出码 0 但什么都没抓到）判失败，让后续引擎接手。
            return added > 0 || (exitOk && skipped > 0);
        }

        private void CleanupTaskCookieFile()
        {
            string? p = taskCookieFile;
            taskCookieFile = null;
            if (p == null) return;
            try { if (File.Exists(p)) File.Delete(p); } catch { }
        }

        private Task<bool> RunProcessAsync(string exePath, string args, CancellationToken token)
        {
            return Task.Run(() =>
            {
                if (token.IsCancellationRequested) return false;
                try
                {
                    // 示例：在构建 ProcessStartInfo 时
                    var psi = new ProcessStartInfo
                    {
                        FileName = exePath,
                        Arguments = args,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                        StandardOutputEncoding = Encoding.UTF8,
                        StandardErrorEncoding = Encoding.UTF8
                    };

                    // 将 Tools 目录置于子进程 PATH 最前方，使 yt-dlp 自动识别 ffmpeg / ffprobe / deno
                    string currentPath = Environment.GetEnvironmentVariable("PATH") ?? "";
                    psi.Environment["PATH"] = ToolsDir + Path.PathSeparator + currentPath;
                    psi.Environment["PYTHONUTF8"] = "1";
                    psi.Environment["PYTHONIOENCODING"] = "utf-8";

                    // 独立模式：清空继承来的代理变量，只认命令行 --proxy；本地模式：沿用系统代理
                    NetPolicy.PrepareChildProcess(psi, proxyUrl);

                    using var proc = new Process { StartInfo = psi };
                    lock (procLock) { currentProcess = proc; }

                    using var reg = token.Register(() =>
                    {
                        try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
                    });

                    Volatile.Write(ref skippedLineCount, 0);
                    proc.OutputDataReceived += (s, e) =>
                    {
                        if (!string.IsNullOrWhiteSpace(e.Data))
                        {
                            if (e.Data.StartsWith("# ", StringComparison.Ordinal)) Interlocked.Increment(ref skippedLineCount);
                            var pm = YtDlpProgressRegex.Match(e.Data);
                            if (pm.Success && e.Data.Contains(" ETA "))
                            {
                                // 下载进行中的进度行：只刷新列表状态列，不刷屏日志
                                var progressItem = currentTaskItem;
                                string pct = pm.Groups[1].Value;
                                if (progressItem != null && IsHandleCreated && !IsDisposed)
                                {
                                    try
                                    {
                                        BeginInvoke(new Action(() =>
                                        {
                                            if (progressItem.ListView != null && progressItem.SubItems.Count > 3)
                                                progressItem.SubItems[3].Text = Lang.T($"下载中 {pct}%", $"Downloading {pct}%");
                                        }));
                                    }
                                    catch { }
                                }
                                return;
                            }
                            AppendLog(e.Data);
                        }
                    };
                    proc.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data) && !token.IsCancellationRequested) AppendLog(Lang.T("[状态] ", "[Info] ") + e.Data); };
                    proc.Start();
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();
                    proc.WaitForExit();

                    lock (procLock) { currentProcess = null; }

                    if (token.IsCancellationRequested) return false;

                    if (proc.ExitCode == 0)
                    {
                        AppendLog(Lang.T("[完成] 任务处理已全部结束！", "[Done] Process completed!"));
                        return true;
                    }
                    return false;
                }
                catch (Exception ex)
                {
                    lock (procLock) { currentProcess = null; }
                    if (!token.IsCancellationRequested)
                        AppendLog(Lang.T("[异常] ", "[Exception] ") + ex.Message);
                    return false;
                }
            }, token);
        }

        private void RecordDownloadHistory(string title, string account, string url, string mediaType, string saveFolder)
        {
            lock (historyLock)
            {
                try
                {
                    var list = LoadDownloadHistory();
                    list.Insert(0, new DownloadHistoryItem
                    {
                        Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                        Platform = DetectPlatformName(url),
                        Account = account,
                        Title = title,
                        Url = url,
                        MediaType = mediaType,
                        SaveFolder = saveFolder
                    });

                    if (list.Count > 2000) list = list.Take(2000).ToList();

                    string json = JsonSerializer.Serialize(list, new JsonSerializerOptions
                    {
                        WriteIndented = true,
                        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                    });
                    File.WriteAllText(historyFilePath, json, new UTF8Encoding(false));
                }
                catch { }
            }
        }

        private List<DownloadHistoryItem> LoadDownloadHistory()
        {
            lock (historyLock)
            {
                try
                {
                    if (!File.Exists(historyFilePath)) return new List<DownloadHistoryItem>();
                    string json = File.ReadAllText(historyFilePath, Encoding.UTF8);
                    return JsonSerializer.Deserialize<List<DownloadHistoryItem>>(json) ?? new List<DownloadHistoryItem>();
                }
                catch
                {
                    return new List<DownloadHistoryItem>();
                }
            }
        }

        private void ShowDownloadHistoryDialog()
        {
            var history = LoadDownloadHistory();
            Form dlg = new Form
            {
                Text = Lang.T($"📜 已下载历史记录 (共 {history.Count} 条)", $"📜 Download History ({history.Count} items)"),
                Size = new Size(1060, 620),
                StartPosition = FormStartPosition.CenterParent,
                Icon = this.Icon
            };

            Panel topPanel = new Panel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(6), BackColor = Color.FromArgb(245, 247, 250) };
            TextBox txtSearch = new TextBox { Width = 260, Dock = DockStyle.Left, Font = new Font("Segoe UI", 9.5f), PlaceholderText = Lang.T("搜索博主名 / 标题 / 链接...", "Search account / title / URL...") };
            Button btnOpenSelFolder = new Button { Text = Lang.T("📂 打开所在文件夹", "📂 Open Folder"), Width = 135, Dock = DockStyle.Left };
            Button btnReDownload = new Button { Text = Lang.T("🔄 重新加入下载列表", "🔄 Re-queue Selected"), Width = 150, Dock = DockStyle.Left, BackColor = Color.FromArgb(0, 120, 215), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            Button btnClearHistory = new Button { Text = Lang.T("🗑️ 清空历史", "🗑️ Clear History"), Width = 105, Dock = DockStyle.Right, BackColor = Color.FromArgb(220, 53, 69), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };

            ListView lvHistory = new ListView
            {
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 9f)
            };
            lvHistory.Columns.Add(Lang.T("下载时间", "Time"), 140);
            lvHistory.Columns.Add(Lang.T("平台", "Platform"), 85);
            lvHistory.Columns.Add(Lang.T("博主/账号", "Account"), 135);
            lvHistory.Columns.Add(Lang.T("标题摘要", "Title"), 240);
            lvHistory.Columns.Add(Lang.T("类型", "Type"), 105);
            lvHistory.Columns.Add(Lang.T("原始链接", "URL"), 320);

            void BindData(string keyword = "")
            {
                lvHistory.Items.Clear();
                var filtered = string.IsNullOrWhiteSpace(keyword)
                    ? history
                    : history.Where(h =>
                        h.Account.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                        h.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                        h.Url.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                        h.Platform.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToList();

                foreach (var h in filtered)
                {
                    var row = new ListViewItem(h.Time);
                    row.SubItems.Add(h.Platform);
                    row.SubItems.Add(h.Account);
                    row.SubItems.Add(h.Title);
                    row.SubItems.Add(h.MediaType);
                    row.SubItems.Add(h.Url);
                    row.Tag = h;
                    lvHistory.Items.Add(row);
                }
            }

            BindData();

            txtSearch.TextChanged += (s, e) => BindData(txtSearch.Text.Trim());

            btnOpenSelFolder.Click += (s, e) =>
            {
                if (lvHistory.SelectedItems.Count == 0) return;
                if (lvHistory.SelectedItems[0].Tag is DownloadHistoryItem item)
                {
                    string dir = Directory.Exists(item.SaveFolder) ? item.SaveFolder : downloadDir;
                    Process.Start("explorer.exe", dir);
                }
            };

            btnReDownload.Click += (s, e) =>
            {
                int added = 0;
                foreach (ListViewItem sel in lvHistory.SelectedItems)
                {
                    if (sel.Tag is DownloadHistoryItem item)
                    {
                        string displayTitle = item.Account != "Unknown" ? $"[{item.Account}] {item.Title}" : item.Title;
                        AddItemToList(displayTitle, item.Url, item.MediaType, true);
                        added++;
                    }
                }
                if (added > 0)
                {
                    AppendLog(Lang.T($"[历史恢复] 已将 {added} 条历史记录重新加入下载列表。", $"[History] Re-added {added} items to queue."));
                    dlg.Close();
                }
            };

            btnClearHistory.Click += (s, e) =>
            {
                if (MessageBox.Show(Lang.T("确定要清空所有下载历史记录吗？（不会删除已下载的本地文件）", "Clear all download history? (Local files won't be deleted)"), "Confirm", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    lock (historyLock)
                    {
                        if (File.Exists(historyFilePath)) File.Delete(historyFilePath);
                    }
                    history.Clear();
                    BindData();
                }
            };

            lvHistory.DoubleClick += (s, e) => btnOpenSelFolder.PerformClick();

            topPanel.Controls.Add(btnClearHistory);
            topPanel.Controls.Add(btnReDownload);
            topPanel.Controls.Add(btnOpenSelFolder);
            topPanel.Controls.Add(txtSearch);

            dlg.Controls.Add(lvHistory);
            dlg.Controls.Add(topPanel);
            dlg.ShowDialog(this);
        }

        private void AppendLog(string text)
        {
            if (txtLog.IsDisposed) return;
            // 自动遮罩日志中任何协议里的 user:pass@ 凭据
            text = Regex.Replace(text, @"(?<=[a-zA-Z0-9+.-]+://)[^/\s@]+:[^/\s@]+(?=@)", "***:***");
            if (txtLog.InvokeRequired)
            {
                txtLog.Invoke(new Action(() => AppendLog(text)));
                return;
            }
            // ... 保持原有代码不变
            // 日志框只保留最近一段，避免文本无限增长
            if (txtLog.TextLength > 24000)
            {
                string t = txtLog.Text;
                int cut = t.IndexOf('\n', t.Length - 12000);
                txtLog.Text = cut >= 0 ? t.Substring(cut + 1) : t.Substring(t.Length - 12000);
            }
            txtLog.AppendText(text + Environment.NewLine);
        }
    }
}