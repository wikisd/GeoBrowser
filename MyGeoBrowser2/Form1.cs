using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Globalization;
using System.Text;
using System.Text.Json;



namespace MyGeoBrowser2
{
    public partial class Form1 : Form
    {
        private TabControl tabControl;
        private TextBox urlBox;
        private CheckBox chkUseProxy;
        private ComboBox cmbProxyType;
        private ComboBox cmbNetMode;
        private TextBox txtProxyAddress;
        private Label lblStatus;

        private CoreWebView2Environment? sharedEnv;
        private double currentLat = 34.0522;
        private double currentLon = -118.2437;
        private string currentTimezone = "America/Los_Angeles";
        // 出口位置必须由“浏览器内核自己”测得后才允许任何导航；未测得前 currentLat/Lon/Timezone 只是占位值
        private bool exitLocationReady;
        // 记录“已成功注入定位覆盖”的 WebView：只有它们才允许 Geolocation 权限（防止覆盖失败时泄露真实定位）
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CoreWebView2, object> geoApplied = new();
        private static readonly object GeoMarker = new();
        private bool restarting;


        private string configFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "proxy_config.txt");
        private string downloadFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Downloads");
        private DownloadManagerForm? downloadForm;
        // 启动时锁定的网络策略：浏览器 / 下载器 / IP 检测 / 翻译 全部只读它，界面下拉框只代表“待保存的设置”
        private NetPolicy activePolicy = null!;

        public Form1()
        {
            // 必须放在最前面：早于任何 Lang.T 调用，避免启动阶段的翻译请求绕过所选代理模式
            activePolicy = NetPolicy.LoadFromConfig(configFilePath);
            Lang.SetProxy(activePolicy.ProxyUrl);

            this.Text = Lang.T("Geo Browser - 全能媒体下载版 (INS / FB / YT / X / TK)", "Geo Browser - Media Downloader Edition (INS / FB / YT / X / TK)");

            Rectangle workArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1600, 900);
            int initWidth = Math.Max(1280, (int)(workArea.Width * 0.88));
            int initHeight = Math.Max(780, (int)(workArea.Height * 0.88));

            this.MinimumSize = new Size(1100, 680);
            this.Size = new Size(initWidth, initHeight);
            this.StartPosition = FormStartPosition.CenterScreen;

            Icon? exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (exeIcon != null) this.Icon = exeIcon;
            if (!Directory.Exists(downloadFolder)) Directory.CreateDirectory(downloadFolder);
            ToolTip tip = new ToolTip { AutoPopDelay = 8000, InitialDelay = 300, ReshowDelay = 200 };

            // 1. 第一排：核心导航与下载栏（高频操作，始终显示）
            Panel navBar = new Panel { Dock = DockStyle.Top, Height = 38, BackColor = Color.FromArgb(245, 245, 245), Padding = new Padding(4, 3, 4, 3) };

            Button btnBack = new Button { Text = "←", Width = 30, Dock = DockStyle.Left };
            Button btnRefresh = new Button { Text = "↻", Width = 30, Dock = DockStyle.Left };
            Button btnNewTab = new Button { Text = Lang.T("+ 新标签", "+ New Tab"), Width = 76, Dock = DockStyle.Left };
            Button btnCloseOthers = new Button { Text = Lang.T("关其他页", "Close Others"), Width = 78, Dock = DockStyle.Left };

            Button btnGo = new Button { Text = Lang.T("前往", "Go"), Width = 46, Dock = DockStyle.Right };
            Button btnToggleBar = new Button { Text = "▲", Width = 28, Dock = DockStyle.Right, FlatStyle = FlatStyle.Flat };
            tip.SetToolTip(btnToggleBar, Lang.T("展开/收起代理与设置栏", "Show/Hide Proxy & Settings Bar"));

            Button btnDownloadMgr = new Button { Text = Lang.T("下载管理/更新", "Downloads / Update"), Width = 122, Dock = DockStyle.Right, BackColor = Color.FromArgb(40, 167, 69), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            Button btnScrapeClean = new Button { Text = Lang.T("⚡ 抓本页列表", "⚡ Extract Page"), Width = 108, Dock = DockStyle.Right, BackColor = Color.FromArgb(23, 162, 184), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            Button btnDownloadCurrent = new Button { Text = Lang.T("下载当前视频", "Download Video"), Width = 108, Dock = DockStyle.Right, BackColor = Color.FromArgb(255, 140, 0), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            Button btnIns = new Button { Text = "INS", Width = 38, Dock = DockStyle.Right };
            Button btnFb = new Button { Text = "FB", Width = 34, Dock = DockStyle.Right };
            Button btnYt = new Button { Text = "YT", Width = 34, Dock = DockStyle.Right };
            Button btnX = new Button { Text = "X", Width = 30, Dock = DockStyle.Right };
            Button btnTk = new Button { Text = "TK", Width = 34, Dock = DockStyle.Right };
            Button btnCheck = new Button { Text = Lang.T("检测", "Check"), Width = 48, Dock = DockStyle.Right };

            urlBox = new TextBox { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 10.5f) };

            btnBack.Click += (s, e) => { var wv = GetActiveWebView(); if (wv != null && wv.CanGoBack) wv.GoBack(); };
            btnRefresh.Click += (s, e) => GetActiveWebView()?.Reload();
            btnNewTab.Click += async (s, e) => await AddNewTabAsync("https://google.com");
            btnCloseOthers.Click += (s, e) => CloseOtherTabs();
            btnGo.Click += (s, e) => NavigateActiveTab(urlBox.Text);
            urlBox.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    string target = urlBox.Text.Trim();
                    if (!target.StartsWith("http://") && !target.StartsWith("https://"))
                        target = "https://" + target;

                    var wv = GetActiveWebView();
                    if (wv?.CoreWebView2 != null)
                    {
                        wv.CoreWebView2.Navigate(target);
                    }
                }
            };
            btnIns.Click += async (s, e) => await AddNewTabAsync("https://instagram.com");
            btnFb.Click += async (s, e) => await AddNewTabAsync("https://facebook.com");
            btnYt.Click += async (s, e) => await AddNewTabAsync("https://youtube.com");
            btnX.Click += async (s, e) => await AddNewTabAsync("https://x.com");
            btnTk.Click += async (s, e) => await AddNewTabAsync("https://tiktok.com");
            btnCheck.Click += async (s, e) => await AddNewTabAsync("https://whoer.net");

            btnDownloadCurrent.Click += async (s, e) =>
            {
                var wv = GetActiveWebView();
                if (wv?.Source == null) return;
                string url = wv.Source.ToString();
                if (url.Contains("google.com") || url.Contains("whoer.net"))
                {
                    lblStatus.Text = Lang.T("当前页面不是音视频或帖子页面，请先打开具体视频或帖子。", "Current page is not a media/post page.");
                    return;
                }

                // 清理 X / TikTok / IG 的追踪查询参数与放大后缀
                url = System.Text.RegularExpressions.Regex.Replace(url, @"(/status/\d+)(?:/(?:video|photo)/\d+)?(?:\?.*)?$", "$1");
                if (url.Contains("tiktok.com/@") && (url.Contains("/video/") || url.Contains("/photo/")))
                    url = url.Split('?')[0];
                if (url.Contains("instagram.com/") && (url.Contains("/p/") || url.Contains("/reel/")))
                    url = url.Split('?')[0];

                var meta = await ExtractCurrentPageMetaAsync(url, Lang.T("当前页媒体", "Current Page Media"), Lang.T("全量帖子/主页", "Full Post/Profile"));
                await TriggerSingleDownloadAsync(meta.title, url, meta.mediaType, true);
            };

            btnScrapeClean.Click += async (s, e) => await OpenAndScrapeCleanAsync();
            btnDownloadMgr.Click += (s, e) => OpenDownloadManagerWindow();

            navBar.Controls.Add(urlBox);
            navBar.Controls.Add(btnGo);
            navBar.Controls.Add(btnToggleBar);
            navBar.Controls.Add(btnDownloadMgr);
            navBar.Controls.Add(btnScrapeClean);
            navBar.Controls.Add(btnDownloadCurrent);
            navBar.Controls.Add(btnCheck);
            navBar.Controls.Add(btnTk);
            navBar.Controls.Add(btnX);
            navBar.Controls.Add(btnYt);
            navBar.Controls.Add(btnFb);
            navBar.Controls.Add(btnIns);
            navBar.Controls.Add(btnCloseOthers);
            navBar.Controls.Add(btnNewTab);
            navBar.Controls.Add(btnRefresh);
            navBar.Controls.Add(btnBack);

