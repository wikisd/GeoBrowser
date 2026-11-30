# GeoBrowser

一款专为**跨境多环境防关联浏览**和**全平台视频/图片批量下载**打造的 Windows 桌面浏览器。

它不仅能让你浏览器的**公网 IP、所在地区、系统时区和语言**自动保持一致，还内置了强大的批量下载器，支持一键保存 **YouTube、TikTok、Instagram、Facebook、X (Twitter)** 的高清视频与原图。
<img width="2238" height="1217" alt="d3134702-7d2e-4a4d-9855-3ae0bcaa4e6e" src="https://github.com/user-attachments/assets/4f6cd2e6-e1c2-4a7b-bca0-6d228368858c" />

---

## 它能帮你解决什么问题？

1. **避免“IP 在国外、时间还在国内”导致的环境暴露**
   * 填好代理并点击 **「检测代理」** 后，软件会自动识别代理出口所在的国家、城市和时区，并把浏览器的**定位、时区、时间格式、语言**全部自动改成和代理一致，同时屏蔽 WebRTC 真实内网/公网 IP 泄漏。
   * **防泄漏安全门禁**：只要开启了代理模式，在点击「检测代理」成功之前，浏览器会自动拦截网页打开，防止手快在代理未就绪时直接把真实 IP 暴露出去。
2. **多开网页不卡顿、省内存**
   * 每个标签页按需加载，关闭标签页后彻底清理后台进程，长时间挂机也不会把电脑内存吃满。
3. **内置多平台媒体下载器**
   * 支持 **YouTube、TikTok、Instagram、Facebook、X (Twitter)** 链接批量粘贴下载。
   * 自动按“平台 / 博主名字 / 日期”建文件夹分类整理，不用自己一个个重命名。
   * 可直接借用当前浏览器的登录状态，需要登录才能看的帖子或高清视频也能直接下载。
4. **中英文界面随时切换**
   * 支持简体中文和 English 一键切换，所有按钮、右键菜单和下载器界面同步生效。

---

## 重要注意事项（使用前必看！）

### 1. 关于代理与“防泄漏”的正确用法（非常关键！）
很多人以为电脑上开了普通代理软件，打开浏览器就不会泄漏真实位置——**这是最常见的误区！**
* **必须使用“全协议代理”或网关型代理**：
  * 如果你只在本地开了普通的局部 HTTP 代理，浏览器底层的部分连接（如 UDP / WebRTC / DNS 查询）仍可能绕过代理直接走本地宽带，导致**IP 显示在国外，但真实网络出口或 DNS 依然暴露**。
  * **推荐做法**：使用支持**全协议转发（TCP + UDP）的代理节点**（例如软路由全局/规则网关，或支持完整 SOCKS5 / HTTP 全流量接管的本地代理端口），在 GeoBrowser 顶部代理栏填入对应的 `socks5://127.0.0.1:端口` 或 `http://127.0.0.1:端口`。
* **带账号密码的 SOCKS5 代理限制**：
  * 浏览器内核（Chromium）本身不支持直接在地址里写 `socks5://账号:密码@IP:端口`。
  * 如果你的远程节点带账号密码，请先用本地代理客户端或软路由中转成一个**本地无密码端口**（如 `socks5://127.0.0.1:7890`），再填进 GeoBrowser。
* **每次启动或换节点，务必先点「检测代理」**：
  * 只有看到顶部状态栏显示出正确的**出口 IP、国家地区和时区**后，浏览器的时区和定位才会完成自动对齐；没点检测前浏览器会自动锁住网页不让访问，这是正常的防泄漏保护。

### 2. 首次使用下载功能前，先装好下载组件
* 为了控制安装包体积，软件本身不打包下载引擎。
* 首次使用下载功能前，请双击运行文件夹里的 **`首次打开环境下载.bat`**，或者打开软件里的 **下载管理器 -> 点击「一键更新组件」**，等它自动把 `yt-dlp`、`gallery-dl` 和 `ffmpeg` 下载完成即可。

---

## 快速上手步骤

