using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MyGeoBrowser2
{
    /// <summary>
    /// Centralized proxy handling for browser-side-independent HttpClient requests.
    /// Empty proxy URL means use the Windows/system proxy if configured; otherwise
    /// direct connections remain available for transparent gateway interception.
    /// </summary>
    public static class ProxyHelper
    {
        public static SocketsHttpHandler CreateHandler(string? proxyUrl = null)
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 10,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                UseProxy = true
            };

            if (string.IsNullOrWhiteSpace(proxyUrl))
            {
                // Proxy=null + UseProxy=true uses the system proxy when available.
                // If no system proxy is configured, transparent routing can still intercept direct traffic.
                handler.Proxy = null;
                return handler;
            }

            string normalized = proxyUrl.Trim();
            if (normalized.StartsWith("socks5h://", StringComparison.OrdinalIgnoreCase))
                normalized = "socks5://" + normalized.Substring("socks5h://".Length);
            else if (!normalized.Contains("://", StringComparison.Ordinal))
                normalized = "http://" + normalized;

            if (!Uri.TryCreate(normalized, UriKind.Absolute, out Uri? uri) || string.IsNullOrWhiteSpace(uri.Host))
                throw new ArgumentException("代理地址格式无效，请填写 host:port 或 socks5://host:port。", nameof(proxyUrl));

            if (uri.Scheme.Equals("socks5", StringComparison.OrdinalIgnoreCase))
            {
                if (uri.Port <= 0 || uri.Port > 65535)
                    throw new ArgumentException("SOCKS5 地址必须包含有效端口。", nameof(proxyUrl));

                handler.UseProxy = false;
                handler.ConnectCallback = (context, cancellationToken) =>
                    ConnectThroughSocks5Async(uri.DnsSafeHost, uri.Port, uri.UserInfo, context.DnsEndPoint, cancellationToken);
                return handler;
            }

            if (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
                uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
            {
                handler.Proxy = new WebProxy(uri);
                handler.UseProxy = true;
                return handler;
            }

            throw new ArgumentException("当前支持 SOCKS5、HTTP 代理，或留空使用本地/系统代理模式。", nameof(proxyUrl));
        }

        public static string? GetSystemProxyUrl(string destinationUrl)
        {
            try
            {
                if (!Uri.TryCreate(destinationUrl, UriKind.Absolute, out Uri? destination)) return null;
                IWebProxy? systemProxy = WebRequest.DefaultWebProxy;
                if (systemProxy == null || systemProxy.IsBypassed(destination)) return null;

                Uri? proxyUri = systemProxy.GetProxy(destination);
                if (proxyUri == null || proxyUri.AbsoluteUri.Equals(destination.AbsoluteUri, StringComparison.OrdinalIgnoreCase))
                    return null;
                if (proxyUri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
                    proxyUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
                    return proxyUri.AbsoluteUri;
            }
            catch { }
            return null;
        }

        private static async ValueTask<Stream> ConnectThroughSocks5Async(
            string proxyHost,
            int proxyPort,
            string proxyUriUserInfo,
            DnsEndPoint destination,
            CancellationToken cancellationToken)
        {
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            NetworkStream? stream = null;
            try
            {
                await socket.ConnectAsync(proxyHost, proxyPort, cancellationToken).ConfigureAwait(false);
                stream = new NetworkStream(socket, ownsSocket: true);

                // SOCKS5 supports both no-auth and RFC 1929 username/password authentication.
                string userInfo = proxyUriUserInfo;
                await stream.WriteAsync(new byte[] { 0x05, 0x02, 0x00, 0x02 }, cancellationToken).ConfigureAwait(false);
                byte[] greeting = new byte[2];
                await stream.ReadExactlyAsync(greeting, cancellationToken).ConfigureAwait(false);
                if (greeting[0] != 0x05)
                    throw new IOException("SOCKS5 代理握手版本无效。");
                if (greeting[1] == 0x02)
                {
                    if (string.IsNullOrEmpty(userInfo))
                        throw new IOException("SOCKS5 代理要求用户名/密码认证，请在代理地址中填写凭据。");
                    string[] credentials = userInfo.Split(new[] { ':' }, 2);
                    string username = Uri.UnescapeDataString(credentials[0]);
                    string password = credentials.Length > 1 ? Uri.UnescapeDataString(credentials[1]) : "";
                    byte[] userBytes = Encoding.UTF8.GetBytes(username);
                    byte[] passBytes = Encoding.UTF8.GetBytes(password);
                    if (userBytes.Length is < 1 or > 255 || passBytes.Length > 255)
                        throw new IOException("SOCKS5 用户名或密码长度超出协议限制。");
                    byte[] auth = new byte[3 + userBytes.Length + passBytes.Length];
                    auth[0] = 0x01;
                    auth[1] = (byte)userBytes.Length;
                    Buffer.BlockCopy(userBytes, 0, auth, 2, userBytes.Length);
                    auth[2 + userBytes.Length] = (byte)passBytes.Length;
                    Buffer.BlockCopy(passBytes, 0, auth, 3 + userBytes.Length, passBytes.Length);
                    await stream.WriteAsync(auth, cancellationToken).ConfigureAwait(false);
                    byte[] authReply = new byte[2];
                    await stream.ReadExactlyAsync(authReply, cancellationToken).ConfigureAwait(false);
                    if (authReply[0] != 0x01 || authReply[1] != 0x00)
                        throw new IOException("SOCKS5 用户名/密码认证失败。");
                }
                else if (greeting[1] != 0x00)
                {
                    throw new IOException("SOCKS5 代理选择了不支持的认证方式。");
                }

                using var request = new MemoryStream();
                request.WriteByte(0x05); // VER
                request.WriteByte(0x01); // CMD = CONNECT
                request.WriteByte(0x00); // RSV

                if (IPAddress.TryParse(destination.Host, out IPAddress? ip))
                {
                    if (ip.AddressFamily == AddressFamily.InterNetwork)
                    {
                        request.WriteByte(0x01);
                        request.Write(ip.GetAddressBytes());
                    }
                    else if (ip.AddressFamily == AddressFamily.InterNetworkV6)
                    {
                        request.WriteByte(0x04);
                        request.Write(ip.GetAddressBytes());
                    }
                    else
                    {
                        throw new IOException("SOCKS5 目标 IP 地址类型不支持。");
                    }
                }
                else
                {
                    // Send domain name to the SOCKS server for remote DNS resolution.
                    string asciiHost = new IdnMapping().GetAscii(destination.Host);
                    byte[] hostBytes = Encoding.ASCII.GetBytes(asciiHost);
                    if (hostBytes.Length is < 1 or > 255)
                        throw new IOException("SOCKS5 目标域名长度无效。");
                    request.WriteByte(0x03);
                    request.WriteByte((byte)hostBytes.Length);
                    request.Write(hostBytes);
                }

                request.WriteByte((byte)((destination.Port >> 8) & 0xFF));
                request.WriteByte((byte)(destination.Port & 0xFF));
                await stream.WriteAsync(request.ToArray(), cancellationToken).ConfigureAwait(false);

                byte[] responseHeader = new byte[4];
                await stream.ReadExactlyAsync(responseHeader, cancellationToken).ConfigureAwait(false);
                if (responseHeader[0] != 0x05)
                    throw new IOException("SOCKS5 代理返回了无效响应。");
                if (responseHeader[1] != 0x00)
                    throw new IOException($"SOCKS5 连接目标失败，代理返回代码：{responseHeader[1]}。");

                int addressLength = responseHeader[3] switch
                {
                    0x01 => 4,
                    0x04 => 16,
                    0x03 => await ReadDomainLengthAsync(stream, cancellationToken).ConfigureAwait(false),
                    _ => throw new IOException("SOCKS5 响应地址类型无效。")
                };

                if (addressLength > 0)
                {
                    byte[] boundAddress = new byte[addressLength];
                    await stream.ReadExactlyAsync(boundAddress, cancellationToken).ConfigureAwait(false);
                }
                byte[] boundPort = new byte[2];
                await stream.ReadExactlyAsync(boundPort, cancellationToken).ConfigureAwait(false);

                return stream;
            }
            catch
            {
                if (stream != null) await stream.DisposeAsync().ConfigureAwait(false);
                else socket.Dispose();
                throw;
            }
        }

        private static async Task<int> ReadDomainLengthAsync(Stream stream, CancellationToken cancellationToken)
        {
            byte[] length = new byte[1];
            await stream.ReadExactlyAsync(length, cancellationToken).ConfigureAwait(false);
            return length[0];
        }
    }
}
