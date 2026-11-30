using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;

namespace MyGeoBrowser2
{
    public static class Lang
    {
        private static readonly string langConfigFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "lang_config.txt");
        private static readonly string customDictFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "languages.json");

        public static string CurrentLang { get; private set; } = "zh-CN";

        // 三大洲 12 种语言列表
        public static readonly List<(string Code, string DisplayName)> SupportedLanguages = new()
        {
            ("zh-CN", "🇨🇳 简体中文 (亚洲)"),
            ("zh-TW", "🇭🇰 繁體中文 (亚洲)"),
            ("ja",    "🇯🇵 日本語 (亚洲)"),
            ("ko",    "🇰🇷 한국어 (亚洲)"),
            ("vi",    "🇻🇳 Tiếng Việt (亚洲)"),
            ("th",    "🇹🇭 ไทย (亚洲)"),
            ("en",    "🇺🇸 English (美洲)"),
            ("es",    "🇲🇽 Español (美洲/欧洲)"),
            ("pt",    "🇧🇷 Português (美洲/欧洲)"),
            ("fr",    "🇫🇷 Français (欧洲)"),
            ("de",    "🇩🇪 Deutsch (欧洲)"),
            ("ru",    "🇷🇺 Русский (欧洲)")
        };

        private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, string>> Dict = new();
        private static readonly ConcurrentDictionary<string, byte> PendingQueue = new();
        private static readonly object fileLock = new object();
        private static string currentProxyUrl = "";

        static Lang()
        {
            try
            {
                if (File.Exists(langConfigFile))
                {
                    string val = File.ReadAllText(langConfigFile).Trim();
                    if (!string.IsNullOrEmpty(val))
                        CurrentLang = val;
                }
            }
            catch { }

            SeedBuiltinDictionary();
            LoadDictionaryFromDisk();
        }

        public static void SetProxy(string proxyUrl)
        {
            currentProxyUrl = proxyUrl ?? "";
        }

        private static void SeedBuiltinDictionary()
        {
            var builtin = new Dictionary<string, Dictionary<string, string>>
            {
                ["zh-TW"] = new()
                {
                    ["+ 新标签"] = "+ 新分頁",
                    ["关其他页"] = "關其他頁",
                    ["前往"] = "前往",
                    ["下载管理/更新"] = "下載管理/更新",
                    ["⚡ 抓本页列表"] = "⚡ 抓本頁列表",
                    ["下载当前视频"] = "下載目前影片",
                    ["检测"] = "檢測",
                    ["启用代理 (IP:端口)："] = "啟用代理 (IP:連接埠)：",
                    ["保存代理并重启"] = "儲存代理並重啟",
                    ["🔄 同步当前IP定位"] = "🔄 同步目前IP定位",
                    ["⚙️ 默认主页设置"] = "⚙️ 預設首頁設定",
                    ["🔍 测代理"] = "🔍 測代理",
                    ["译 翻译网页"] = "譯 翻譯網頁",
                    ["💡 提示：填写代理后点“保存代理并重启”生效；切换节点后点“同步当前IP定位”更新时区。"] = "💡 提示：填寫代理後點「儲存代理並重啟」生效；切換節點後點「同步目前IP定位」更新時區。"
                },
                ["ja"] = new()
                {
                    ["+ 新标签"] = "+ 新規タブ",
                    ["关其他页"] = "他を閉じる",
                    ["前往"] = "移動",
                    ["下载管理/更新"] = "ダウンロード管理",
                    ["⚡ 抓本页列表"] = "⚡ 一括抽出",
                    ["下载当前视频"] = "現在の動画を保存",
                    ["检测"] = "確認",
                    ["启用代理 (IP:端口)："] = "プロキシ有効 (IP:ポート):",
                    ["保存代理并重启"] = "保存して再起動",
                    ["🔄 同步当前IP定位"] = "🔄 IP位置同期",
                    ["⚙️ 默认主页设置"] = "⚙️ ホーム設定",
                    ["🔍 测代理"] = "🔍 接続テスト",
                    ["译 翻译网页"] = "訳 ページ翻訳",
                    ["💡 提示：填写代理后点“保存代理并重启”生效；切换节点后点“同步当前IP定位”更新时区。"] = "💡 ヒント：プロキシ入力後に「保存して再起動」で有効化；ノード切替後は「IP位置同期」で時差を更新します。"
                },
                ["ko"] = new()
                {
                    ["+ 新标签"] = "+ 새 탭",
                    ["关其他页"] = "다른 탭 닫기",
                    ["前往"] = "이동",
                    ["下载管理/更新"] = "다운로드 관리",
                    ["⚡ 抓本页列表"] = "⚡ 목록 추출",
                    ["下载当前视频"] = "현재 영상 저장",
                    ["检测"] = "확인",
                    ["启用代理 (IP:端口)："] = "프록시 사용 (IP:포트):",
                    ["保存代理并重启"] = "저장 및 재시작",
                    ["🔄 同步当前IP定位"] = "🔄 IP 위치 동기화",
                    ["⚙️ 默认主页设置"] = "⚙️ 시작 페이지",
                    ["🔍 测代理"] = "🔍 프록시 테스트",
                    ["译 翻译网页"] = "번역 웹페이지",
                    ["💡 提示：填写代理后点“保存代理并重启”生效；切换节点后点“同步当前IP定位”更新时区。"] = "💡 팁: 프록시 입력 후 '저장 및 재시작'을 눌러 적용하고, 노드 변경 후 'IP 위치 동기화'를 클릭하세요."
                },
                ["vi"] = new()
                {
                    ["+ 新标签"] = "+ Tab mới",
                    ["关其他页"] = "Đóng tab khác",
                    ["前往"] = "Đi",
                    ["下载管理/更新"] = "Quản lý tải",
                    ["⚡ 抓本页列表"] = "⚡ Trích xuất",
                    ["下载当前视频"] = "Tải video này",
                    ["检测"] = "Kiểm tra",
                    ["启用代理 (IP:端口)："] = "Bật Proxy (IP:Cổng):",
                    ["保存代理并重启"] = "Lưu & Khởi động lại",
                    ["🔄 同步当前IP定位"] = "🔄 Đồng bộ IP",
                    ["⚙️ 默认主页设置"] = "⚙️ Trang chủ",
                    ["🔍 测代理"] = "🔍 Thử Proxy",
                    ["译 翻译网页"] = "Dịch trang",
                    ["💡 提示：填写代理后点“保存代理并重启”生效；切换节点后点“同步当前IP定位”更新时区。"] = "💡 Mẹo: Nhấn 'Lưu & Khởi động lại' để áp dụng proxy; nhấn 'Đồng bộ IP' sau khi đổi node."
                },
                ["th"] = new()
                {
                    ["+ 新标签"] = "+ แท็บใหม่",
                    ["关其他页"] = "ปิดแท็บอื่น",
                    ["前往"] = "ไป",
                    ["下载管理/更新"] = "จัดการดาวน์โหลด",
                    ["⚡ 抓本页列表"] = "⚡ ดึงรายการ",
                    ["下载当前视频"] = "โหลดวิดีโอนี้",
                    ["检测"] = "ตรวจสอบ",
                    ["启用代理 (IP:端口)："] = "เปิดพร็อกซี (IP:พอร์ต):",
                    ["保存代理并重启"] = "บันทึกและรีสตาร์ท",
                    ["🔄 同步当前IP定位"] = "🔄 ซิงค์ IP",
                    ["⚙️ 默认主页设置"] = "⚙️ หน้าแรก",
                    ["🔍 测代理"] = "🔍 ทดสอบพร็อกซี",
                    ["译 翻译网页"] = "แปลหน้าเว็บ",
                    ["💡 提示：填写代理后点“保存代理并重启”生效；切换节点后点“同步当前IP定位”更新时区。"] = "💡 คำแนะนำ: กด 'บันทึกและรีสตาร์ท' เพื่อใช้พร็อกซีและเขตเวลา; กด 'ซิงค์ IP' หลังเปลี่ยนโหนด"
                },
                ["es"] = new()
                {
                    ["+ 新标签"] = "+ Pestaña",
                    ["关其他页"] = "Cerrar otras",
                    ["前往"] = "Ir",
                    ["下载管理/更新"] = "Descargas",
                    ["⚡ 抓本页列表"] = "⚡ Extraer",
                    ["下载当前视频"] = "Descargar",
                    ["检测"] = "Verificar",
                    ["启用代理 (IP:端口)："] = "Proxy (IP:Puerto):",
                    ["保存代理并重启"] = "Guardar y reiniciar",
                    ["🔄 同步当前IP定位"] = "🔄 Sincronizar IP",
                    ["⚙️ 默认主页设置"] = "⚙️ Inicio",
                    ["🔍 测代理"] = "🔍 Probar Proxy",
                    ["译 翻译网页"] = "Traducir web",
                    ["💡 提示：填写代理后点“保存代理并重启”生效；切换节点后点“同步当前IP定位”更新时区。"] = "💡 Consejo: Haz clic en 'Guardar y reiniciar' para aplicar proxy; usa 'Sincronizar IP' al cambiar de nodo."
                },
                ["pt"] = new()
                {
                    ["+ 新标签"] = "+ Nova aba",
                    ["关其他页"] = "Fechar outras",
                    ["前往"] = "Ir",
                    ["下载管理/更新"] = "Downloads",
                    ["⚡ 抓本页列表"] = "⚡ Extrair",
                    ["下载当前视频"] = "Baixar vídeo",
                    ["检测"] = "Verificar",
                    ["启用代理 (IP:端口)："] = "Proxy (IP:Porta):",
                    ["保存代理并重启"] = "Salvar e reiniciar",
                    ["🔄 同步当前IP定位"] = "🔄 Sincronizar IP",
                    ["⚙️ 默认主页设置"] = "⚙️ Início",
                    ["🔍 测代理"] = "🔍 Testar Proxy",
                    ["译 翻译网页"] = "Traduzir página",
                    ["💡 提示：填写代理后点“保存代理并重启”生效；切换节点后点“同步当前IP定位”更新时区。"] = "💡 Dica: Clique em 'Salvar e reiniciar' para ativar proxy; clique em 'Sincronizar IP' após trocar de nó."
                },
                ["fr"] = new()
                {
                    ["+ 新标签"] = "+ Onglet",
                    ["关其他页"] = "Fermer autres",
                    ["前往"] = "Aller",
                    ["下载管理/更新"] = "Téléchargements",
                    ["⚡ 抓本页列表"] = "⚡ Extraire",
                    ["下载当前视频"] = "Télécharger",
                    ["检测"] = "Vérifier",
                    ["启用代理 (IP:端口)："] = "Proxy (IP:Port):",
                    ["保存代理并重启"] = "Enregistrer",
                    ["🔄 同步当前IP定位"] = "🔄 Synchro IP",
                    ["⚙️ 默认主页设置"] = "⚙️ Accueil",
                    ["🔍 测代理"] = "🔍 Tester Proxy",
                    ["译 翻译网页"] = "Traduire page",
                    ["💡 提示：填写代理后点“保存代理并重启”生效；切换节点后点“同步当前IP定位”更新时区。"] = "💡 Astuce : Cliquez sur 'Enregistrer' pour appliquer le proxy ; cliquez sur 'Synchro IP' après changement de nœud."
                },
                ["de"] = new()
                {
                    ["+ 新标签"] = "+ Neuer Tab",
                    ["关其他页"] = "Andere schließen",
                    ["前往"] = "Los",
                    ["下载管理/更新"] = "Downloads",
                    ["⚡ 抓本页列表"] = "⚡ Extrahieren",
                    ["下载当前视频"] = "Video laden",
                    ["检测"] = "Prüfen",
                    ["启用代理 (IP:端口)："] = "Proxy (IP:Port):",
                    ["保存代理并重启"] = "Speichern",
                    ["🔄 同步当前IP定位"] = "🔄 IP-Ort synchr.",
                    ["⚙️ 默认主页设置"] = "⚙️ Startseite",
                    ["🔍 测代理"] = "🔍 Proxy testen",
                    ["译 翻译网页"] = "Seite übersetzen",
                    ["💡 提示：填写代理后点“保存代理并重启”生效；切换节点后点“同步当前IP定位”更新时区。"] = "💡 Tipp: Klicken Sie auf 'Speichern' für Proxy & Zeitzone; nach Knotenwechsel auf 'IP-Ort synchr.'."
                },
                ["ru"] = new()
                {
                    ["+ 新标签"] = "+ Вкладка",
                    ["关其他页"] = "Закрыть другие",
                    ["前往"] = "Перейти",
                    ["下载管理/更新"] = "Загрузки",
                    ["⚡ 抓本页列表"] = "⚡ Извлечь",
                    ["下载当前视频"] = "Скачать",
                    ["检测"] = "Проверка",
                    ["启用代理 (IP:端口)："] = "Прокси (IP:Порт):",
                    ["保存代理并重启"] = "Сохранить",
                    ["🔄 同步当前IP定位"] = "🔄 Синхр. IP",
                    ["⚙️ 默认主页设置"] = "⚙️ Главная",
                    ["🔍 测代理"] = "🔍 Тест прокси",
                    ["译 翻译网页"] = "Перевод стр.",
                    ["💡 提示：填写代理后点“保存代理并重启”生效；切换节点后点“同步当前IP定位”更新时区。"] = "💡 Совет: Нажмите «Сохранить» для прокси и часового пояса; после смены узла нажмите «Синхр. IP»."
                }
            };

            foreach (var langPair in builtin)
            {
                var inner = Dict.GetOrAdd(langPair.Key, _ => new ConcurrentDictionary<string, string>());
                foreach (var kv in langPair.Value)
                    inner[kv.Key] = kv.Value;
            }
        }

        private static void LoadDictionaryFromDisk()
        {
            try
            {
                if (!File.Exists(customDictFile)) return;
                string json = File.ReadAllText(customDictFile, Encoding.UTF8);
                var parsed = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(json);
                if (parsed == null) return;

                foreach (var langPair in parsed)
                {
                    var inner = Dict.GetOrAdd(langPair.Key, _ => new ConcurrentDictionary<string, string>());
                    foreach (var wordPair in langPair.Value)
                    {
                        if (!string.IsNullOrWhiteSpace(wordPair.Value))
                            inner[wordPair.Key] = wordPair.Value;
                    }
                }
            }
            catch { }
        }

        private static void SaveDictionaryToDisk()
        {
            lock (fileLock)
            {
                try
                {
                    var snapshot = new Dictionary<string, Dictionary<string, string>>();
                    foreach (var langPair in Dict)
                    {
                        snapshot[langPair.Key] = new Dictionary<string, string>(langPair.Value);
                    }

                    string outJson = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions
                    {
                        WriteIndented = true,
                        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                    });
                    File.WriteAllText(customDictFile, outJson, new UTF8Encoding(false));
                }
                catch { }
            }
        }

        public static void SetLanguage(string langCode)
        {
            CurrentLang = langCode;
            File.WriteAllText(langConfigFile, CurrentLang);
        }

        public static string T(string zh, string fallbackEn = "")
        {
            if (string.IsNullOrWhiteSpace(zh) || CurrentLang == "zh-CN")
                return zh;

            var langMap = Dict.GetOrAdd(CurrentLang, _ => new ConcurrentDictionary<string, string>());
            if (langMap.TryGetValue(zh, out var cachedTranslation) && !string.IsNullOrWhiteSpace(cachedTranslation))
            {
                return cachedTranslation;
            }

            if (CurrentLang == "en" && !string.IsNullOrWhiteSpace(fallbackEn) && fallbackEn != zh)
            {
                langMap[zh] = fallbackEn;
                SaveDictionaryToDisk();
                return fallbackEn;
            }

            EnqueueAutoTranslate(zh, CurrentLang);
            return !string.IsNullOrWhiteSpace(fallbackEn) ? fallbackEn : zh;
        }

        public static async Task<string?> TranslateTextAsync(string text, string targetLang, string sourceLang = "auto")
        {
            if (string.IsNullOrWhiteSpace(text)) return text;
            try
            {
                using var handler = ProxyHelper.CreateHandler(currentProxyUrl);
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
                client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");

                string encoded = Uri.EscapeDataString(text);
                string url = $"https://translate.googleapis.com/translate_a/single?client=gtx&sl={sourceLang}&tl={targetLang}&dt=t&q={encoded}";

                string json = await client.GetStringAsync(url);
                using var doc = JsonDocument.Parse(json);

                var sb = new StringBuilder();
                if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                {
                    var sentences = doc.RootElement[0];
                    if (sentences.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var seg in sentences.EnumerateArray())
                        {
                            if (seg.ValueKind == JsonValueKind.Array && seg.GetArrayLength() > 0)
                            {
                                sb.Append(seg[0].GetString());
                            }
                        }
                    }
                }
                string result = sb.ToString().Trim();
                return string.IsNullOrWhiteSpace(result) ? null : result;
            }
            catch
            {
                return null;
            }
        }

        private static void EnqueueAutoTranslate(string text, string targetLang)
        {
            string taskKey = $"{targetLang}::{text}";
            if (!PendingQueue.TryAdd(taskKey, 0)) return;

            Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(Random.Shared.Next(100, 500));
                    string? translated = await TranslateTextAsync(text, targetLang, "zh-CN");
                    if (!string.IsNullOrWhiteSpace(translated))
                    {
                        var langMap = Dict.GetOrAdd(targetLang, _ => new ConcurrentDictionary<string, string>());
                        langMap[text] = translated;
                        SaveDictionaryToDisk();
                    }
                }
                catch { }
                finally
                {
                    PendingQueue.TryRemove(taskKey, out _);
                }
            });
        }
    }
}