            // 2. 第二排：自适应自动换行设置栏（窗口变窄时自动折行，绝不被裁切）
            FlowLayoutPanel proxyBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                BackColor = Color.FromArgb(232, 240, 254),
                Padding = new Padding(6, 3, 6, 3)
            };

            btnToggleBar.Click += (s, e) =>
            {
                proxyBar.Visible = !proxyBar.Visible;
                btnToggleBar.Text = proxyBar.Visible ? "▲" : "▼";
            };

            cmbNetMode = new ComboBox
            {
                Width = 175,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                Margin = new Padding(2, 3, 4, 2)
            };
            cmbNetMode.Items.Add(Lang.T("🌐 本地 / 透明代理模式", "🌐 Local / Transparent Proxy"));
            cmbNetMode.Items.Add(Lang.T("🔌 独立 SOCKS5 模式", "🔌 Independent SOCKS5 Mode"));
            cmbNetMode.SelectedIndex = 0;

            cmbNetMode.SelectedIndexChanged += (s, e) =>
            {
                bool isSocksMode = (cmbNetMode.SelectedIndex == 1);
                chkUseProxy.Checked = isSocksMode;
                cmbProxyType.Enabled = isSocksMode;
                txtProxyAddress.Enabled = isSocksMode;
                if (IsHandleCreated)
                    lblStatus.Text = Lang.T(
                        $"已选择新模式（尚未生效）。当前仍运行在【{activePolicy.ModeText}】，点击“保存代理并重启”后才会切换。",
                        $"New mode selected (not active yet). Still running in [{activePolicy.ModeText}]. Click Save & Restart to switch.");
            };

            chkUseProxy = new CheckBox { Visible = false };
            cmbProxyType = new ComboBox { Width = 78, DropDownStyle = ComboBoxStyle.DropDownList, Font = new Font("Segoe UI", 9f), Margin = new Padding(2, 3, 2, 2) };
            cmbProxyType.Items.Add("socks5");
            cmbProxyType.Items.Add("http");
            cmbProxyType.SelectedIndex = 0;

            txtProxyAddress = new TextBox { Width = 148, Font = new Font("Segoe UI", 9.5f), PlaceholderText = Lang.T("例如 192.168.1.1:7890", "e.g. 192.168.1.1:7890"), Margin = new Padding(2, 3, 2, 2) };
            Button btnSaveRestart = new Button { Text = Lang.T("保存代理并重启", "Save & Restart"), AutoSize = true, Height = 26, BackColor = Color.FromArgb(0, 120, 215), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(2, 2, 2, 2) };
            Button btnSyncLocation = new Button { Text = Lang.T("🔄 同步当前IP定位", "🔄 Sync IP Location"), AutoSize = true, Height = 26, BackColor = Color.FromArgb(255, 111, 0), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(2, 2, 2, 2) };
            Button btnSettings = new Button { Text = Lang.T("⚙️ 默认主页设置", "⚙️ Startup Page"), AutoSize = true, Height = 26, BackColor = Color.FromArgb(90, 98, 104), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(2, 2, 2, 2) };

            // 修复：补全缺失的三个按钮点击事件
            btnSaveRestart.Click += (s, e) =>
            {
                var pending = NetPolicy.Create((NetMode)cmbNetMode.SelectedIndex, cmbProxyType.SelectedItem?.ToString(), txtProxyAddress.Text);
                if (!pending.IsValid)
                {
                    MessageBox.Show(this, pending.Error, Lang.T("代理设置无效", "Invalid proxy settings"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                SaveProxyConfig();
                RestartSafelyAsync();
            };
            btnSyncLocation.Click += async (s, e) => await RefreshLocationForAllTabsAsync();
            btnSettings.Click += (s, e) => OpenHomeSettingsDialog();

            tip.SetToolTip(btnSaveRestart, Lang.T("修改代理地址或协议后点击此按钮重启生效", "Click to save proxy settings and restart"));
            tip.SetToolTip(btnSyncLocation, Lang.T("切换VPN节点后点击此按钮同步最新IP经纬度与时区", "Click after switching VPN node to sync GPS & Timezone"));

            ComboBox cmbUiLang = new ComboBox { Width = 142, DropDownStyle = ComboBoxStyle.DropDownList, Font = new Font("Segoe UI", 9f), Margin = new Padding(2, 3, 2, 2) };
            foreach (var item in Lang.SupportedLanguages)
            {
                cmbUiLang.Items.Add(item.DisplayName);
            }
            int curLangIdx = Lang.SupportedLanguages.FindIndex(x => x.Code == Lang.CurrentLang);
            cmbUiLang.SelectedIndex = curLangIdx >= 0 ? curLangIdx : 0;
            cmbUiLang.SelectedIndexChanged += (s, e) =>
            {
                int idx = cmbUiLang.SelectedIndex;
                if (idx >= 0 && idx < Lang.SupportedLanguages.Count)
                {
                    string selectedCode = Lang.SupportedLanguages[idx].Code;
                    if (selectedCode != Lang.CurrentLang)
                    {
                        Lang.SetLanguage(selectedCode);
                        RestartSafelyAsync();
                    }
                }
            };

            Button btnTestProxy = new Button { Text = Lang.T("🔍 测代理", "🔍 Test Proxy"), AutoSize = true, Height = 26, BackColor = Color.FromArgb(32, 134, 108), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(2, 2, 2, 2) };
            Button btnTranslate = new Button { Text = Lang.T("译 翻译网页", "译 Translate"), AutoSize = true, Height = 26, BackColor = Color.FromArgb(13, 110, 253), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(2, 2, 2, 2) };

            btnTestProxy.Click += async (s, e) =>
            {
                string pUrl = GetCurrentProxyUrl();   // 本地模式为空串：走系统代理 / 透明网关，同样可以测试
                lblStatus.Text = Lang.T("正在测试代理连通性、IP归属地及浏览器内核时间...", "Testing proxy, IP location & browser timezone...");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var res = await GetCurrentIpLocationAsync(pUrl);
                sw.Stop();

                if (res.isConnected)
                {
                    string browserTz = "未初始化";
                    string browserTime = "未初始化";
                    var wv = GetActiveWebView();
                    if (wv?.CoreWebView2 != null)
                    {
                        try
                        {
                            string tzRaw = await wv.CoreWebView2.ExecuteScriptAsync("Intl.DateTimeFormat().resolvedOptions().timeZone");
                            browserTz = JsonSerializer.Deserialize<string>(tzRaw) ?? "未知";
                            string timeRaw = await wv.CoreWebView2.ExecuteScriptAsync("new Date().toLocaleString('en-US', { hour12: false })");
                            browserTime = JsonSerializer.Deserialize<string>(timeRaw) ?? "未知";
                        }
                        catch { }
                    }

                    string sysTz = TimeZoneInfo.Local.Id;
                    string sysTime = DateTime.Now.ToString("yyyy/M/d HH:mm:ss");
                    bool isLeak = browserTz.Contains("Shanghai") || browserTz.Contains("Beijing") || browserTz.Contains("Taipei") || browserTz.Contains("Hong_Kong") || browserTz.Contains("Chongqing") ||
                                  (browserTz != "未初始化" && browserTz != "未知" && browserTz != currentTimezone);

                    string checkFlag = isLeak
                        ? Lang.T("⚠️ 警告：检测到浏览器仍在使用国内时区，请点击“同步当前IP定位”！", "⚠️ Warning: Local timezone detected! Click 'Sync IP Location'!")
                        : Lang.T("✅ 隔离正常：浏览器时间已完全跟随代理目标时区，未泄露本机时间。", "✅ Isolated: Browser time matches target timezone.");

                    string msg = Lang.T(
                        $"✅ 代理连接成功！（耗时：{sw.ElapsedMilliseconds} ms）\n" +
                        $"━━━━━━━━━━━━━━━━━━━━━━\n" +
                        $"🌐 代理出口信息：{res.statusMsg}\n" +
                        $"📍 IP 对应目标时区：{res.timezone}\n" +
                        $"🧭 浏览器内核生效时区：{browserTz}\n" +
                        $"🕒 浏览器内核当前时间：{browserTime}\n" +
                        $"💻 电脑本地系统时间：{sysTime} ({sysTz})\n" +
                        $"━━━━━━━━━━━━━━━━━━━━━━\n" +
                        $"{checkFlag}",
                        $"✅ Proxy Connected! ({sw.ElapsedMilliseconds} ms)\n" +
                        $"━━━━━━━━━━━━━━━━━━━━━━\n" +
                        $"🌐 Exit Info: {res.statusMsg}\n" +
                        $"📍 Target IP Timezone: {res.timezone}\n" +
                        $"🧭 Browser Active TZ: {browserTz}\n" +
                        $"🕒 Browser Local Time: {browserTime}\n" +
                        $"💻 Host PC System Time: {sysTime} ({sysTz})\n" +
                        $"━━━━━━━━━━━━━━━━━━━━━━\n" +
                        $"{checkFlag}"
                    );
                    MessageBox.Show(msg, "Proxy & Timezone Check", MessageBoxButtons.OK, isLeak ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                }
                else
                {
                    MessageBox.Show(Lang.T($"❌ 代理连接失败！请检查软路由 IP 和端口是否正确。\n详情：{res.statusMsg}", $"❌ Proxy Connection Failed!\nDetail: {res.statusMsg}"), "Proxy Test", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            btnTranslate.Click += async (s, e) =>
            {
                var wv = GetActiveWebView();
                if (wv?.CoreWebView2 == null) return;

                btnTranslate.Enabled = false;
                lblStatus.Text = Lang.T("⏳ 正在翻译当前网页正文...", "⏳ Translating page content...");

                try
                {
                    string extractJs = @"
                        (() => {
                            window.__geoTransNodes = [];
                            const texts = [];
                            const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT, null, false);
                            let node;
                            while ((node = walker.nextNode())) {
                                const parent = node.parentElement;
                                if (!parent) continue;
                                const tag = parent.tagName;
                                if (tag === 'SCRIPT' || tag === 'STYLE' || tag === 'NOSCRIPT' || tag === 'TEXTAREA' || tag === 'INPUT') continue;
                                const trimmed = (node.nodeValue || '').trim();
                                if (trimmed.length >= 3 && !/^[\d\s.,KMBkmb\p{P}\p{S}]+$/u.test(trimmed)) {
                                    window.__geoTransNodes.push(node);
                                    texts.push(trimmed.replace(/\s+/g, ' '));
                                    if (texts.length >= 100) break;
                                }
                            }
                            return JSON.stringify(texts);
                        })()
                    ";

                    string rawJson = await wv.CoreWebView2.ExecuteScriptAsync(extractJs);
                    string unescaped = JsonSerializer.Deserialize<string>(rawJson) ?? "[]";
                    var textList = JsonSerializer.Deserialize<List<string>>(unescaped);

                    if (textList == null || textList.Count == 0)
                    {
                        lblStatus.Text = Lang.T("当前页面未检测到可翻译的正文内容。", "No translatable text found.");
                        return;
                    }

                    string targetLang = Lang.CurrentLang;
                    var translatedAll = new List<string>(textList);
                    int batchSize = 25;

                    for (int i = 0; i < textList.Count; i += batchSize)
                    {
                        var batch = textList.Skip(i).Take(batchSize).ToList();
                        var sb = new StringBuilder();
                        for (int j = 0; j < batch.Count; j++)
                        {
                            sb.AppendLine($"[{i + j}] {batch[j]}");
                        }

                        string? transBlock = await Lang.TranslateTextAsync(sb.ToString(), targetLang, "auto");
                        if (!string.IsNullOrWhiteSpace(transBlock))
                        {
                            var lines = transBlock.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                            foreach (var line in lines)
                            {
                                var m = System.Text.RegularExpressions.Regex.Match(line.Trim(), @"^\[(\d+)\]\s*(.+)$");
                                if (m.Success && int.TryParse(m.Groups[1].Value, out int idx) && idx >= 0 && idx < translatedAll.Count)
                                {
                                    translatedAll[idx] = m.Groups[2].Value.Trim();
                                }
                            }
                        }
                    }

                    string resultJson = JsonSerializer.Serialize(translatedAll);
                    string applyJs = $@"
                        (() => {{
                            const trans = {resultJson};
                            const nodes = window.__geoTransNodes || [];
                            for (let i = 0; i < Math.min(nodes.length, trans.length); i++) {{
                                if (nodes[i] && trans[i]) {{
                                    nodes[i].nodeValue = trans[i];
                                }}
                            }}
                            return nodes.length;
                        }})()
                    ";
                    await wv.CoreWebView2.ExecuteScriptAsync(applyJs);
                    lblStatus.Text = Lang.T($"✅ 网页翻译完成（已原位替换 {translatedAll.Count} 处文本）", $"✅ Translated {translatedAll.Count} text blocks");
                }
                catch (Exception ex)
                {
                    lblStatus.Text = Lang.T("网页翻译异常: ", "Translate error: ") + ex.Message;
                }
                finally
                {
                    btnTranslate.Enabled = true;
                }
            };

            proxyBar.Controls.Add(cmbNetMode);
            proxyBar.Controls.Add(chkUseProxy);
            proxyBar.Controls.Add(cmbProxyType);
            proxyBar.Controls.Add(txtProxyAddress);
            proxyBar.Controls.Add(btnSaveRestart);
            proxyBar.Controls.Add(btnSyncLocation);
            proxyBar.Controls.Add(btnSettings);
            proxyBar.Controls.Add(cmbUiLang);
            proxyBar.Controls.Add(btnTestProxy);
            proxyBar.Controls.Add(btnTranslate);

            Label lblTip = new Label
            {
                Text = Lang.T("💡 提示：填写代理后点“保存代理并重启”生效；切换节点后点“同步当前IP定位”更新时区。", "💡 Tip: Click 'Save & Restart' to apply proxy & IP timezone; click 'Sync IP Location' after switching nodes."),
                AutoSize = true,
                ForeColor = Color.FromArgb(85, 95, 110),
                Font = new Font("Segoe UI", 8.5f),
                Margin = new Padding(6, 7, 2, 2)
            };

            proxyBar.Controls.Add(lblTip);
            Panel bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 26, BackColor = Color.FromArgb(240, 240, 240), Padding = new Padding(8, 4, 8, 4) };
            lblStatus = new Label { Text = Lang.T("正在初始化浏览器与检测代理...", "Initializing browser and checking proxy..."), Dock = DockStyle.Fill, ForeColor = Color.DarkSlateGray, Font = new Font("Segoe UI", 9f) };
            bottomBar.Controls.Add(lblStatus);

            tabControl = new TabControl
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 9.5f),
                DrawMode = TabDrawMode.OwnerDrawFixed,
                SizeMode = TabSizeMode.Fixed,
                ItemSize = new Size(185, 28)
            };

            tabControl.DrawItem += (s, e) =>
            {
                if (e.Index < 0 || e.Index >= tabControl.TabPages.Count) return;
                TabPage page = tabControl.TabPages.Cast<TabPage>().ElementAt(e.Index);
                Rectangle rect = e.Bounds;
                bool isSelected = (e.Index == tabControl.SelectedIndex);

                using Brush bgBrush = new SolidBrush(isSelected ? Color.White : Color.FromArgb(230, 230, 230));
                e.Graphics.FillRectangle(bgBrush, rect);

                Rectangle textRect = new Rectangle(rect.X + 6, rect.Y + 5, rect.Width - 28, rect.Height - 6);
                TextRenderer.DrawText(e.Graphics, page.Text, tabControl.Font, textRect, Color.Black, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);

                Rectangle closeRect = new Rectangle(rect.Right - 22, rect.Top + 5, 16, 16);
                using Brush closeBrush = new SolidBrush(Color.Crimson);
                using Font closeFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
                e.Graphics.DrawString("×", closeFont, closeBrush, closeRect.X + 1, closeRect.Y - 2);
            };

            tabControl.MouseDown += (s, e) =>
            {
                for (int i = 0; i < tabControl.TabPages.Count; i++)
                {
                    Rectangle rect = tabControl.GetTabRect(i);
                    Rectangle closeRect = new Rectangle(rect.Right - 24, rect.Top + 3, 20, 22);
                    if (closeRect.Contains(e.Location) || (e.Button == MouseButtons.Middle && rect.Contains(e.Location)))
                    {
                        CloseTabAt(i);
                        break;
                    }
                }
            };

            tabControl.SelectedIndexChanged += async (s, e) =>
            {
                var activeWv = GetActiveWebView();
                if (activeWv?.Source != null)
                    urlBox.Text = activeWv.Source.ToString();

                // 唤醒当前标签页，休眠其他后台标签页以释放 CPU 和显存
                foreach (TabPage page in tabControl.TabPages)
                {
                    var wv = page.Tag as WebView2;
                    if (wv?.CoreWebView2 == null) continue;

                    if (page == tabControl.SelectedTab)
                    {
                        SetMemoryTargetLow(wv.CoreWebView2, false);
                        wv.CoreWebView2.Resume();
                    }
                    else
                    {
                        SetMemoryTargetLow(wv.CoreWebView2, true);
                        if (!wv.CoreWebView2.IsSuspended)
                        {
                            try { await wv.CoreWebView2.TrySuspendAsync(); } catch { }
                        }
                    }
                }
            };

            this.Controls.Add(tabControl);
            this.Controls.Add(bottomBar);
            this.Controls.Add(proxyBar);
            this.Controls.Add(navBar);

            LoadProxyConfig();
            this.Load += Form1_Load;
        }

        /// <summary>运行期使用的代理地址：只读启动时锁定的策略，不再读界面控件。本地模式恒为空串。</summary>
        private string GetCurrentProxyUrl() => activePolicy.ProxyUrl;
        // 只导出五大平台（及其媒体 CDN）的 cookie；按域名边界匹配，避免 x.com 误匹配 box.com
        private static readonly string[] AllowedCookieDomains =
        {
            "youtube.com", "youtu.be", "googlevideo.com", "ytimg.com",
            "instagram.com", "cdninstagram.com",
            "facebook.com", "fbcdn.net", "fbsbx.com",
            "x.com", "twitter.com", "twimg.com",
            "tiktok.com", "tiktokcdn.com", "tiktokv.com", "byteoversea.com", "ibytedtos.com", "musical.ly"
        };

        private static bool IsTargetPlatformDomain(string cookieDomain)
        {
            string host = (cookieDomain ?? "").TrimStart('.').ToLowerInvariant();
            foreach (string allowed in AllowedCookieDomains)
                if (host == allowed || host.EndsWith("." + allowed, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>把当前浏览器 Profile 里五大平台的 cookie 导出为 Netscape 格式到 cookiePath（每个下载任务一个独立临时文件）。失败时不留文件。</summary>
        private async Task ExportCookiesToFileAsync(string cookiePath)
        {
            try
            {
                var wv = GetActiveWebView();
                if (wv?.CoreWebView2 == null) return;
                // 传入空字符串获取全量 Cookie 再按域名过滤，防止子域 (cdninstagram / fbcdn / twimg) 鉴权丢失
                var cookies = await wv.CoreWebView2.CookieManager.GetCookiesAsync("");
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("# Netscape HTTP Cookie File");
                int kept = 0;
                foreach (var c in cookies)
                {
                    if (!IsTargetPlatformDomain(c.Domain)) continue;
                    // 保留原始域名：带前导点 = 域 cookie（flag TRUE）；不带 = host-only（flag FALSE），两者必须严格对应
                    string domain = c.Domain;
                    string flag = domain.StartsWith(".") ? "TRUE" : "FALSE";
                    string path = string.IsNullOrEmpty(c.Path) ? "/" : c.Path;
                    string secure = c.IsSecure ? "TRUE" : "FALSE";
                    long expires = (c.IsSession || c.Expires.Year < 1970) ? DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds() : new DateTimeOffset(c.Expires).ToUnixTimeSeconds();
                    sb.AppendLine($"{domain}\t{flag}\t{path}\t{secure}\t{expires}\t{c.Name}\t{c.Value}");
                    kept++;
                }
                if (kept == 0)
                {
                    try { if (File.Exists(cookiePath)) File.Delete(cookiePath); } catch { }
                    lblStatus.Text = Lang.T("当前浏览器没有匹配平台的登录 Cookie，将尝试公开媒体下载。", "No platform cookies found; attempting public media download.");
                    return;
                }
                await File.WriteAllTextAsync(cookiePath, sb.ToString());
            }
            catch
            {
                try { if (File.Exists(cookiePath)) File.Delete(cookiePath); } catch { }
            }
        }
        // 👉 粘贴在这里（EnsureDownloadForm 的正上方）
        private async Task ClearTempCacheKeepLoginAsync()
        {
            var wv = GetActiveWebView();
            if (wv?.CoreWebView2?.Profile == null) return;

            try
            {
                var kinds = CoreWebView2BrowsingDataKinds.DiskCache |
                            CoreWebView2BrowsingDataKinds.CacheStorage;
                await wv.CoreWebView2.Profile.ClearBrowsingDataAsync(kinds);
                lblStatus.Text = Lang.T("✅ 已自动清理网页临时缓存（账号登录状态已保留）", "✅ Temp cache cleared (Login kept)");
            }
            catch { }
        }

        private void EnsureDownloadForm()
        {
            if (downloadForm == null || downloadForm.IsDisposed)
            {
                downloadForm = new DownloadManagerForm(
                    downloadFolder,
                    GetCurrentProxyUrl(),
                    ScrapeCleanItemsFromActiveTabAsync,
                    path => ExportCookiesToFileAsync(path)
                );
                downloadForm.OnAllTasksFinished += (okCount, failCount) =>
                {
                    string summary = Lang.T(
                        $"队列全部执行完毕（成功 {okCount} 项，失败 {failCount} 项）",
                        $"Queue finished (Succeeded: {okCount}, Failed: {failCount})"
                    );
                    if (this.InvokeRequired)
                    {
                        this.Invoke(new Action(async () =>
                        {
                            ShowBottomRightToast(summary, failCount == 0);
                            await ClearTempCacheKeepLoginAsync();
                        }));
                    }
                    else
                    {
                        ShowBottomRightToast(summary, failCount == 0);
                        _ = ClearTempCacheKeepLoginAsync();
                    }
                };
            }
            downloadForm.UpdateProxy(GetCurrentProxyUrl());
        }
        private void OpenDownloadManagerWindow()
        {
            EnsureDownloadForm();
            downloadForm!.Show();
            downloadForm.WindowState = FormWindowState.Normal;
            downloadForm.BringToFront();
        }

        private async Task<(string title, string mediaType)> ExtractCurrentPageMetaAsync(string url, string defaultTitle, string defaultType)
        {
            var wv = GetActiveWebView();
            if (wv?.CoreWebView2 == null) return (defaultTitle, defaultType);

            string js = @"
(() => {
    const host = location.hostname.toLowerCase();
    const results = [];
    const seenUrls = new Set();

    const cleanText = (s, max = 42) => (s || '').replace(/\s+/g, ' ').trim().slice(0, max);
    const stripQuery = (u) => { try { const url = new URL(u, location.origin); return url.origin + url.pathname; } catch { return u; } };

    // 通用：从标准个人主页 URL 提取真实账号 ID（完全不依赖界面文字语言）
    const extractAccountFromHref = (href) => {
        if (!href) return '';
        try {
            const u = new URL(href, location.origin);
            const p = u.pathname;
            // TikTok / YouTube / X 通用 @handle
            const atMatch = p.match(/^\/@([A-Za-z0-9._-]+)/);
            if (atMatch) return atMatch[1];

            // YouTube 频道 ID
            const ytMatch = p.match(/^\/(channel|c|user)\/([^\/]+)/);
            if (ytMatch) return ytMatch[2];

            // Instagram / X 单段路径用户名校验（排除系统保留路径）
            const segs = p.split('/').filter(Boolean);
            const sysRoutes = new Set([
                'p', 'reel', 'reels', 'stories', 'explore', 'direct', 'accounts', 'audio', 'tags', 'locations',
                'watch', 'video', 'videos', 'photo', 'photos', 'posts', 'permalink', 'permalink.php', 'share',
                'groups', 'events', 'marketplace', 'gaming', 'bookmarks', 'saved', 'pages', 'profile.php',
                'home', 'notifications', 'messages', 'i', 'search', 'settings', 'compose', 'status',
                'shorts', 'feed', 'playlist', 'results', 'trending', 'subscriptions', 'library', 'history', 'foryou', 'following'
            ]);
            if (segs.length === 1 && !sysRoutes.has(segs[0].toLowerCase()) && /^[A-Za-z0-9._-]{2,40}$/.test(segs[0])) {
                return segs[0];
            }
            // Facebook profile.php?id=123456
            if (p.includes('profile.php') && u.searchParams.get('id')) {
                return 'FB_' + u.searchParams.get('id');
            }
        } catch {}
        return '';
    };

    // ==================== 1. Instagram ====================
    if (host.includes('instagram.com')) {
        const dialog = document.querySelector('div[role=""dialog""]');
        const scope = dialog || document;
        const anchors = Array.from(scope.querySelectorAll('a[href*=""/p/""], a[href*=""/reel/""], a[href*=""/reels/""]'));

        for (const a of anchors) {
            const rawHref = a.href || '';
            const m = rawHref.match(/https:\/\/www\.instagram\.com\/(?:[^\/]+\/)?(p|reel|reels)\/([A-Za-z0-9_-]+)/);
            if (!m) continue;
            const kind = m[1] === 'reels' ? 'reel' : m[1];
            const cleanUrl = `https://www.instagram.com/${kind}/${m[2]}/`;
            if (seenUrls.has(cleanUrl)) continue;
            seenUrls.add(cleanUrl);

            let author = '';
            // 优先从 URL 本身提取 /username/p/xxx
            const urlUser = rawHref.match(/instagram\.com\/([A-Za-z0-9._]+)\/(p|reel|reels)\//);
            if (urlUser && !['p', 'reel', 'reels'].includes(urlUser[1].toLowerCase())) author = urlUser[1];

            // 向上回溯卡片容器找合法单段账号链接
            let box = a.closest('article') || dialog || a.parentElement;
            for (let i = 0; i < 8 && box && !author; i++) {
                for (const link of box.querySelectorAll('a[href^=""/""]')) {
                    const acc = extractAccountFromHref(link.href);
                    if (acc) { author = acc; break; }
                }
                box = box.parentElement;
            }
            if (!author) author = extractAccountFromHref(location.href);

            const title = cleanText(a.querySelector('img')?.alt || a.innerText) || (kind === 'reel' ? 'IG Reel' : 'IG Post');
            results.push({ title: author ? `[${author}] ${title}` : title, url: cleanUrl, type: kind === 'reel' ? 'IG短视频' : 'IG图集/帖子' });
        }
    }

    // ==================== 2. Facebook ====================
    else if (host.includes('facebook.com')) {
        const seenSets = new Set();
        const cards = Array.from(document.querySelectorAll('div[role=""article""], div[data-pagelet*=""FeedUnit""]'));
        const targets = cards.length > 0 ? cards : [document.body];

        for (const card of targets) {
            const links = Array.from(card.querySelectorAll('a[href]'));
            let postUrl = '';
            let isVideo = false;

            // 1) 优先提取整组多图相册链接 (set=pcb.xxx / set=a.xxx)，确保一次下载全套多图
            for (const a of links) {
                const h = a.href || '';
                const setM = h.match(/set=(pcb\.\d+|a\.\d+)/);
                if (h.includes('/photo') && setM) {
                    if (seenSets.has(setM[1])) { postUrl = '__SKIP__'; break; }
                    seenSets.add(setM[1]);
                    postUrl = h;
                    break;
                }
            }
            if (postUrl === '__SKIP__') continue;

            // 2) 其次提取主帖或视频直链
            if (!postUrl) {
                for (const a of links) {
                    const h = a.href || '';
                    if (h.includes('/posts/') || h.includes('/permalink/')) { postUrl = stripQuery(h); break; }
                    if (h.includes('story_fbid=')) { postUrl = h; break; }
                    if (h.includes('/reel/') || h.includes('/videos/') || h.includes('/watch')) {
                        postUrl = h.includes('/watch') ? h : stripQuery(h);
                        isVideo = true;
                        break;
                    }
                }
            }
            // 3) 兜底单图链接
            if (!postUrl) {
                const singlePhoto = links.find(a => (a.href || '').includes('/photo') && (a.href || '').includes('fbid='));
                if (singlePhoto) postUrl = singlePhoto.href;
            }
            if (!postUrl || seenUrls.has(postUrl)) continue;
            seenUrls.add(postUrl);

            // 账号提取：完全基于 URL 结构，绝不读取界面文字
            let author = extractAccountFromHref(postUrl);
            if (!author) {
                for (const a of links) {
                    const h = a.href || '';
                    if (h.includes('/photo') || h.includes('/reel/') || h.includes('/posts/') || h.includes('/watch') || h.includes('/hashtag/')) continue;
                    const acc = extractAccountFromHref(h);
                    if (acc) { author = acc; break; }
                }
            }
            if (!author) author = extractAccountFromHref(location.href);

            const msgEl = card.querySelector('div[data-ad-preview=""message""], div[dir=""auto""]');
            const title = cleanText(msgEl?.innerText) || (isVideo ? 'FB Video' : 'FB Post');
            results.push({ title: author ? `[${author}] ${title}` : title, url: postUrl, type: isVideo ? 'FB视频' : 'FB图集/帖子' });
        }
    }

    // ==================== 3. X (Twitter) ====================
    else if (host.includes('x.com') || host.includes('twitter.com')) {
        const tweets = Array.from(document.querySelectorAll('article[data-testid=""tweet""]'));
        for (const tw of tweets) {
            const statusLink = Array.from(tw.querySelectorAll('a[href*=""/status/""]'))
                .map(a => a.href)
                .find(h => /\/[A-Za-z0-9_]+\/status\/\d+/.test(h));
            if (!statusLink) continue;

            const m = statusLink.match(/(https:\/\/(?:x|twitter)\.com\/([A-Za-z0-9_]+)\/status\/\d+)/);
            if (!m) continue;
            const cleanUrl = m[1];
            const author = m[2];
            if (seenUrls.has(cleanUrl)) continue;
            seenUrls.add(cleanUrl);

            const hasVideo = !!tw.querySelector('video, div[data-testid=""videoPlayer""]');
            const textEl = tw.querySelector('div[data-testid=""tweetText""]');
            const title = cleanText(textEl?.innerText) || (hasVideo ? 'X Video' : 'X Post');
            results.push({ title: `[${author}] ${title}`, url: cleanUrl, type: hasVideo ? 'X视频' : 'X图文' });
        }
    }

    // ==================== 4. TikTok ====================
    else if (host.includes('tiktok.com')) {
        const videoLinks = Array.from(document.querySelectorAll('a[href*=""/video/""], a[href*=""/photo/""]'));
        for (const a of videoLinks) {
            const m = (a.href || '').match(/(https:\/\/www\.tiktok\.com\/@([A-Za-z0-9._]+)\/(video|photo)\/\d+)/);
            if (!m) continue;
            const cleanUrl = m[1];
            const author = m[2];
            if (seenUrls.has(cleanUrl)) continue;
            seenUrls.add(cleanUrl);

            const title = cleanText(a.innerText || a.querySelector('img')?.alt) || 'TikTok Media';
            results.push({ title: `[${author}] ${title}`, url: cleanUrl, type: m[3] === 'photo' ? 'TK图集' : 'TK视频' });
        }
        // 兜底当前正在播放的全屏推荐流视频
        if (results.length === 0) {
            const curMatch = location.href.match(/(https:\/\/www\.tiktok\.com\/@([A-Za-z0-9._]+)\/(video|photo)\/\d+)/);
            if (curMatch) {
                results.push({ title: `[${curMatch[2]}] TikTok Current`, url: curMatch[1], type: 'TK视频' });
            }
        }
    }

    // ==================== 5. YouTube ====================
    else if (host.includes('youtube.com')) {
        // 优先当前播放页或 Shorts
        if (location.pathname === '/watch' && location.search.includes('v=')) {
            const vId = new URLSearchParams(location.search).get('v');
            const chLink = document.querySelector('#owner #channel-name a');
            const author = extractAccountFromHref(chLink?.href) || cleanText(chLink?.innerText, 28);
            const title = cleanText(document.querySelector('h1.ytd-watch-metadata')?.innerText) || 'YouTube Video';
            results.push({ title: author ? `[${author}] ${title}` : title, url: `https://www.youtube.com/watch?v=${vId}`, type: 'YT视频' });
        }
        const items = Array.from(document.querySelectorAll('a#video-title-link, a#video-title, a[href^=""/shorts/""]'));
        for (const a of items) {
            const h = a.href || '';
            let cleanUrl = '';
            let isShort = false;
            if (h.includes('/watch?v=')) {
                const vId = new URL(h).searchParams.get('v');
                if (vId) cleanUrl = `https://www.youtube.com/watch?v=${vId}`;
            } else if (h.includes('/shorts/')) {
                const sm = h.match(/\/shorts\/([A-Za-z0-9_-]+)/);
                if (sm) { cleanUrl = `https://www.youtube.com/shorts/${sm[1]}`; isShort = true; }
            }
            if (!cleanUrl || seenUrls.has(cleanUrl)) continue;
            seenUrls.add(cleanUrl);

            const card = a.closest('ytd-rich-item-renderer, ytd-video-renderer, ytd-reel-video-renderer');
            const chLink = card?.querySelector('a[href^=""/@""], a[href^=""/channel/""]');
            const author = extractAccountFromHref(chLink?.href);
            const title = cleanText(a.title || a.innerText) || (isShort ? 'YouTube Short' : 'YouTube Video');
            results.push({ title: author ? `[${author}] ${title}` : title, url: cleanUrl, type: isShort ? 'YT短视频' : 'YT视频' });
        }
    }

    return JSON.stringify(results);
})()
            ";

            try
            {
                string raw = await wv.CoreWebView2.ExecuteScriptAsync(js);
                string unescaped = JsonSerializer.Deserialize<string>(raw) ?? "[]";
                using var doc = JsonDocument.Parse(unescaped);
                if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                {
                    var first = doc.RootElement[0];
                    string title = first.TryGetProperty("title", out var tProp) ? (tProp.GetString() ?? "").Trim() : defaultTitle;
                    string type = first.TryGetProperty("type", out var typeProp) ? (typeProp.GetString() ?? "").Trim() : defaultType;
                    if (!string.IsNullOrWhiteSpace(title))
                        return (title, string.IsNullOrWhiteSpace(type) ? defaultType : type);
                }
            }
            catch { }
            return (defaultTitle, defaultType);
        }

        private async Task TriggerSingleDownloadAsync(string title, string url, string mediaType, bool showWindow)
        {
            try
            {
                EnsureDownloadForm();
                if (showWindow)
                {
                    downloadForm!.Show();
                    downloadForm.BringToFront();
                }
                await downloadForm!.AddSingleAndStartNow(title, url, mediaType);
                lblStatus.Text = Lang.T(
                    $"已加入后台静默下载：{title}（可点右上角“下载管理/更新”查看进度）",
                    $"Added to background queue: {title} (Click 'Downloads / Update' to view progress)"
                );
            }
            catch (Exception ex)
            {
                lblStatus.Text = Lang.T("添加下载任务失败：", "Failed to add download task: ") + ex.Message;
            }
        }

        private async Task OpenAndScrapeCleanAsync()
        {
            var wv = GetActiveWebView();
            string currentUrl = wv?.Source?.ToString() ?? "";
            EnsureDownloadForm();
            downloadForm!.Show();
            downloadForm.BringToFront();
            var items = await ScrapeCleanItemsFromActiveTabAsync();
            foreach (var item in items)
            {
                downloadForm!.AddItemToList(item.Title, item.Url, item.MediaType, true);
            }
        }

        private async Task<List<ScrapedMediaItem>> ScrapeCleanItemsFromActiveTabAsync()
        {
            var result = new List<ScrapedMediaItem>();
            var wv = GetActiveWebView();
            if (wv?.CoreWebView2 == null) return result;

            lblStatus.Text = Lang.T("⚡ 正在原地提取当前页面已加载的纯净帖子与账号信息...", "⚡ Extracting loaded posts & account names...");

            string expandOnlyJs = @"
                (() => {
                    document.querySelectorAll('div[role=""button""], span[role=""button""]').forEach(el => {
                        const t = (el.innerText || '').trim();
                        if (t === '查看更多' || t === 'See more' || t === '展开') {
                            try { el.click(); } catch {}
                        }
                    });
                })()
            ";
            try { await wv.CoreWebView2.ExecuteScriptAsync(expandOnlyJs); } catch { }

            string js = @"
                (() => {
                    const items = [];
                    const seen = new Set();
                    const host = location.hostname;
                    const cleanText = (str, len = 38) => (str || '').replace(/^\(\d+\)\s*/, '').replace(/\s+/g, ' ').trim().slice(0, len);
                    const stripQuery = (urlStr) => {
                        try { const u = new URL(urlStr); return u.origin + u.pathname; } catch { return urlStr; }
                    };
                    // 判断元素是否在屏幕可视区域内（用于锁定当前正在刷的视频）
                    const isInViewport = (el) => {
                        if (!el) return false;
                        const r = el.getBoundingClientRect();
                        return r.width > 0 && r.height > 0 && r.top < window.innerHeight * 0.85 && r.bottom > window.innerHeight * 0.15;
                    };

                    // ==================== 1. Facebook（新增 Reels 播放页博主精准提取与自动分类） ====================
                    if (host.includes('facebook.com')) {
                        const invalidTitles = new Set([
                            'Reels', 'Facebook', 'Watch', '视频', 'Videos', '帖子', 'Posts',
                            '照片', 'Photos', '主页', 'Home', '通知', 'Notifications',
                            '个人详情', 'Intro', '简介', 'About', '好友', 'Friends', '更多', 'More',
                            '关注', 'Follow', '已关注', 'Following', '点赞', 'Like', '评论', 'Comment', '分享', 'Share'
                        ]);
                        let pageHeaderAuthor = '';

                        // 1.1 如果是 Facebook Reels 独立播放页 (/reel/xxx)
                        if (location.pathname.includes('/reel/')) {
                            const curUrl = stripQuery(location.href);
                            let reelAuthor = '';
                            let reelDesc = '';

                            // 从当前正在屏幕中央播放的视频容器向上寻找博主链接与文案
                            const videos = Array.from(document.querySelectorAll('video')).filter(isInViewport);
                            const activeVideo = videos[0] || document.querySelector('video');
                            if (activeVideo) {
                                let container = activeVideo.parentElement;
                                for (let i = 0; i < 14 && container; i++) {
                                    // 寻找包含用户主页链接的 a 标签（排除 /reel/, /watch/, /hashtag/ 等）
                                    const userLinks = container.querySelectorAll('a[href*=""facebook.com/""], a[href^=""/""]');
                                    for (const a of userLinks) {
                                        const href = a.getAttribute('href') || '';
                                        if (href.includes('/reel/') || href.includes('/watch') || href.includes('/hashtag/') || href.includes('/groups/')) continue;
                                        const txt = cleanText(a.innerText, 30);
                                        if (txt && txt.length >= 2 && !invalidTitles.has(txt) && !/^\d+$/.test(txt)) {
                                            reelAuthor = txt;
                                            break;
                                        }
                                    }
                                    if (reelAuthor) {
                                        // 提取同容器下的视频描述文案
                                        const spans = container.querySelectorAll('span[dir=""auto""], div[dir=""auto""]');
                                        for (const sp of spans) {
                                            const t = cleanText(sp.innerText, 36);
                                            if (t && t.length >= 3 && t !== reelAuthor && !invalidTitles.has(t)) {
                                                reelDesc = t;
                                                break;
                                            }
                                        }
                                        break;
                                    }
                                    container = container.parentElement;
                                }
                            }

                            seen.add(curUrl);
                            const desc = reelDesc || 'FB Reels视频';
                            const label = reelAuthor ? `[${reelAuthor}] ${desc}` : desc;
                            items.push({ Title: label, Url: curUrl, MediaType: 'FB视频' });
                        }

                        // 1.2 常规主页/时间线博主标题提取
                        document.querySelectorAll('h1').forEach(el => {
                            if (pageHeaderAuthor) return;
                            const txt = cleanText(el.innerText, 30);
                            if (txt && !invalidTitles.has(txt) && !/^\d+$/.test(txt) && txt.length >= 2) {
                                pageHeaderAuthor = txt;
                            }
                        });
                        if (!pageHeaderAuthor && document.title) {
                            const titlePart = cleanText(document.title.split('|')[0].split('-')[0], 30);
                            if (titlePart && !invalidTitles.has(titlePart) && !/^\d+$/.test(titlePart)) {
                                pageHeaderAuthor = titlePart;
                            }
                        }

                        const isSidebarBlock = (el) => {
                            const box = el.closest('div[data-pagelet*=""ProfileTilesFeed""], div[data-pagelet*=""LeftRail""]');
                            if (box) return true;
                            let parent = el.parentElement;
                            for (let i = 0; i < 6 && parent; i++) {
                                const t = parent.innerText || '';
                                if ((t.includes('个人详情') || t.includes('Intro') || t.includes('查看所有照片') || t.includes('See all photos')) && parent.offsetWidth < 460) {
                                    return true;
                                }
                                parent = parent.parentElement;
                            }
                            return false;
                        };

                        if (location.href.includes('/posts/') || location.href.includes('/permalink/') || location.href.includes('story_fbid=') || location.href.includes('/share/p/') || location.href.includes('set=pcb.') || location.href.includes('set=a.')) {
                            const curUrl = (location.href.includes('story_fbid=') || location.href.includes('/share/p/') || location.href.includes('set=')) ? location.href : stripQuery(location.href);
                            if (!seen.has(curUrl)) {
                                seen.add(curUrl);
                                const isVid = curUrl.includes('/videos/');
                                items.push({ Title: pageHeaderAuthor ? `[${pageHeaderAuthor}] 当前整帖媒体` : '当前整帖媒体', Url: curUrl, MediaType: isVid ? 'FB视频' : 'FB图集/帖子' });
                            }
                        }

                        const mainArea = document.querySelector('[role=""main""]') || document;
                        const seenPcbSets = new Set();

                        const articles = mainArea.querySelectorAll('[role=""article""], div[data-pagelet*=""FeedUnit""], div[data-pagelet*=""ProfileTimeline""] > div');
                        articles.forEach(card => {
                            if (isSidebarBlock(card)) return;
                            if (card.innerText.includes('Sponsored') || card.innerText.includes('赞助内容')) return;

                            let postUrl = '';
                            let isVideo = false;
                            const links = card.querySelectorAll('a[href]');

for (const a of links) {
    const h = a.href || '';
    if (h.includes('/posts/') || h.includes('/permalink/')) { postUrl = stripQuery(h); break; }
    if (h.includes('story_fbid=')) { postUrl = h; break; }
}

if (!postUrl) {
    for (const a of links) {
        const h = a.href || '';
        const pcbMatch = h.match(/set=(pcb\.\d+|a\.\d+|gm\.\d+)/);
        if (h.includes('/photo') && pcbMatch) {
            if (seenPcbSets.has(pcbMatch[1])) { postUrl = '__SKIP__'; break; }
            seenPcbSets.add(pcbMatch[1]);
            postUrl = `https://www.facebook.com/media/set/?set=${pcbMatch[1]}`;
            break;
        }
    }
}

if (!postUrl) {
    for (const a of links) {
        const h = a.href || '';
        if (h.includes('/reel/') || h.includes('/videos/') || h.includes('/watch')) {
            postUrl = h.includes('/watch') ? h : stripQuery(h);
            isVideo = true;
            break;
        }
    }
}

if (!postUrl) {
    for (const a of links) {
        const h = a.href || '';
        if (h.includes('/photo')) { postUrl = h; break; }
    }
}
                            if (postUrl && postUrl !== '__SKIP__' && !seen.has(postUrl)) {
                                seen.add(postUrl);
                                let author = cleanText(card.querySelector('h2 a, h3 a, h4 a, strong span, strong')?.innerText, 26);
                                if (!author || invalidTitles.has(author) || /^\d+$/.test(author)) author = pageHeaderAuthor;

                                const msg = cleanText(card.querySelector('[data-ad-preview=""message""], [dir=""auto""]')?.innerText, 34);
                                const type = isVideo ? 'FB视频' : 'FB图集/帖子';
                                const desc = (msg && msg !== author && !invalidTitles.has(msg)) ? msg : type;
                                const label = (author && !/^\d+$/.test(author)) ? `[${author}] ${desc}` : desc;
                                items.push({ Title: label, Url: postUrl, MediaType: type });
                            }
                        });
                    }

                    // ==================== 2. Instagram（支持放大弹窗 div[role=""dialog""] 抓取） ====================
                    else if (host.includes('instagram.com')) {
                        const reservedIns = new Set(['p', 'reel', 'reels', 'explore', 'direct', 'stories', 'accounts', 'audio', 'tags', 'locations', 'popular']);
                        let pageUser = '';
                        const pathParts = location.pathname.split('/').filter(Boolean);
                        if (pathParts.length > 0 && !reservedIns.has(pathParts[0].toLowerCase())) {
                            pageUser = pathParts[0];
                        } else {
                            pageUser = cleanText(document.querySelector('header h2, header h1')?.innerText, 26);
                        }

                        const normalizeInsUrl = (rawUrl) => {
                            try {
                                const u = new URL(rawUrl);
                                const m = u.pathname.match(/^\/(p|reel|reels)\/([A-Za-z0-9_-]+)/);
                                if (m) {
                                    const code = m[2];
                                    if (reservedIns.has(code.toLowerCase()) || code.length < 5) return '';
                                    const kind = m[1] === 'reels' ? 'reel' : m[1];
                                    return `${u.origin}/${kind}/${code}/`;
                                }
                            } catch {}
                            return '';
                        };

                        const extractInsCardMeta = (container) => {
                            let author = pageUser;
                            let caption = '';
                            if (container) {
                                const userLinks = container.querySelectorAll('a[href^=""/""]');
                                for (const ul of userLinks) {
                                    const segs = (ul.getAttribute('href') || '').split('/').filter(Boolean);
                                    if (segs.length === 1 && !reservedIns.has(segs[0].toLowerCase()) && /^[A-Za-z0-9._]+$/.test(segs[0])) {
                                        author = segs[0];
                                        break;
                                    }
                                }
                                const spans = container.querySelectorAll('span[dir=""auto""], h1');
                                for (const sp of spans) {
                                    const t = cleanText(sp.innerText, 42);
                                    if (t && t.length >= 4 && t !== author && !/^[\d.,KMBkmb\s]+(likes|次赞|좋아요)?$/i.test(t)) {
                                        caption = t;
                                        break;
                                    }
                                }
                            }
                            return { author, caption };
                        };

                        // 优先检测是否打开了放大弹窗（div[role=""dialog""]）或本身就在单帖网址
                        const dialog = document.querySelector('div[role=""dialog""]');
                        const curNorm = normalizeInsUrl(location.href);
                        if (curNorm) {
                            seen.add(curNorm);
                            const scope = dialog || document.querySelector('article') || document;
                            const meta = extractInsCardMeta(scope);
                            const isReel = curNorm.includes('/reel/');
                            const type = isReel ? 'INS视频' : 'INS图集/贴';
                            const desc = meta.caption || '当前放大媒体';
                            items.push({ Title: meta.author ? `[${meta.author}] ${desc}` : desc, Url: curNorm, MediaType: type });
                        }

                        // 如果没有弹窗遮挡，再扫描主页/信息流列表
                        if (!dialog) {
                            const mainArea = document.querySelector('main') || document;
                            mainArea.querySelectorAll('a[href*=""/p/""], a[href*=""/reel/""], a[href*=""/reels/""]').forEach(a => {
                                if (a.closest('aside') || a.closest('nav')) return;
                                if (a.href.includes('/liked_by') || a.href.includes('/c/')) return;
                                const art = a.closest('article');
                                if (art && (art.innerText.includes('Sponsored') || art.innerText.includes('赞助'))) return;

                                const url = normalizeInsUrl(a.href);
                                if (url && !seen.has(url)) {
                                    seen.add(url);
                                    const meta = extractInsCardMeta(art);
                                    const imgAlt = cleanText(a.querySelector('img')?.alt, 36);
                                    const desc = meta.caption || imgAlt;
                                    const type = url.includes('/reel/') ? 'INS视频' : 'INS图集/贴';
                                    const label = desc
                                        ? (meta.author ? `[${meta.author}] ${desc}` : desc)
                                        : (meta.author ? `[${meta.author}] ${type}` : type);
                                    items.push({ Title: label, Url: url, MediaType: type });
                                }
                            });
                        }
                    }

                    // ==================== 3. X / Twitter（修复点击视频放大 /status/id/video/1 无法抓取） ====================
                    else if (host.includes('x.com') || host.includes('twitter.com')) {
                        const pathParts = location.pathname.split('/').filter(Boolean);
                        const reservedX = new Set(['home', 'explore', 'notifications', 'messages', 'i', 'search', 'settings']);
                        const pageUser = (pathParts.length > 0 && !reservedX.has(pathParts[0])) ? pathParts[0] : '';

                        // 匹配 /用户名/status/推文ID（自动剥离末尾的 /video/1 或 /photo/1 放大后缀）
                        const statusMatch = location.pathname.match(/^\/([^\/]+)\/status\/(\d+)/);
                        if (statusMatch) {
                            const user = statusMatch[1];
                            const tweetId = statusMatch[2];
                            const cleanTweetUrl = `${location.origin}/${user}/status/${tweetId}`;
                            seen.add(cleanTweetUrl);

                            const dialog = document.querySelector('div[role=""dialog""]');
                            const scope = dialog || document.querySelector('article[data-testid=""tweet""]') || document;
                            const txt = cleanText(scope.querySelector('[data-testid=""tweetText""]')?.innerText, 36);
                            const label = txt ? `[${user}] ${txt}` : `[${user}] 当前放大推文媒体`;
                            items.push({ Title: label, Url: cleanTweetUrl, MediaType: 'X推文图集/视频' });
                        }

                        // 如果没有打开放大弹窗，继续抓取信息流推文
                        if (!document.querySelector('div[role=""dialog""]')) {
                            document.querySelectorAll('article[data-testid=""tweet""]').forEach(art => {
                                if (art.innerText.includes('Promoted') || art.innerText.includes('广告')) return;
                                const timeLink = art.querySelector('a[href*=""/status/""] time')?.parentElement;
                                const rawUrl = timeLink ? timeLink.href : '';
                                const m = rawUrl.match(/https?:\/\/[^\/]+\/([^\/]+)\/status\/(\d+)/);
                                if (!m) return;
                                const url = `${location.origin}/${m[1]}/status/${m[2]}`;
                                if (!seen.has(url)) {
                                    seen.add(url);
                                    const user = m[1] || pageUser;
                                    const txt = cleanText(art.querySelector('[data-testid=""tweetText""]')?.innerText, 32);
                                    const label = txt ? (user ? `[${user}] ${txt}` : txt) : (user ? `[${user}] 推文媒体` : 'X推文媒体');
                                    items.push({ Title: label, Url: url, MediaType: 'X推文图集/视频' });
                                }
                            });
                        }
                    }

                    // ==================== 4. TikTok（支持首页推荐流 For You 正在播放的视频抓取） ====================
                    else if (host.includes('tiktok.com')) {
                        const pathParts = location.pathname.split('/').filter(Boolean);
                        const pageUser = (pathParts.at(0) && pathParts.at(0).startsWith('@')) ? pathParts.at(0).replace('@', '') : '';

                        // 4.1 详情页直接抓取
                        if (location.pathname.includes('/video/') || location.pathname.includes('/photo/')) {
                            const curUrl = stripQuery(location.href);
                            seen.add(curUrl);
                            const isPhoto = curUrl.includes('/photo/');
                            items.push({ Title: pageUser ? `[${pageUser}] 当前作品` : '当前TK作品', Url: curUrl, MediaType: isPhoto ? 'TK图集' : 'TK视频' });
                        }

                        // 4.2 首页推荐流（For You）：通过屏幕可视区内的 <video> 元素定位当前正在播放的视频 ID 与作者
                        const activeVideos = Array.from(document.querySelectorAll('video')).filter(isInViewport);
                        for (const vidEl of activeVideos) {
                            let card = vidEl.closest('[data-e2e=""recommend-list-item-container""], article, div[class*=""DivItemContainer""]') || vidEl.parentElement;
                            for (let i = 0; i < 8 && card && !card.querySelector('a[href*=""/@""]'); i++) {
                                card = card.parentElement;
                            }
                            if (!card) continue;

                            // 提取作者名
                            let author = pageUser;
                            const authorLink = card.querySelector('a[href^=""/@""]');
                            if (authorLink) {
                                const mUser = (authorLink.getAttribute('href') || '').match(/^\/@([^\/\?]+)/);
                                if (mUser) author = mUser[1];
                            }

                            // 尝试从容器链接、DOM 属性或 video/父级 ID 中提取 19 位视频数字 ID
                            let videoId = '';
                            const directLink = card.querySelector('a[href*=""/video/""], a[href*=""/photo/""]');
                            if (directLink) {
                                const mId = directLink.href.match(/\/(video|photo)\/(\d+)/);
                                if (mId) videoId = mId[2];
                            }
                            if (!videoId) {
                                // TikTok 播放器外层 div 的 id 经常包含 xgwrapper-0-7384928374...
                                const wrapperWithId = vidEl.closest('[id*=""xgwrapper""]') || card.querySelector('[id*=""xgwrapper""]');
                                if (wrapperWithId && wrapperWithId.id) {
                                    const idMatch = wrapperWithId.id.match(/(\d{15,21})/);
                                    if (idMatch) videoId = idMatch[1];
                                }
                            }
                            if (!videoId) {
                                // 兜底从当前卡片 HTML 属性中匹配 18-20 位纯数字作品 ID
                                const htmlSnippet = card.innerHTML.slice(0, 4000);
                                const idMatch = htmlSnippet.match(/""(?:itemId|aweme_id|videoId|id)""\s*:\s*""(\d{17,21})""/);
                                if (idMatch) videoId = idMatch[1];
                            }

                            if (videoId) {
                                const constructedUrl = author
                                    ? `https://www.tiktok.com/@${author}/video/${videoId}`
                                    : `https://www.tiktok.com/video/${videoId}`;
                                if (!seen.has(constructedUrl)) {
                                    seen.add(constructedUrl);
                                    const desc = cleanText(card.querySelector('[data-e2e=""video-desc""]')?.innerText, 34) || '推荐流当前视频';
                                    const label = author ? `[${author}] ${desc}` : desc;
                                    items.push({ Title: label, Url: constructedUrl, MediaType: 'TK视频' });
                                }
                            }
                        }

                        // 4.3 常规列表/主页网格补充扫描
                        document.querySelectorAll('a[href*=""/video/""], a[href*=""/photo/""]').forEach(a => {
                            if (a.closest('header') || a.closest('[data-e2e=""nav-list""]')) return;
                            const card = a.closest('[data-e2e=""recommend-list-item-container""], [data-e2e=""user-post-item""], div[class*=""DivItemContainer""]');
                            if (card && (card.innerText.includes('Sponsored') || card.innerText.includes('广告'))) return;

                            const url = stripQuery(a.href);
                            if (url && !seen.has(url)) {
                                seen.add(url);
                                let author = pageUser;
                                if (!author) {
                                    try {
                                        const segs = new URL(url).pathname.split('/').filter(Boolean);
                                        if (segs.at(0) && segs.at(0).startsWith('@')) author = segs.at(0).replace('@', '');
                                    } catch {}
                                }
                                const desc = cleanText(card?.querySelector('[data-e2e=""video-desc""]')?.innerText || a.title || a.querySelector('img')?.alt, 34);
                                const isPhoto = url.includes('/photo/');
                                const typeLabel = isPhoto ? 'TK图集' : 'TK视频';
                                const label = desc ? (author ? `[${author}] ${desc}` : desc) : (author ? `[${author}] ${typeLabel}` : typeLabel);
                                items.push({ Title: label, Url: url, MediaType: typeLabel });
                            }
                        });
                    }

                    // ==================== 5. YouTube（保持不变） ====================
                    else if (host.includes('youtube.com')) {
                        const isVisible = (el) => {
                            if (!el) return false;
                            if (el.hasAttribute('hidden') || el.getAttribute('aria-hidden') === 'true') return false;
                            return el.offsetParent !== null && el.getClientRects().length > 0;
                        };

                        let activePage = null;
                        document.querySelectorAll('ytd-browse, ytd-search, ytd-watch-flexy, ytd-shorts').forEach(p => {
                            if (!activePage && isVisible(p)) activePage = p;
                        });
                        if (!activePage) activePage = document.body;

                        const ytPathSegs = location.pathname.split('/').filter(Boolean);
                        const isChannelPage = ytPathSegs.length > 0 && (
                            ytPathSegs[0].startsWith('@') ||
                            ytPathSegs[0] === 'channel' ||
                            ytPathSegs[0] === 'c' ||
                            ytPathSegs[0] === 'user'
                        );

                        let pageAuthor = '';
                        if (isChannelPage) {
                            const headerEl = activePage.querySelector('yt-page-header-renderer h1, #channel-header #text, ytd-channel-name #text');
                            if (headerEl) {
                                pageAuthor = cleanText(headerEl.innerText, 36);
                            }
                            if (!pageAuthor && ytPathSegs[0].startsWith('@')) {
                                pageAuthor = decodeURIComponent(ytPathSegs[0].substring(1));
                            }
                        } else if (location.pathname === '/watch') {
                            pageAuthor = cleanText(activePage.querySelector('#owner #channel-name a, ytd-video-owner-renderer #channel-name a')?.innerText, 30);
                        }

                        if (location.pathname === '/playlist' && new URLSearchParams(location.search).get('list')) {
                            const listId = new URLSearchParams(location.search).get('list');
                            const playlistUrl = `https://www.youtube.com/playlist?list=${encodeURIComponent(listId)}`;
                            if (!seen.has(playlistUrl)) {
                                seen.add(playlistUrl);
                                const playlistTitle = cleanText(document.querySelector('ytd-playlist-header-renderer h1, #title h1')?.innerText || document.title.replace('- YouTube', ''), 45) || 'YouTube Playlist';
                                items.push({ Title: playlistTitle, Url: playlistUrl, MediaType: 'YT播放列表' });
                            }
                        } else if (location.pathname === '/watch' && location.search.includes('v=')) {
                            const mainTitle = cleanText(activePage.querySelector('h1.ytd-watch-metadata, ytd-watch-metadata h1')?.innerText || document.title.replace('- YouTube', ''), 45);
                            const cleanWatchUrl = location.origin + '/watch?v=' + new URLSearchParams(location.search).get('v');
                            seen.add(cleanWatchUrl);
                            items.push({ Title: pageAuthor ? `[${pageAuthor}] ${mainTitle}` : mainTitle, Url: cleanWatchUrl, MediaType: 'YouTube主视频' });
                        } else if (location.pathname.startsWith('/shorts/')) {
                            const shortId = location.pathname.split('/')[2];
                            if (shortId) {
                                const cleanShortUrl = location.origin + '/shorts/' + shortId;
                                seen.add(cleanShortUrl);

                                // 锁定当前屏幕正中央正在播放的 Shorts 容器
                                const activeReel = Array.from(activePage.querySelectorAll('ytd-reel-video-renderer')).find(el => {
                                    const r = el.getBoundingClientRect();
                                    return r.height > 0 && r.top >= -100 && r.top < window.innerHeight * 0.5;
                                }) || activePage.querySelector('ytd-reel-video-renderer[is-active]') || activePage;

                                // 兼容新版 YouTube Shorts 频道名选择器
                                let shortAuthor = cleanText(
                                    activeReel.querySelector('#channel-name a, yt-reel-channel-bar-view-model a, a[href^=""/@""]')?.innerText,
                                    30
                                );
                                if (shortAuthor && shortAuthor.startsWith('@')) {
                                    shortAuthor = shortAuthor.substring(1);
                                }
                                if (!shortAuthor) shortAuthor = pageAuthor;

                                // 优先提取当前 Shorts 自身的标题，其次用网页标题
                                let shortTitle = cleanText(
                                    activeReel.querySelector('h2.title, .ytShortsVideoTitleViewModelShortsVideoTitle, #overlay h2')?.innerText ||
                                    document.title.replace('- YouTube', ''),
                                    45
                                );
                                if (!shortTitle) shortTitle = 'YouTube Shorts';

                                items.push({
                                    Title: shortAuthor ? `[${shortAuthor}] ${shortTitle}` : shortTitle,
                                    Url: cleanShortUrl,
                                    MediaType: 'YouTube Shorts'
                                });
                            }
                        }

                        if (location.pathname !== '/playlist') activePage.querySelectorAll('a[href*=""/watch?v=""], a[href*=""/shorts/""]').forEach(a => {
                            if (!isVisible(a)) return;
                            if (a.closest('#secondary') || a.closest('ytd-ad-slot-renderer') || a.closest('tp-yt-app-drawer') || a.closest('#guide')) return;

                            let vUrl = '';
                            let isShort = false;
                            if (a.href.includes('/watch?v=')) {
                                const vid = new URL(a.href).searchParams.get('v');
                                if (vid) vUrl = location.origin + '/watch?v=' + vid;
                            } else if (a.href.includes('/shorts/')) {
                                const sid = new URL(a.href).pathname.split('/')[2];
                                if (sid) { vUrl = location.origin + '/shorts/' + sid; isShort = true; }
                            }
                            if (!vUrl || seen.has(vUrl)) return;

                            const card = a.closest('yt-lockup-view-model, ytd-rich-item-renderer, ytd-video-renderer, ytd-grid-video-renderer, ytm-shorts-lockup-view-model');
                            if (card && !isVisible(card)) return;

                            const rawTitle = cleanText(
                                card?.querySelector('#video-title, h3 a, h3 span, a#video-title-link, .shortsLockupViewModelHostOutsideMetadataEndpoint')?.innerText || a.title || a.innerText,
                                42
                            );
                            if (!rawTitle || rawTitle.length < 2) return;
                            seen.add(vUrl);

                            let author = isChannelPage ? pageAuthor : '';
                            if (!author && card) {
                                const chLinks = card.querySelectorAll('a[href^=""/@""], a[href^=""/channel/""], ytd-channel-name a');
                                for (const cl of chLinks) {
                                    const txt = cleanText(cl.innerText, 28);
                                    if (txt && !txt.startsWith('#') && txt !== rawTitle) {
                                        author = txt;
                                        break;
                                    }
                                    const hrefAttr = cl.getAttribute('href') || '';
                                    if (hrefAttr.startsWith('/@')) {
                                        author = decodeURIComponent(hrefAttr.split('/')[1].substring(1));
                                        break;
                                    }
                                }
                                if (!author) {
                                    const metaSpans = card.querySelectorAll('yt-content-metadata-view-model span[role=""text""], .yt-content-metadata-view-model-wiz__metadata-text');
                                    for (const ms of metaSpans) {
                                        const t = cleanText(ms.innerText, 28);
                                        if (t && !t.startsWith('#') && !/次观看|views|前|ago|直播|LIVE/i.test(t)) {
                                            author = t;
                                            break;
                                        }
                                    }
                                }
                            }
                            if (!author) author = pageAuthor;

                            const typeLabel = isShort ? 'YouTube Shorts' : 'YouTube视频';
                            items.push({ Title: author ? `[${author}] ${rawTitle}` : rawTitle, Url: vUrl, MediaType: typeLabel });
                        });
                    }

                    return JSON.stringify(items);
                })()
            ";
            try
            {
                string jsonRaw = await wv.CoreWebView2.ExecuteScriptAsync(js);
                string unescaped = JsonSerializer.Deserialize<string>(jsonRaw) ?? "[]";
                var parsed = JsonSerializer.Deserialize<List<ScrapedMediaItem>>(unescaped);
                if (parsed != null) result.AddRange(parsed);
            }
            catch { }

            lblStatus.Text = Lang.T($"提取完成：共抓到 {result.Count} 条纯净媒体任务。", $"Extraction finished: {result.Count} posts found.");
            return result;
        }
        private void LoadProxyConfig()
        {
            bool useProxy = false;
            string proxyType = "socks5";
            string proxyAddr = "192.168.1.1:7890";

            if (File.Exists(configFilePath))
            {
                try
                {
                    string[] lines = File.ReadAllLines(configFilePath);
                    if (lines.Length >= 3)
                    {
                        useProxy = bool.Parse(lines.GetValue(0)?.ToString() ?? "false");
                        proxyType = lines.GetValue(1)?.ToString() ?? "socks5";
                        proxyAddr = lines.GetValue(2)?.ToString() ?? "192.168.1.1:7890";
                    }
                }
                catch { }
            }

            chkUseProxy.Checked = useProxy;
            cmbProxyType.SelectedItem = proxyType;
            txtProxyAddress.Text = proxyAddr;

            cmbNetMode.SelectedIndex = useProxy ? 1 : 0;
            cmbProxyType.Enabled = useProxy;
            txtProxyAddress.Enabled = useProxy;
        }
        private void SaveProxyConfig()
        {
            var lines = new List<string> { chkUseProxy.Checked.ToString(), cmbProxyType.SelectedItem?.ToString() ?? "socks5", txtProxyAddress.Text.Trim() };
            File.WriteAllLines(configFilePath, lines);
        }

        private WebView2? GetActiveWebView()
        {
            if (tabControl.SelectedTab != null)
            {
                if (tabControl.SelectedTab.Tag is WebView2 taggedWv) return taggedWv;
                foreach (Control ctrl in tabControl.SelectedTab.Controls)
                    if (ctrl is WebView2 wv) return wv;
            }
            return null;
        }

        private void NavigateActiveTab(string url)
        {
            var wv = GetActiveWebView();
            if (wv == null || string.IsNullOrWhiteSpace(url)) return;
            if (!url.StartsWith("http://") && !url.StartsWith("https://")) url = "https://" + url;
            wv.CoreWebView2?.Navigate(url);
        }

        private void CloseOtherTabs()
        {
            int current = tabControl.SelectedIndex;
            tabControl.SuspendLayout();
            try
            {
                for (int i = tabControl.TabPages.Count - 1; i >= 0; i--)
                {
                    if (i != current) CloseTabAt(i, true);
                }
            }
            finally
            {
                tabControl.ResumeLayout();
            }
        }

        private void CloseTabAt(int index, bool allowLast = false)
        {
            if (!allowLast && tabControl.TabPages.Count <= 1) return;
            TabPage page = tabControl.TabPages.Cast<TabPage>().ElementAt(index);
            foreach (Control ctrl in page.Controls)
            {
                if (ctrl is WebView2 wv)
                {
                    try
                    {
                        if (wv.CoreWebView2 != null)
                        {
                            wv.CoreWebView2.Stop();
                            wv.CoreWebView2.Navigate("about:blank"); // 强制卸载网页视频流与JS内存
                        }
                    }
                    catch { }
                    wv.Dispose();
                }
            }
            tabControl.TabPages.RemoveAt(index);
            page.Dispose();   // RemoveAt 不会释放 TabPage 本身
        }
        private bool memoryLowForMinimized;

        /// <summary>WebView2 官方的内存目标：Low 会在页面不可见时更积极地回收内存（恢复时可能稍慢）。</summary>
        private static void SetMemoryTargetLow(CoreWebView2 core, bool low)
        {
            try { core.MemoryUsageTargetLevel = low ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal; }
            catch { }
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (tabControl == null) return;
            bool minimized = this.WindowState == FormWindowState.Minimized;
            if (minimized == memoryLowForMinimized) return;
            memoryLowForMinimized = minimized;
            foreach (TabPage page in tabControl.TabPages)
            {
                var wv = page.Tag as WebView2;
                if (wv?.CoreWebView2 == null) continue;
                SetMemoryTargetLow(wv.CoreWebView2, minimized || page != tabControl.SelectedTab);
            }
        }

        private static void CleanupStaleTaskCookieFiles()
        {
            try
            {
                string temp = Path.GetTempPath();
                foreach (string file in Directory.EnumerateFiles(temp, "geobrowser_ck_*.txt"))
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddHours(-24))
                            File.Delete(file);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private async void Form1_Load(object? sender, EventArgs e)
        {
            CleanupStaleTaskCookieFiles();
            try
            {
                // 1) 设置无效：绝不启动浏览器（避免静默直连）
                if (!activePolicy.IsValid)
                {
                    lblStatus.Text = activePolicy.Error;
                    MessageBox.Show(this,
                        activePolicy.Error + "\n\n" + Lang.T("为防止真实 IP 泄露，浏览器未启动。请在设置栏修正后点击“保存代理并重启”。",
                                                           "Browser not started to prevent IP leaks. Fix the proxy settings, then click Save & Restart."),
                        Lang.T("已阻止启动", "Startup blocked"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                string proxyUrl = activePolicy.ProxyUrl;
                lblStatus.Text = activePolicy.Mode == NetMode.IndependentSocks
                    ? Lang.T($"[独立 SOCKS5 模式] 正在通过 [{proxyUrl}] 检测出口位置...", $"[Independent SOCKS5] Checking exit via [{proxyUrl}]...")
                    : Lang.T("[本地 / 透明代理模式] 使用系统代理设置或软路由透明接管，正在检测出口位置...", "[Local / Transparent] Using system proxy or transparent gateway, checking exit...");

                // 2) 出口位置不再用 .NET 进程去测（本地/透明代理下可能与浏览器分流不同），
                //    改为：浏览器环境创建后，在第一个标签页的 about:blank 上、导航任何网站之前，由浏览器自己测出口。
                //    测不到就不导航（见 AddNewTabAsync / EnsureExitLocationAsync）。

                // 3) 两种模式各用独立的浏览器资料目录（登录态 / 缓存 / Service Worker 互不串用）
                var options = new CoreWebView2EnvironmentOptions { Language = "en-US", AdditionalBrowserArguments = activePolicy.BuildBrowserArguments() };
                string userDataFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, activePolicy.UserDataFolderName);
                // 重启后旧 msedgewebview2 可能还没完全释放用户数据目录：短延迟重试
                CoreWebView2Environment? env = null;
                for (int attempt = 0; ; attempt++)
                {
                    try { env = await CoreWebView2Environment.CreateAsync(null, userDataFolder, options); break; }
                    catch (Exception) when (attempt < 3) { await Task.Delay(500); }
                }
                sharedEnv = env;

                await AddNewTabAsync(GetSavedHomeUrl());
            }
            catch (Exception ex) { MessageBox.Show("初始化失败：\n" + ex.ToString()); }
        }

        private string GetSavedHomeUrl()
        {
            string homeFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "home_url.txt");
            if (File.Exists(homeFile))
            {
                string saved = File.ReadAllText(homeFile).Trim();
                if (!string.IsNullOrWhiteSpace(saved)) return saved;
            }
            return "https://whoer.net";
        }

        private void OpenHomeSettingsDialog()
        {
            string homeFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "home_url.txt");
            Form dlg = new Form { Text = Lang.T("浏览器默认启动主页设置", "Startup Homepage Settings"), Size = new Size(460, 210), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false };

            Label lbl = new Label { Text = Lang.T("选择快捷预设或直接输入软件启动时打开的默认网址：", "Select a preset or enter custom startup URL:"), Left = 20, Top = 18, AutoSize = true };
            ComboBox cmbPreset = new ComboBox { Left = 20, Top = 45, Width = 400, DropDownStyle = ComboBoxStyle.DropDownList };
            cmbPreset.Items.Add("https://whoer.net (IP & Fingerprint Check)");
            cmbPreset.Items.Add("https://google.com (Google Search)");
            cmbPreset.Items.Add("https://instagram.com (Instagram)");
            cmbPreset.Items.Add("https://youtube.com (YouTube)");
            cmbPreset.Items.Add("https://x.com (X / Twitter)");
            cmbPreset.Items.Add("https://tiktok.com (TikTok)");

            TextBox txtCustomUrl = new TextBox { Left = 20, Top = 82, Width = 400, Text = GetSavedHomeUrl() };
            cmbPreset.SelectedIndexChanged += (s, e) =>
            {
                string sel = cmbPreset.SelectedItem?.ToString() ?? "";
                int spaceIdx = sel.IndexOf(' ');
                if (spaceIdx > 0) txtCustomUrl.Text = sel.Substring(0, spaceIdx);
            };

            Button btnOk = new Button { Text = Lang.T("保存设置", "Save"), Left = 230, Top = 122, Width = 90, Height = 30, BackColor = Color.FromArgb(0, 120, 215), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            Button btnCancel = new Button { Text = Lang.T("取消", "Cancel"), Left = 330, Top = 122, Width = 90, Height = 30 };

            btnOk.Click += (s, e) =>
            {
                string url = txtCustomUrl.Text.Trim();
                if (!string.IsNullOrWhiteSpace(url))
                {
                    if (!url.StartsWith("http://") && !url.StartsWith("https://")) url = "https://" + url;
                    File.WriteAllText(homeFile, url);
                    lblStatus.Text = Lang.T("默认启动主页已保存为：", "Startup homepage saved: ") + url;
                }
                dlg.Close();
            };
            btnCancel.Click += (s, e) => dlg.Close();

            dlg.Controls.AddRange(new Control[] { lbl, cmbPreset, txtCustomUrl, btnOk, btnCancel });
            dlg.ShowDialog(this);
        }

        private async Task AddNewTabAsync(string initialUrl)
        {
            if (sharedEnv == null) return;
            TabPage tabPage = new TabPage(Lang.T("加载中...", "Loading..."));
            WebView2 webView = new WebView2 { Dock = DockStyle.Fill };
            tabPage.Tag = webView;
            tabPage.Controls.Add(webView);
            tabControl.TabPages.Add(tabPage);
            tabControl.SelectedTab = tabPage;

            try
            {
                await webView.EnsureCoreWebView2Async(sharedEnv);
            }
            catch (Exception ex)
            {
                tabControl.TabPages.Remove(tabPage);
                webView.Dispose();
                lblStatus.Text = Lang.T("标签页初始化失败", "Tab initialization failed");
                MessageBox.Show(this, ex.ToString(), Lang.T("WebView2 初始化失败", "WebView2 initialization failed"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            webView.CoreWebView2.Settings.IsPasswordAutosaveEnabled = true;
            webView.CoreWebView2.Settings.IsGeneralAutofillEnabled = true;
            // 注：此处已删除原本的 blockWebRtcScript 强行篡改脚本（WebRTC 防泄露已交由 Form1_Load 的启动参数底层控制）

            webView.CoreWebView2.DocumentTitleChanged += (s, args) =>
            {
                if (tabPage.IsDisposed) return;
                string title = webView.CoreWebView2.DocumentTitle;
                tabPage.Text = title.Length > 14 ? title.Substring(0, 14) + ".." : title;
                tabControl.Invalidate();
            };

            webView.SourceChanged += (s, args) =>
            {
                if (tabControl.SelectedTab == tabPage && webView.Source != null)
                    urlBox.Text = webView.Source.ToString();
            };

            // 新增：监听网页开始加载与加载失败原因，方便排查卡住或白屏的页面
            string lastHost = "";
            webView.CoreWebView2.NavigationStarting += (s, args) =>
            {
                // 位置/时区覆写必须先成功应用；刷新、跳转、回退等后续导航也必须经过检查。
                if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var navUri) &&
                    (navUri.Scheme == Uri.UriSchemeHttp || navUri.Scheme == Uri.UriSchemeHttps) &&
                    !geoApplied.TryGetValue(webView.CoreWebView2, out _))
                {
                    args.Cancel = true;
                    if (tabControl.SelectedTab == tabPage)
                        lblStatus.Text = Lang.T("已阻止导航：定位/时区覆写未就绪，请重新同步位置。", "Navigation blocked: geo/timezone override is not ready. Sync location again.");
                    return;
                }

                if (tabControl.SelectedTab == tabPage)
                    lblStatus.Text = Lang.T("正在加载: ", "Loading: ") + args.Uri;

                try
                {
                    if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var nextUri) &&
                        (nextUri.Scheme == "http" || nextUri.Scheme == "https"))
                    {
                        string nextHost = nextUri.Host.ToLower();
                        lastHost = nextHost;
                    }
                }
                catch { }
            };

            webView.CoreWebView2.NavigationCompleted += (s, args) =>
            {
                if (tabControl.SelectedTab != tabPage) return;
                if (args.IsSuccess)
                {
                    lblStatus.Text = Lang.T("加载完成", "Ready");
                }
                else
                {
                    lblStatus.Text = Lang.T($"页面加载失败 ({args.WebErrorStatus})，请检查代理节点或刷新重试。", $"Page failed to load ({args.WebErrorStatus}).");
                }
            };

            webView.CoreWebView2.NewWindowRequested += (s, args) =>
            {
                if (args.WindowFeatures.HasSize || args.Uri.Contains("oauth") || args.Uri.Contains("login") || args.Uri.Contains("auth") || args.Uri.Contains("accounts.google"))
                {
                    var deferral = args.GetDeferral();
                    Form popupForm = new Form
                    {
                        Text = "账号安全验证与授权",
                        Size = new Size(520, 680),
                        StartPosition = FormStartPosition.CenterParent
                    };
                    WebView2 popupWebView = new WebView2 { Dock = DockStyle.Fill };
                    popupForm.Controls.Add(popupWebView);
                    popupForm.FormClosed += (_, _) => { try { popupWebView.Dispose(); } catch { } };
                    popupForm.Show();

                    popupWebView.CoreWebView2InitializationCompleted += async (sender, e) =>
                    {
                        if (e.IsSuccess)
                        {
                            if (!await ApplyGeoAndTimezoneToTabAsync(popupWebView, 50))
                            {
                                args.Handled = true;
                                if (!popupForm.IsDisposed) popupForm.Close();
                                deferral.Complete();
                                return;
                            }

                            popupWebView.CoreWebView2.WindowCloseRequested += (ws, we) =>
                            {
                                if (!popupForm.IsDisposed) popupForm.Close();
                            };

                            popupWebView.CoreWebView2.PermissionRequested += OnGeoPermissionRequested;
                            args.NewWindow = popupWebView.CoreWebView2;
                        }
                        deferral.Complete();
                    };

                    _ = popupWebView.EnsureCoreWebView2Async(sharedEnv);
                }
                else
                {
                    args.Handled = true;
                    _ = AddNewTabAsync(args.Uri);
                }
            };

            webView.CoreWebView2.PermissionRequested += OnGeoPermissionRequested;

            webView.CoreWebView2.ContextMenuRequested += (s, args) =>
            {
                var menuList = args.MenuItems;

                if (args.ContextMenuTarget.Kind == CoreWebView2ContextMenuTargetKind.Image && args.ContextMenuTarget.HasSourceUri)
                {
                    string imgUri = args.ContextMenuTarget.SourceUri;
                    var itemImg = webView.CoreWebView2.Environment.CreateContextMenuItem(Lang.T("🖼️ 精准下载此单张原图", "🖼️ Download Original Image"), null, CoreWebView2ContextMenuItemKind.Command);
                    itemImg.CustomItemSelected += async (sender, e) => await TriggerSingleDownloadAsync(Lang.T("单张原图", "Single Image"), imgUri, Lang.T("单张原图", "Single Image"), false);
                    menuList.Insert(0, itemImg);
                }

                if (args.ContextMenuTarget.HasLinkUri)
                {
                    string linkUri = args.ContextMenuTarget.LinkUri;
                    var itemLink = webView.CoreWebView2.Environment.CreateContextMenuItem(Lang.T("🎯 精准下载此独立视频/帖子", "🎯 Download Single Video / Post"), null, CoreWebView2ContextMenuItemKind.Command);
                    itemLink.CustomItemSelected += async (sender, e) => await TriggerSingleDownloadAsync(Lang.T("独立视频/帖子", "Single Video / Post"), linkUri, Lang.T("独立帖子/视频", "Independent Post/Video"), false);
                    menuList.Insert(0, itemLink);
                }

                string currentPageUrl = webView.Source?.ToString() ?? "";
                if (currentPageUrl.Contains("/watch?v=") || currentPageUrl.Contains("/shorts/") || currentPageUrl.Contains("/p/") || currentPageUrl.Contains("/reel/") || currentPageUrl.Contains("/reels/") || currentPageUrl.Contains("/status/"))
                {
                    var itemCurrent = webView.CoreWebView2.Environment.CreateContextMenuItem(Lang.T("🎬 下载当前正在看的视频/帖子", "🎬 Download Current Video / Post"), null, CoreWebView2ContextMenuItemKind.Command);
                    itemCurrent.CustomItemSelected += async (sender, e) =>
                    {
                        string cleanUrl = System.Text.RegularExpressions.Regex.Replace(currentPageUrl, @"(/status/\d+)/(video|photo)/\d+.*$", "$1");
                        var meta = await ExtractCurrentPageMetaAsync(cleanUrl, Lang.T("当前观看媒体", "Current Media"), Lang.T("独立帖子/视频", "Independent Post/Video"));
                        await TriggerSingleDownloadAsync(meta.title, cleanUrl, meta.mediaType, false);
                    };
                    menuList.Insert(0, itemCurrent);
                }
            };

            // 出口位置尚未由浏览器测得：先在 about:blank 上测（不访问任何网站），失败则不导航
            if (!exitLocationReady && !await EnsureExitLocationAsync(webView.CoreWebView2))
            {
                CloseTabAt(tabControl.TabPages.IndexOf(tabPage), true);
                return;
            }

            // 时区 / 定位注入失败就不导航（否则页面会看到真实时区）
            if (!await ApplyGeoAndTimezoneToTabAsync(webView, 50))
            {
                MessageBox.Show(this, Lang.T("时区/定位注入失败，已阻止该标签页加载以防泄露。", "Timezone/geolocation injection failed. Tab blocked to prevent leaks."), "Geo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                CloseTabAt(tabControl.TabPages.IndexOf(tabPage), true);
                return;
            }
            await NetPolicy.RefreshBrowserUserAgentAsync(webView.CoreWebView2);   // 下载器沿用浏览器真实 UA
            webView.CoreWebView2.Navigate(initialUrl);
        }
        private async Task<bool> ApplyGeoAndTimezoneToTabAsync(WebView2 wv, double accuracy = 25.0)
        {
            if (wv?.CoreWebView2 == null) return false;
            try
            {
                // 应用期间先撤销“已就绪”标记：此时任何新的 http(s) 导航都会被拦截
                geoApplied.Remove(wv.CoreWebView2);

                // 首次设置或与当前相同：直接成功，没有“解除覆写”的空窗期。
                // Chromium 在“已有不同时区的覆写”时会报 already in effect，只有这种情况才先解除再设置。
                string tzArgs = JsonSerializer.Serialize(new { timezoneId = currentTimezone });
                try
                {
                    await wv.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setTimezoneOverride", tzArgs);
                }
                catch
                {
                    await wv.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setTimezoneOverride", "{\"timezoneId\":\"\"}");
                    await wv.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setTimezoneOverride", tzArgs);
                }

                await wv.CoreWebView2.CallDevToolsProtocolMethodAsync(
                    "Emulation.setGeolocationOverride",
                    JsonSerializer.Serialize(new
                    {
                        latitude = currentLat,
                        longitude = currentLon,
                        accuracy
                    }));

                await wv.CoreWebView2.CallDevToolsProtocolMethodAsync(
                    "Emulation.setLocaleOverride",
                    JsonSerializer.Serialize(new { locale = "en-US" }));
                geoApplied.AddOrUpdate(wv.CoreWebView2, GeoMarker);
                return true;
            }
            catch (Exception ex)
            {
                try { geoApplied.Remove(wv.CoreWebView2); } catch { }
                lblStatus.Text = Lang.T("时区/定位注入失败：", "Timezone/geolocation injection failed: ") + ex.Message;
                return false;
            }
        }

        private async Task RefreshLocationForAllTabsAsync()
        {
            lblStatus.Text = Lang.T("正在重新检测当前代理出口 IP 与地理位置...", "Syncing proxy IP and geolocation...");
            var locResult = await DetectExitViaProbeAsync();   // 用浏览器内核自己的网络路径测出口

            // 检测失败时不能把默认的假坐标 / 假时区注入各标签页，保持原值并提示
            if (!locResult.isConnected)
            {
                lblStatus.Text = Lang.T(
                    $"同步失败，保持原定位不变：{locResult.statusMsg}",
                    $"Sync failed, keeping previous location: {locResult.statusMsg}");
                return;
            }

            string oldTimezone = currentTimezone;
            currentLat = locResult.lat;
            currentLon = locResult.lon;
            currentTimezone = locResult.timezone;   // 时区始终跟随当前出口 IP
            bool tzChanged = !string.Equals(oldTimezone, currentTimezone, StringComparison.OrdinalIgnoreCase);

            int failed = 0;
            foreach (TabPage page in tabControl.TabPages)
            {
                var wv = page.Tag as WebView2 ?? page.Controls.OfType<WebView2>().FirstOrDefault();
                if (wv?.CoreWebView2 != null)
                {
                    if (!await ApplyGeoAndTimezoneToTabAsync(wv, 50))
                    {
                        failed++;
                        try { wv.CoreWebView2.Stop(); } catch { }
                    }
                }
            }

            string tzText = tzChanged
                ? $"{oldTimezone} → {currentTimezone}"
                : Lang.T($"{currentTimezone}（与上次相同）", $"{currentTimezone} (unchanged)");
            string syncedMsg = Lang.T(
                $"已同步最新位置：{locResult.statusMsg} | 居民区微调坐标：{currentLat:F4}, {currentLon:F4} | 时区：{tzText}",
                $"Synced: {locResult.statusMsg} | Geo: {currentLat:F4}, {currentLon:F4} | TZ: {tzText}");
            // 页面是在旧时区下加载的（如 Whoer 只在加载时读取一次），时区变了就刷新当前标签页让它生效
            if (tzChanged && failed == 0)
                GetActiveWebView()?.CoreWebView2?.Reload();
            if (failed > 0)
                syncedMsg += Lang.T($" | 警告：{failed} 个标签页注入失败，请刷新或重开这些页面", $" | Warning: {failed} tab(s) failed to apply, reload them");
            lblStatus.Text = syncedMsg;
        }

        private (double lat, double lon) ApplyResidentialOffset(double latitude, double longitude)
        {
            double latOffset = (Random.Shared.NextDouble() - 0.5) * 0.02;
            double lonOffset = (Random.Shared.NextDouble() - 0.5) * 0.02;

            double safeLat = Math.Max(-90.0, Math.Min(90.0, latitude + latOffset));
            double safeLon = ((longitude + lonOffset + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;

            return (safeLat, safeLon);
        }

        // ================= 浏览器内出口检测（与浏览器实际走同一条网络路径） =================
        private static readonly (string url, string kind)[] ExitProviders =
        {
            ("https://ipinfo.io/json", "ipinfo"),
            ("https://ipwho.is/", "ipwho"),
            ("https://api.ip.sb/geoip", "ipsb")
        };

        /// <summary>在页面上下文里 fetch 并等待 Promise（ExecuteScriptAsync 不会等待 Promise，必须走 CDP 的 awaitPromise）。</summary>
        private async Task<string?> BrowserFetchTextAsync(CoreWebView2 core, string url)
        {
            try
            {
                string expr = "fetch(" + JsonSerializer.Serialize(url) +
                              ",{cache:'no-store',signal:AbortSignal.timeout(8000)}).then(r=>r.ok?r.text():'')";
                string req = JsonSerializer.Serialize(new { expression = expr, awaitPromise = true, returnByValue = true });
                string res = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", req);
                using var doc = JsonDocument.Parse(res);
                var root = doc.RootElement;
                if (root.TryGetProperty("exceptionDetails", out _)) return null;
                if (root.TryGetProperty("result", out var r) && r.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String)
                {
                    string? text = v.GetString();
                    return string.IsNullOrWhiteSpace(text) ? null : text;
                }
            }
            catch { }
            return null;
        }

        private (double lat, double lon, string timezone, string statusMsg, bool isConnected)? ParseExitJson(string kind, string json)
        {
            try
            {
                static string Str(JsonElement e, string name) =>
                    e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? (p.GetString() ?? "") : "";

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                double lat = 0, lon = 0;
                string tz = "", ip = "", city = "", country = "";

                switch (kind)
                {
                    case "ipinfo":
                    {
                        string[] parts = Str(root, "loc").Split(',');
                        if (parts.Length != 2 ||
                            !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out lat) ||
                            !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out lon)) return null;
                        tz = Str(root, "timezone"); ip = Str(root, "ip"); city = Str(root, "city"); country = Str(root, "country");
                        break;
                    }
                    case "ipwho":
                    {
                        if (root.TryGetProperty("success", out var okP) && okP.ValueKind == JsonValueKind.False) return null;
                        if (!root.TryGetProperty("latitude", out var la) || la.ValueKind != JsonValueKind.Number ||
                            !root.TryGetProperty("longitude", out var lo) || lo.ValueKind != JsonValueKind.Number) return null;
                        lat = la.GetDouble(); lon = lo.GetDouble();
                        if (root.TryGetProperty("timezone", out var tzo) && tzo.ValueKind == JsonValueKind.Object) tz = Str(tzo, "id");
                        ip = Str(root, "ip"); city = Str(root, "city"); country = Str(root, "country_code");
                        break;
                    }
                    case "ipsb":
                    {
                        if (!root.TryGetProperty("latitude", out var la) || la.ValueKind != JsonValueKind.Number ||
                            !root.TryGetProperty("longitude", out var lo) || lo.ValueKind != JsonValueKind.Number) return null;
                        lat = la.GetDouble(); lon = lo.GetDouble();
                        tz = Str(root, "timezone"); ip = Str(root, "ip"); city = Str(root, "city"); country = Str(root, "country_code");
                        break;
                    }
                    default: return null;
                }

                // 没有时区就不能保证“IP 与时区一致”：视为该接口无效，继续试下一个（不再静默回退到洛杉矶）
                if (string.IsNullOrWhiteSpace(tz)) return null;

                var (safeLat, safeLon) = ApplyResidentialOffset(lat, lon);
                return (safeLat, safeLon, tz,
                    Lang.T($"浏览器出口已连通 ({ip} - {city}, {country})", $"Browser exit OK ({ip} - {city}, {country})"), true);
            }
            catch { return null; }
        }

        private async Task<(double lat, double lon, string timezone, string statusMsg, bool isConnected)> DetectExitInBrowserAsync(CoreWebView2 core)
        {
            foreach (var (url, kind) in ExitProviders)
            {
                string? text = await BrowserFetchTextAsync(core, url);
                if (text == null) continue;
                var parsed = ParseExitJson(kind, text);
                if (parsed.HasValue) return parsed.Value;
            }
            return (currentLat, currentLon, currentTimezone,
                Lang.T("浏览器内无法获取出口 IP（所有查询接口均失败或超时）", "Browser could not obtain the exit IP (all lookup endpoints failed or timed out)"), false);
        }

        /// <summary>首个标签页：在 about:blank 上由浏览器测出口；失败则让用户重试或放弃（放弃 = 不导航任何网站）。</summary>
        private async Task<bool> EnsureExitLocationAsync(CoreWebView2 core)
        {
            lblStatus.Text = activePolicy.Mode == NetMode.IndependentSocks
                ? Lang.T($"[独立 SOCKS5 模式] 浏览器正在通过 [{activePolicy.ProxyUrl}] 检测出口位置...", $"[Independent SOCKS5] Browser checking exit via [{activePolicy.ProxyUrl}]...")
                : Lang.T("[本地 / 透明代理模式] 浏览器正在检测出口位置...", "[Local / Transparent] Browser checking exit...");

            var loc = await DetectExitInBrowserAsync(core);
            while (!loc.isConnected)
            {
                var choice = MessageBox.Show(this,
                    Lang.T($"浏览器无法通过【{activePolicy.ModeText}】获取出口 IP。\n\n{loc.statusMsg}\n\n为防止真实 IP / 地区泄露，不会打开任何网站。",
                           $"The browser cannot get the exit IP via [{activePolicy.ModeText}].\n\n{loc.statusMsg}\n\nNo site will be opened to prevent leaks."),
                    Lang.T("出口检测失败", "Exit check failed"), MessageBoxButtons.RetryCancel, MessageBoxIcon.Warning);
                if (choice != DialogResult.Retry)
                {
                    lblStatus.Text = Lang.T("出口检测失败，未打开任何网站。请检查代理后点“保存代理并重启”。", "Exit check failed. No site opened.");
                    return false;
                }
                loc = await DetectExitInBrowserAsync(core);
            }

            currentLat = loc.lat;
            currentLon = loc.lon;
            currentTimezone = loc.timezone;
            exitLocationReady = true;
            lblStatus.Text = Lang.T(
                $"当前状态：{loc.statusMsg} | 注入坐标：{currentLat:F4}, {currentLon:F4} | 时区：{currentTimezone}",
                $"Status: {loc.statusMsg} | Geolocation: {currentLat:F4}, {currentLon:F4} | Timezone: {currentTimezone}");
            return true;
        }

        /// <summary>同步定位时用一个临时的 1x1 WebView2（about:blank，同一浏览器环境）测出口，避免在已加载的平台页面里被 CSP 拦截 fetch。</summary>
        private async Task<(double lat, double lon, string timezone, string statusMsg, bool isConnected)> DetectExitViaProbeAsync()
        {
            if (sharedEnv == null)
                return (currentLat, currentLon, currentTimezone, Lang.T("浏览器环境尚未初始化", "Browser environment not initialized"), false);

            var probe = new WebView2 { Size = new Size(1, 1), Location = new Point(0, 0) };
            try
            {
                this.Controls.Add(probe);
                probe.SendToBack();
                await probe.EnsureCoreWebView2Async(sharedEnv);
                return await DetectExitInBrowserAsync(probe.CoreWebView2);
            }
            catch (Exception ex)
            {
                return (currentLat, currentLon, currentTimezone, ex.Message, false);
            }
            finally
            {
                try { this.Controls.Remove(probe); probe.Dispose(); } catch { }
            }
        }

        /// <summary>定位权限：只有“定位覆盖已成功注入”的页面才返回伪造坐标；否则一律拒绝，避免泄露 Windows 真实定位。</summary>
        private void OnGeoPermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs args)
        {
            if (args.PermissionKind != CoreWebView2PermissionKind.Geolocation) return;
            bool overridden = sender is CoreWebView2 core && geoApplied.TryGetValue(core, out _);
            args.State = overridden ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
            args.Handled = true;
        }

        /// <summary>保存代理 / 切换语言后的重启：先释放全部 WebView，等浏览器进程释放用户数据目录，再启动新实例（新实例会等待本进程退出）。</summary>
        private async void RestartSafelyAsync()
        {
            if (restarting) return;
            restarting = true;
            try
            {
                lblStatus.Text = Lang.T("正在安全关闭浏览器内核，请稍候...", "Shutting down browser engine, please wait...");
                try { downloadForm?.ForceShutdown(); } catch { }

                var exited = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var env = sharedEnv;
                if (env != null)
                {
                    try { env.BrowserProcessExited += (s, e) => exited.TrySetResult(true); }
                    catch { exited.TrySetResult(true); }
                }
                else exited.TrySetResult(true);

                // 关闭弹窗等其他窗口（它们可能持有 WebView2）
                foreach (Form other in Application.OpenForms.Cast<Form>().Where(x => x != this).ToList())
                    try { other.Close(); } catch { }

                foreach (TabPage page in tabControl.TabPages.Cast<TabPage>().ToList())
                    foreach (WebView2 wv in page.Controls.OfType<WebView2>().ToList())
                        try { wv.Dispose(); } catch { }
                tabControl.TabPages.Clear();
                sharedEnv = null;

                await Task.WhenAny(exited.Task, Task.Delay(8000));
                await Task.Delay(300);

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath, $"--wait-pid {Environment.ProcessId}")
                {
                    UseShellExecute = true,
                    WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory
                });
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                restarting = false;
                MessageBox.Show(this, ex.Message, Lang.T("重启失败，请手动重新打开程序", "Restart failed, please reopen the app manually"));
            }
        }

        private async Task<(double lat, double lon, string timezone, string statusMsg, bool isConnected)> GetCurrentIpLocationAsync(string proxyUrl)
        {
            using var handler = ProxyHelper.CreateHandler(proxyUrl);
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
            client.DefaultRequestHeaders.Add("User-Agent", "curl/8.0.0");

            // 接口 1：ipinfo.io/json
            try
            {
                string json = await client.GetStringAsync("https://ipinfo.io/json");
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.TryGetProperty("loc", out var locP))
                {
                    string[] parts = (locP.GetString() ?? "").Split(',');
                    if (parts.Length == 2 &&
                        double.TryParse(parts[0], NumberStyles.Any, CultureInfo.InvariantCulture, out double lat) &&
                        double.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out double lon))
                    {
                        var (safeLat, safeLon) = ApplyResidentialOffset(lat, lon);
                        string tz = root.TryGetProperty("timezone", out var tzP) ? tzP.GetString() ?? "America/Los_Angeles" : "America/Los_Angeles";
                        string ip = root.TryGetProperty("ip", out var ipP) ? ipP.GetString() ?? "" : "";
                        string city = root.TryGetProperty("city", out var cityP) ? cityP.GetString() ?? "" : "";
                        string country = root.TryGetProperty("country", out var cP) ? cP.GetString() ?? "" : "";
                        return (safeLat, safeLon, tz, Lang.T($"代理已连通 ({ip} - {city}, {country})", $"Proxy Connected ({ip} - {city}, {country})"), true);
                    }
                }
            }
            catch { }

            // 接口 2：ip-api.com/json
            try
            {
                string json = await client.GetStringAsync("http://ip-api.com/json");
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.TryGetProperty("lat", out var latP) && root.TryGetProperty("lon", out var lonP))
                {
                    var (safeLat, safeLon) = ApplyResidentialOffset(latP.GetDouble(), lonP.GetDouble());
                    string tz = root.TryGetProperty("timezone", out var tzP) ? tzP.GetString() ?? "America/Los_Angeles" : "America/Los_Angeles";
                    string ip = root.TryGetProperty("query", out var ipP) ? ipP.GetString() ?? "" : "";
                    string city = root.TryGetProperty("city", out var cityP) ? cityP.GetString() ?? "" : "";
                    string country = root.TryGetProperty("countryCode", out var cP) ? cP.GetString() ?? "" : "";
                    return (safeLat, safeLon, tz, Lang.T($"代理已连通 ({ip} - {city}, {country})", $"Proxy Connected ({ip} - {city}, {country})"), true);
                }
            }
            catch { }

            // 接口 3：api.ip.sb/geoip
            try
            {
                string json = await client.GetStringAsync("https://api.ip.sb/geoip");
                if (json.TrimStart().StartsWith("{"))
                {
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("latitude", out var latP) && root.TryGetProperty("longitude", out var lonP))
                    {
                        var (safeLat, safeLon) = ApplyResidentialOffset(latP.GetDouble(), lonP.GetDouble());
                        string tz = root.TryGetProperty("timezone", out var tzP) ? tzP.GetString() ?? "America/Los_Angeles" : "America/Los_Angeles";
                        string ip = root.TryGetProperty("ip", out var ipP) ? ipP.GetString() ?? "" : "";
                        string city = root.TryGetProperty("city", out var cityP) ? cityP.GetString() ?? "" : "";
                        string country = root.TryGetProperty("country_code", out var cP) ? cP.GetString() ?? "" : "";
                        return (safeLat, safeLon, tz, Lang.T($"代理已连通 ({ip} - {city}, {country})", $"Proxy Connected ({ip} - {city}, {country})"), true);
                    }
                }
            }
            catch { }

            var (defLat, defLon) = ApplyResidentialOffset(34.0522, -118.2437);
            return (defLat, defLon, "America/Los_Angeles", Lang.T("网络连接失败或IP查询接口超时（已回退默认美国坐标）", "Connection Failed / IP Lookup Timeout (Fallback US Geo Applied)"), false);
        }

        private void ShowBottomRightToast(string taskTitle, bool isSuccess)
        {
            Form toast = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                Size = new Size(320, 82),
                BackColor = isSuccess ? Color.FromArgb(40, 167, 69) : Color.FromArgb(220, 53, 69),
                TopMost = true,
                ShowInTaskbar = false
            };

            int x = this.Location.X + this.Width - toast.Width - 22;
            int y = this.Location.Y + this.Height - toast.Height - 38;
            toast.Location = new Point(Math.Max(0, x), Math.Max(0, y));

            Label lblTitle = new Label
            {
                Text = isSuccess ? Lang.T("✅ 后台媒体下载完成", "✅ Download Completed") : Lang.T("❌ 后台媒体下载失败", "❌ Download Failed"),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                Location = new Point(12, 10),
                AutoSize = true
            };

            string shortName = taskTitle.Length > 34 ? taskTitle.Substring(0, 34) + "..." : taskTitle;
            Label lblDesc = new Label
            {
                Text = shortName + Lang.T("\n(5秒后自动关闭，点击可打开下载目录)", "\n(Auto-closes in 5s, click to open folder)"),
                ForeColor = Color.WhiteSmoke,
                Font = new Font("Segoe UI", 8.5f),
                Location = new Point(12, 34),
                Size = new Size(295, 38)
            };

            EventHandler openDirClick = (s, e) =>
            {
                System.Diagnostics.Process.Start("explorer.exe", downloadFolder);
                toast.Close();
            };
            toast.Click += openDirClick;
            lblTitle.Click += openDirClick;
            lblDesc.Click += openDirClick;

            toast.Controls.Add(lblTitle);
            toast.Controls.Add(lblDesc);
            toast.Show(this);

            System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 5000 };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                timer.Dispose();
                if (!toast.IsDisposed)
                {
                    toast.Close();
                    toast.Dispose();
                }
            };
            timer.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (downloadForm != null && !downloadForm.IsDisposed)
            {
                downloadForm.ForceShutdown();
            }
            base.OnFormClosing(e);
        }
        private static string GetRootDomain(string host)
        {
            var parts = host.Split('.');
            return parts.Length >= 2 ? $"{parts[^2]}.{parts[^1]}" : host;
        }
    }
}