1. **下载解压**：在右侧 **[Releases](../../releases)** 下载最新压缩包，解压到任意文件夹（建议放 D 盘，例如 `D:\GeoBrowser`，不要放在桌面或 C 盘需要管理员权限的目录）。
2. **安装运行环境**（如双击打不开再装）：
   * 需要电脑安装 **.NET 10.0 Desktop Runtime (x64)**（[微软官方下载](https://dotnet.microsoft.com/download/dotnet/10.0)）和 **WebView2 Runtime**（Win11 自带，Win10 如提示缺少按提示安装即可）。
3. **初始化下载引擎**：双击运行目录里的 **`首次打开环境下载.bat`**，等待命令行窗口自动下载完 3 个核心工具。
4. **启动使用**：
   * 双击 **`GeoBrowser.exe`** 打开浏览器。
   * 在顶部填入代理地址（不挂代理可直接选 `直连`）-> 点击 **「检测代理」** -> 顶部显示出口 IP 与时区后即可正常上网或点击 **「下载管理器」** 批量保存视频图片。

---

## 文件夹说明

```text
GeoBrowser/
├── GeoBrowser.exe                  # 主程序（双击它启动）
├── GeoBrowser.dll                  # 程序核心文件
├── GeoBrowser.deps.json            # 运行依赖配置
├── GeoBrowser.runtimeconfig.json   # .NET 环境配置
├── runtimes/                       # 浏览器内核运行库
├── Microsoft.Web.WebView2.*.dll    # 浏览器控件支持文件
├── 首次打开环境下载.bat             # 第一次用之前双击它，自动下载视频下载器组件
├── README.txt                      # 本地简易说明
└── Tools/                          # 存放 yt-dlp / gallery-dl / ffmpeg（运行脚本后自动生成）
```

## 免责声明
本工具仅用于个人学习、网络环境测试及合规的公开媒体资料个人收藏归档。使用时请遵守当地法律法规及各平台的用户协议，切勿用于任何违规用途。

# GeoBrowser

A Windows desktop browser designed specifically for **cross-border, multi-environment browsing** (with anti-detection/anti-linking features) and **bulk downloading of videos and images** from various platforms.

Beyond ensuring that your browser’s **public IP, geographic location, system time zone, and language** remain perfectly aligned, it features a powerful built-in bulk downloader. This allows you to save high-definition videos and original-quality images from **YouTube, TikTok, Instagram, Facebook, and X (Twitter)** with a single click.

---

## What problems does it solve?

1. **Prevents "environment leaks" (e.g., an overseas IP address paired with a local system time)**
* Once you’ve configured your proxy and clicked **"Detect Proxy,"** the software automatically identifies the proxy’s country, city, and time zone. It then syncs your browser’s **geolocation, time zone, time format, and language** to match the proxy, while simultaneously blocking WebRTC leaks that could otherwise expose your actual local or public IP address. 
* **Security Safeguard:** When proxy mode is enabled, the browser prevents any web pages from loading until the "Detect Proxy" check is successfully completed—ensuring you don’t accidentally expose your real IP address before the proxy is ready.
2. **Efficient performance with multiple tabs (low memory usage)**
* Each tab loads only what is necessary, and background processes are thoroughly cleared when a tab is closed—preventing your computer’s memory from becoming overloaded, even during long sessions.
3. **Built-in multi-platform media downloader**
* Supports bulk downloading via pasted links from **YouTube, TikTok, Instagram, Facebook, and X (Twitter)**. 
* Automatically organizes files into folders based on "Platform / Creator Name / Date," eliminating the need for manual renaming. 
* Leverages your current browser login session, allowing you to download posts or high-definition videos that would otherwise require a user account to access.
4. **Seamless switching between Chinese and English interfaces**
* Easily toggle between Simplified Chinese and English; all buttons, right-click menus, and the downloader interface update instantly. ---

## Important Notes (Must Read Before Use!)

### 1. Proper Use of Proxies and "Leak Prevention" (Crucial!)
Many users mistakenly believe that simply running a standard proxy application on their computer prevents their real location from being exposed while browsing—**this is a very common misconception!**
* **You must use a "full-protocol proxy" or a gateway-level proxy:**
* If you only enable a basic, local HTTP proxy, certain low-level browser connections (such as UDP, WebRTC, or DNS queries) may bypass the proxy and connect directly via your local internet service. This can result in a scenario where your **IP address appears to be in another country, while your actual network exit point or DNS requests remain exposed.**
* **Recommended approach:** Use a proxy node that supports **full-protocol forwarding (TCP + UDP)**—for example, via a "soft router" (gateway) configured for global or rule-based routing, or a local proxy client that handles full-traffic redirection (SOCKS5/HTTP). Enter the corresponding proxy address (e.g., `socks5://127.0.0.1:port` or `http://127.0.0.1:port`) into the proxy field at the top of GeoBrowser.
* **Limitations regarding SOCKS5 proxies with authentication (username/password):**
* The browser engine (Chromium) does not natively support proxy addresses formatted as `socks5://username:password@IP:port`. 
* If your remote proxy node requires a username and password, please first use a local proxy client or a soft router to relay the connection to a **local, password-free port** (e.g., `socks5://127.0.0.1:7890`), then enter that into GeoBrowser.
* **Always click "Check Proxy" after launching the application or switching proxy nodes:**
* The browser’s timezone and geolocation settings will only automatically synchronize once the correct **exit IP, country/region, and timezone** are displayed in the status bar at the top. Before this check is performed, the browser will automatically block access to websites—this is an intentional security feature designed to prevent data leaks.

### 2. Install the download component before using the download feature for the first time
* To keep the software's installation package size small, the download engine is not included by default. * Before using the download feature for the first time, please double-click and run **`首次打开环境下载.bat`** (Initial Environment Setup) located in the folder, or go to **Download Manager** within the software and click **"Update All Components."** Wait for the program to automatically download `yt-dlp`, `gallery-dl`, and `ffmpeg`.

---

## Quick Start Guide

1. **Download and Extract**: Download the latest archive from the **[Releases](../../releases)** section on the right and extract it to a folder of your choice (placing it on the D: drive—e.g., `D:\GeoBrowser`—is recommended; avoid your desktop or directories on the C: drive that require administrator privileges).
2. **Install Runtime Environment** (only necessary if the application fails to launch):
* Ensure that **.NET 10.0 Desktop Runtime (x64)** ([download from Microsoft](https://dotnet.microsoft.com/download/dotnet/10.0)) and **WebView2 Runtime** are installed on your computer. (WebView2 is included by default in Windows 11; for Windows 10, simply follow any on-screen prompts if it is missing.)
3. **Initialize Download Engine**: Double-click **`首次打开环境下载.bat`** in the directory and wait for the command-line window to finish downloading the three core tools.
4. **Launch and Use**:
* Double-click **`GeoBrowser.exe`** to open the browser. 
* Enter your proxy address at the top (or select "Direct Connection" if you are not using a proxy), then click **"Test Proxy."** Once your exit IP and time zone appear at the top, you can browse the web normally or use the **"Download Manager"** to batch-save videos and images. ---

## Folder Contents

```text
GeoBrowser/
├── GeoBrowser.exe                  # Main application (double-click to launch)
├── GeoBrowser.dll                  # Core application file
├── GeoBrowser.deps.json            # Runtime dependency configuration
├── GeoBrowser.runtimeconfig.json   # .NET environment configuration
├── runtimes/                       # Browser engine runtime libraries
├── Microsoft.Web.WebView2.*.dll    # Support files for the browser control
├── 首次打开环境下载.bat             # Double-click this before first use to automatically download video downloader components
├── README.txt                      # Basic local instructions
└── Tools/                          # Directory for yt-dlp / gallery-dl / ffmpeg (automatically generated after running the script)
```
## Disclaimer
This tool is intended solely for personal study, network environment testing, and the archiving of publicly available media for personal use. Please ensure compliance with all local laws, regulations, and the terms of service of the respective platforms. Do not use this tool for any illicit or unauthorized purposes.
