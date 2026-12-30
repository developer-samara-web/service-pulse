using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;

namespace ServiceChecker
{
    static class Verdicts
    {
        public const string Ok = "ok";
        public const string Slow = "slow";
        public const string DnsFail = "dns_fail";
        public const string DnsBlocked = "dns_blocked";
        public const string TcpBlocked = "tcp_blocked";
        public const string TlsBlocked = "tls_blocked";
        public const string Mitm = "mitm";
        public const string HttpBlocked = "http_blocked";
        public const string HttpError = "http_error";
        public const string Error = "error";

        public static bool IsBlocked(string v)
        {
            return v == DnsBlocked || v == TcpBlocked || v == TlsBlocked || v == Mitm || v == HttpBlocked;
        }

        // Короткая подпись для строки списка.
        public static string Short(string v)
        {
            switch (v)
            {
                case Ok: return "доступен";
                case Slow: return "замедлен";
                case DnsFail: return "DNS не ответил";
                case DnsBlocked: return "DNS-подмена";
                case TcpBlocked: return "TCP-блок";
                case TlsBlocked: return "SNI-блок";
                case Mitm: return "подмена TLS";
                case HttpBlocked: return "блок-страница";
                case HttpError: return "HTTP ошибка";
                default: return "ошибка";
            }
        }

        // Полная подпись для подробностей.
        public static string Label(string v)
        {
            switch (v)
            {
                case Ok: return "доступен";
                case Slow: return "замедлен";
                case DnsFail: return "DNS: нет ответа";
                case DnsBlocked: return "DNS: подмена/заглушка";
                case TcpBlocked: return "TCP: блокировка";
                case TlsBlocked: return "TLS: блокировка (SNI)";
                case Mitm: return "TLS: подмена сертификата";
                case HttpBlocked: return "HTTP: блок-страница";
                case HttpError: return "HTTP: ошибка";
                default: return "ошибка";
            }
        }
    }

    class CheckResult
    {
        public string Id;
        public string Name;
        public string Host;
        public int Port;
        public bool Control;
        public List<string> Ips = new List<string>();
        public double? DnsMs;
        public double? TcpMs;
        public double? TlsMs;
        public double? TtfbMs;
        public double? SpeedMbps;
        public int? HttpStatus;
        public long SpeedBytes;
        public string CertIssuer;
        public string FinalUrl;
        public string Verdict = Verdicts.Error;
        public string Detail = "";
        public string Error = "";
    }

    static class Checker
    {
        const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

        static readonly string[] BlockMarkers = {
            "роскомнадзор", "доступ ограничен", "доступ к информационному ресурсу",
            "заблокирован", "единый реестр", "blocked by", "zapret", "blockpage"
        };

        static Checker()
        {
            ServicePointManager.DefaultConnectionLimit = 64;
            ServicePointManager.Expect100Continue = false;
            try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288; }
            catch { try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; } catch { } }
        }

        public static List<CheckResult> RunAll(List<Target> targets, Settings s, Action<CheckResult> onResult)
        {
            CheckResult[] ordered = new CheckResult[targets.Count];
            int workers = Math.Max(1, Math.Min(s.Workers, targets.Count));
            Parallel.For(0, targets.Count, new ParallelOptions { MaxDegreeOfParallelism = workers }, i =>
            {
                CheckResult res;
                try { res = Check(targets[i], s); }
                catch (Exception ex)
                {
                    res = new CheckResult
                    {
                        Id = targets[i].Id, Name = targets[i].Name, Host = targets[i].Host,
                        Port = targets[i].Port, Control = targets[i].Control,
                        Verdict = Verdicts.Error,
                        Detail = "внутренняя ошибка проверки: " + ex.Message,
                        Error = ex.Message
                    };
                }
                ordered[i] = res;
                if (onResult != null) onResult(res);
            });
            return new List<CheckResult>(ordered);
        }

        public static CheckResult Check(Target t, Settings s)
        {
            // Если для цели уже известны IP (например, через DoH), проверяем по ним:
            // системный DNS может быть заблокирован/подменён, а обход SNI всё равно работает.
            if (t.FixedIps != null && t.FixedIps.Count > 0) return CheckViaFixedIps(t, s);

            var r = new CheckResult { Id = t.Id, Name = t.Name, Host = t.Host, Port = t.Port, Control = t.Control };
            int timeoutMs = (int)Math.Max(1000, s.Timeout * 1000);

            // 1. DNS -----------------------------------------------------------
            Stopwatch sw = Stopwatch.StartNew();
            IPAddress[] addrs;
            try
            {
                Task<IPAddress[]> task = Task.Run(() => Dns.GetHostAddresses(t.Host));
                if (!task.Wait(timeoutMs))
                {
                    r.Verdict = Verdicts.DnsFail;
                    r.Detail = "DNS не ответил за " + s.Timeout.ToString("0.#", CultureInfo.InvariantCulture) + " с";
                    return r;
                }
                addrs = task.Result;
                r.DnsMs = sw.Elapsed.TotalMilliseconds;
            }
            catch (AggregateException ae)
            {
                r.DnsMs = sw.Elapsed.TotalMilliseconds;
                Exception inner = ae.InnerException ?? ae;
                r.Verdict = Verdicts.DnsFail;
                r.Detail = "DNS не смог разрешить имя: " + inner.Message;
                r.Error = inner.Message;
                return r;
            }

            var ips = new List<IPAddress>();
            foreach (IPAddress a in addrs) if (!ips.Contains(a)) ips.Add(a);
            // Сначала IPv4: при отсутствии IPv6-маршрута проверка не должна упираться в него.
            ips.Sort(delegate(IPAddress a, IPAddress b)
            {
                int fa = a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1;
                int fb = b.AddressFamily == AddressFamily.InterNetwork ? 0 : 1;
                return fa.CompareTo(fb);
            });

            if (ips.Count == 0)
            {
                r.Verdict = Verdicts.DnsFail;
                r.Detail = "DNS вернул пустой ответ";
                return r;
            }

            var stubs = new List<string>();
            foreach (IPAddress ip in ips)
            {
                r.Ips.Add(ip.ToString());
                if (IsStubIp(ip)) stubs.Add(ip.ToString());
            }
            if (stubs.Count > 0)
            {
                r.Verdict = Verdicts.DnsBlocked;
                r.Detail = "DNS вернул служебный адрес " + string.Join(", ", stubs.ToArray()) +
                           " — вероятна подмена ответа или заглушка провайдера";
                return r;
            }

            // 2. TCP -----------------------------------------------------------
            double tcpMs;
            Exception tcpErr;
            TcpClient tcp = ConnectAny(ips, t.Port, timeoutMs, out tcpMs, out tcpErr);
            if (tcp == null)
            {
                r.TcpMs = tcpMs;
                r.Verdict = Verdicts.TcpBlocked;
                r.Detail = DescribeTcpError(tcpErr);
                r.Error = tcpErr != null ? tcpErr.Message : "";
                return r;
            }
            r.TcpMs = tcpMs;

            // 3. TLS (SNI + проверка сертификата) ------------------------------
            bool certOk = true;
            string certIssuer = null;
            SslStream ssl = null;
            sw = Stopwatch.StartNew();
            try
            {
                tcp.ReceiveTimeout = timeoutMs;
                tcp.SendTimeout = timeoutMs;
                ssl = new SslStream(tcp.GetStream(), false, delegate(object sender, X509Certificate cert, X509Chain chain, SslPolicyErrors errors)
                {
                    certOk = errors == SslPolicyErrors.None;
                    try
                    {
                        X509Certificate2 c2 = cert as X509Certificate2;
                        if (c2 != null)
                        {
                            certIssuer = c2.GetNameInfo(X509NameType.SimpleName, true);
                            if (string.IsNullOrEmpty(certIssuer)) certIssuer = c2.Issuer;
                        }
                        else if (cert != null) certIssuer = cert.Issuer;
                    }
                    catch { }
                    return certOk;
                });
                ssl.AuthenticateAsClient(t.Host, null, SslProtocols.Tls12, false);
                r.TlsMs = sw.Elapsed.TotalMilliseconds;
                r.CertIssuer = certIssuer;
            }
            catch (Exception ex)
            {
                r.TlsMs = sw.Elapsed.TotalMilliseconds;
                r.CertIssuer = certIssuer;
                try { tcp.Close(); } catch { }
                if (!certOk)
                {
                    r.Verdict = Verdicts.Mitm;
                    r.Detail = "сертификат не прошёл проверку — возможна подмена (MITM): " + FirstLine(ex.Message);
                    r.Error = ex.Message;
                }
                else
                {
                    string verdict;
                    string detail;
                    ClassifyTlsError(ex, out verdict, out detail);
                    r.Verdict = verdict;
                    r.Detail = detail;
                    r.Error = ex.Message;
                }
                return r;
            }
            finally
            {
                try { if (ssl != null) ssl.Dispose(); } catch { }
                try { tcp.Close(); } catch { }
            }

            // 4. HTTP ----------------------------------------------------------
            HttpWebRequest req = CreateRequest(t.Url, timeoutMs);
            byte[] body = new byte[0];
            sw = Stopwatch.StartNew();
            try
            {
                using (WebResponse resp = req.GetResponse())
                {
                    r.TtfbMs = sw.Elapsed.TotalMilliseconds;
                    HttpWebResponse hr = (HttpWebResponse)resp;
                    r.HttpStatus = (int)hr.StatusCode;
                    r.FinalUrl = hr.ResponseUri != null ? hr.ResponseUri.ToString() : t.Url;
                    body = ReadUpTo(resp.GetResponseStream(), 65536);
                }
            }
            catch (WebException we)
            {
                r.TtfbMs = sw.Elapsed.TotalMilliseconds;
                HttpWebResponse hr = we.Response as HttpWebResponse;
                if (hr != null)
                {
                    r.HttpStatus = (int)hr.StatusCode;
                    r.FinalUrl = hr.ResponseUri != null ? hr.ResponseUri.ToString() : t.Url;
                    try { body = ReadUpTo(hr.GetResponseStream(), 65536); } catch { }
                    try { hr.Close(); } catch { }
                }
                else
                {
                    r.Error = we.Message;
                    switch (we.Status)
                    {
                        case WebExceptionStatus.Timeout:
                            r.Verdict = Verdicts.HttpBlocked;
                            r.Detail = "таймаут HTTP-запроса";
                            break;
                        case WebExceptionStatus.ConnectFailure:
                            r.Verdict = Verdicts.HttpBlocked;
                            r.Detail = "не удалось установить HTTP-соединение: " + FirstLine(we.Message);
                            break;
                        case WebExceptionStatus.ConnectionClosed:
                        case WebExceptionStatus.ReceiveFailure:
                        case WebExceptionStatus.SendFailure:
                        case WebExceptionStatus.KeepAliveFailure:
                        case WebExceptionStatus.SecureChannelFailure:
                            r.Verdict = Verdicts.HttpBlocked;
                            r.Detail = "соединение оборвано при HTTP-запросе — вероятна фильтрация трафика";
                            break;
                        default:
                            r.Verdict = Verdicts.Error;
                            r.Detail = "ошибка HTTP-запроса: " + FirstLine(we.Message);
                            break;
                    }
                    return r;
                }
            }
            catch (Exception ex)
            {
                r.TtfbMs = sw.Elapsed.TotalMilliseconds;
                r.Error = ex.Message;
                r.Verdict = Verdicts.HttpBlocked;
                r.Detail = "соединение оборвано при HTTP-запросе — вероятна фильтрация трафика";
                return r;
            }

            ApplyHttpVerdict(r, body);

            // 5. Скорость (по желанию) -----------------------------------------
            if (s.Speed && r.Verdict == Verdicts.Ok && (r.HttpStatus ?? 0) < 400)
            {
                try
                {
                    HttpWebRequest sreq = CreateRequest(t.SpeedTestUrl, timeoutMs);
                    sreq.Accept = "*/*";
                    sreq.Headers.Add("Range", "bytes=0-" + (s.SpeedBytes - 1).ToString(CultureInfo.InvariantCulture));
                    using (WebResponse resp = sreq.GetResponse())
                    using (Stream stream = resp.GetResponseStream())
                    {
                        byte[] buf = new byte[65536];
                        long total = 0;
                        Stopwatch sp = Stopwatch.StartNew();
                        double firstByteAt = -1;
                        while (total < s.SpeedBytes)
                        {
                            int want = (int)Math.Min(buf.Length, s.SpeedBytes - total);
                            int n = stream.Read(buf, 0, want);
                            if (n <= 0) break;
                            if (firstByteAt < 0) firstByteAt = sp.Elapsed.TotalMilliseconds;
                            total += n;
                        }
                        r.SpeedBytes = total;
                        double elapsed = sp.Elapsed.TotalMilliseconds - (firstByteAt < 0 ? 0 : firstByteAt);
                        if (total >= 20000 && elapsed > 0)
                        {
                            double mbps = total * 8.0 / (elapsed / 1000.0) / 1e6;
                            r.SpeedMbps = mbps;
                            if (mbps < s.MinSpeed)
                            {
                                r.Verdict = Verdicts.Slow;
                                r.Detail = "скорость " + mbps.ToString("0.00", CultureInfo.InvariantCulture) +
                                           " Мбит/с ниже порога " + s.MinSpeed.ToString("g", CultureInfo.InvariantCulture) +
                                           " Мбит/с (загрузка " + total + " байт)";
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    r.Detail = Append(r.Detail, "тест скорости не удался: " + FirstLine(ex.Message));
                }
            }

            return r;
        }

        // Проверка цели по заранее известным IP (без системного DNS).
        // Подключение идёт на фиксированный IP, но TLS SNI и заголовок Host — исходное имя,
        // поэтому обход DPI (winws2) видит тот же SNI, что и обычный браузер.
        static CheckResult CheckViaFixedIps(Target t, Settings s)
        {
            var r = new CheckResult { Id = t.Id, Name = t.Name, Host = t.Host, Port = t.Port, Control = t.Control };
            int timeoutMs = (int)Math.Max(1000, s.Timeout * 1000);
            r.DnsMs = 0;

            var ips = new List<IPAddress>();
            foreach (IPAddress a in t.FixedIps) if (a != null && !ips.Contains(a)) ips.Add(a);
            // Сначала IPv4: при отсутствии IPv6-маршрута проверка не должна упираться в него.
            ips.Sort(delegate(IPAddress a, IPAddress b)
            {
                int fa = a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1;
                int fb = b.AddressFamily == AddressFamily.InterNetwork ? 0 : 1;
                return fa.CompareTo(fb);
            });
            if (ips.Count == 0)
            {
                r.Verdict = Verdicts.DnsFail;
                r.Detail = "нет IP-адресов для проверки";
                return r;
            }

            var stubs = new List<string>();
            foreach (IPAddress ip in ips)
            {
                r.Ips.Add(ip.ToString());
                if (IsStubIp(ip)) stubs.Add(ip.ToString());
            }
            if (stubs.Count > 0)
            {
                r.Verdict = Verdicts.DnsBlocked;
                r.Detail = "DNS вернул служебный адрес " + string.Join(", ", stubs.ToArray()) +
                           " — вероятна подмена ответа или заглушка провайдера";
                return r;
            }

            // 2. TCP -----------------------------------------------------------
            double tcpMs;
            Exception tcpErr;
            TcpClient tcp = ConnectAny(ips, t.Port, timeoutMs, out tcpMs, out tcpErr);
            if (tcp == null)
            {
                r.TcpMs = tcpMs;
                r.Verdict = Verdicts.TcpBlocked;
                r.Detail = DescribeTcpError(tcpErr);
                r.Error = tcpErr != null ? tcpErr.Message : "";
                return r;
            }
            r.TcpMs = tcpMs;

            // 3. TLS (SNI + проверка сертификата) ------------------------------
            bool certOk = true;
            string certIssuer = null;
            SslStream ssl = null;
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                tcp.ReceiveTimeout = timeoutMs;
                tcp.SendTimeout = timeoutMs;
                ssl = new SslStream(tcp.GetStream(), false, delegate(object sender, X509Certificate cert, X509Chain chain, SslPolicyErrors errors)
                {
                    certOk = errors == SslPolicyErrors.None;
                    try
                    {
                        X509Certificate2 c2 = cert as X509Certificate2;
                        if (c2 != null)
                        {
                            certIssuer = c2.GetNameInfo(X509NameType.SimpleName, true);
                            if (string.IsNullOrEmpty(certIssuer)) certIssuer = c2.Issuer;
                        }
                        else if (cert != null) certIssuer = cert.Issuer;
                    }
                    catch { }
                    return certOk;
                });
                ssl.AuthenticateAsClient(t.Host, null, SslProtocols.Tls12, false);
                r.TlsMs = sw.Elapsed.TotalMilliseconds;
                r.CertIssuer = certIssuer;
            }
            catch (Exception ex)
            {
                r.TlsMs = sw.Elapsed.TotalMilliseconds;
                r.CertIssuer = certIssuer;
                try { if (ssl != null) ssl.Dispose(); } catch { }
                try { tcp.Close(); } catch { }
                if (!certOk)
                {
                    r.Verdict = Verdicts.Mitm;
                    r.Detail = "сертификат не прошёл проверку — возможна подмена (MITM): " + FirstLine(ex.Message);
                    r.Error = ex.Message;
                }
                else
                {
                    string verdict;
                    string detail;
                    ClassifyTlsError(ex, out verdict, out detail);
                    r.Verdict = verdict;
                    r.Detail = detail;
                    r.Error = ex.Message;
                }
                return r;
            }

            // 4. HTTP поверх уже открытого TLS-соединения ----------------------
            try
            {
                string path = string.IsNullOrEmpty(t.Path) ? "/" : t.Path;
                if (!path.StartsWith("/")) path = "/" + path;
                string hostHeader = t.Port == 443 ? t.Host : t.Host + ":" + t.Port.ToString(CultureInfo.InvariantCulture);
                string request =
                    "GET " + path + " HTTP/1.1\r\n" +
                    "Host: " + hostHeader + "\r\n" +
                    "User-Agent: " + UserAgent + "\r\n" +
                    "Accept: text/html,application/xhtml+xml,application/json;q=0.9,*/*;q=0.8\r\n" +
                    "Accept-Language: ru-RU,ru;q=0.9,en;q=0.8\r\n" +
                    "Accept-Encoding: identity\r\n" +
                    "Connection: close\r\n\r\n";
                byte[] reqBytes = Encoding.ASCII.GetBytes(request);
                sw = Stopwatch.StartNew();
                ssl.Write(reqBytes, 0, reqBytes.Length);
                ssl.Flush();

                var raw = new MemoryStream();
                byte[] buf = new byte[8192];
                while (raw.Length < 73728) // заголовки + до 64 КБ тела
                {
                    int n = ssl.Read(buf, 0, buf.Length);
                    if (r.TtfbMs == null) r.TtfbMs = sw.Elapsed.TotalMilliseconds;
                    if (n <= 0) break;
                    raw.Write(buf, 0, n);
                }
                if (r.TtfbMs == null) r.TtfbMs = sw.Elapsed.TotalMilliseconds;

                byte[] all = raw.ToArray();
                int headerEnd = FindHeaderEnd(all);
                string head = headerEnd >= 0 ? Encoding.ASCII.GetString(all, 0, headerEnd) : Encoding.ASCII.GetString(all);
                int status;
                if (!TryParseHttpStatus(head, out status))
                {
                    r.Error = "сервер вернул некорректный HTTP-ответ";
                    r.Verdict = Verdicts.HttpBlocked;
                    r.Detail = "соединение оборвано при HTTP-запросе — вероятна фильтрация трафика";
                    return r;
                }
                r.HttpStatus = status;
                r.FinalUrl = t.Url;
                byte[] body = new byte[0];
                if (headerEnd >= 0)
                {
                    int bodyStart = headerEnd + 4;
                    int bodyLen = Math.Min(65536, all.Length - bodyStart);
                    if (bodyLen > 0)
                    {
                        body = new byte[bodyLen];
                        Array.Copy(all, bodyStart, body, 0, bodyLen);
                    }
                }
                ApplyHttpVerdict(r, body);
                return r;
            }
            catch (Exception ex)
            {
                if (r.TtfbMs == null) r.TtfbMs = sw.Elapsed.TotalMilliseconds;
                r.Error = ex.Message;
                r.Verdict = Verdicts.HttpBlocked;
                bool timeout = false;
                for (Exception e = ex; e != null; e = e.InnerException)
                {
                    SocketException se = e as SocketException;
                    if (e is TimeoutException || (se != null && se.SocketErrorCode == SocketError.TimedOut))
                    {
                        timeout = true;
                        break;
                    }
                }
                r.Detail = timeout
                    ? "таймаут HTTP-запроса"
                    : "соединение оборвано при HTTP-запросе — вероятна фильтрация трафика";
                return r;
            }
            finally
            {
                try { if (ssl != null) ssl.Dispose(); } catch { }
                try { tcp.Close(); } catch { }
            }
        }

        // ------------------------------------------------------------------
        // Вспомогательные методы
        // ------------------------------------------------------------------

        static void ApplyHttpVerdict(CheckResult r, byte[] body)
        {
            string reason = BlockReason(r.HttpStatus, body);
            if (reason != null)
            {
                r.Verdict = Verdicts.HttpBlocked;
                r.Detail = reason;
            }
            else if (r.HttpStatus.HasValue && r.HttpStatus.Value >= 500)
            {
                r.Verdict = Verdicts.HttpError;
                r.Detail = "сервер вернул HTTP " + r.HttpStatus.Value + " — похоже на проблему на стороне сервиса";
            }
            else if (r.HttpStatus.HasValue && r.HttpStatus.Value >= 400)
            {
                // 4xx без признаков заглушки — ответ настоящего сервера: сеть работает.
                r.Verdict = Verdicts.Ok;
                r.Detail = "сеть доступна, сервер ответил HTTP " + r.HttpStatus.Value +
                           " (не блок-страница; возможен антибот или ограничение по региону)";
            }
            else
            {
                r.Verdict = Verdicts.Ok;
            }
        }

        static int FindHeaderEnd(byte[] data)
        {
            for (int i = 0; i + 3 < data.Length; i++)
            {
                if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10) return i;
            }
            return -1;
        }

        static bool TryParseHttpStatus(string head, out int status)
        {
            status = 0;
            if (string.IsNullOrEmpty(head)) return false;
            string line = FirstLine(head);
            if (!line.StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase)) return false;
            int sp = line.IndexOf(' ');
            if (sp < 0) return false;
            string rest = line.Substring(sp + 1).Trim();
            if (rest.Length < 3) return false;
            return int.TryParse(rest.Substring(0, 3), NumberStyles.None, CultureInfo.InvariantCulture, out status);
        }

        static bool IsStubIp(IPAddress ip)
        {
            if (IPAddress.IsLoopback(ip)) return true;
            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                byte[] b = ip.GetAddressBytes();
                if (b[0] == 0 || b[0] == 10 || b[0] == 127) return true;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
                if (b[0] == 192 && b[1] == 168) return true;
                if (b[0] == 169 && b[1] == 254) return true;
                if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true; // CGNAT
                return false;
            }
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast) return true;
            byte[] v6 = ip.GetAddressBytes();
            bool allZero = true;
            foreach (byte x in v6) if (x != 0) { allZero = false; break; }
            if (allZero) return true;
            if ((v6[0] & 0xFE) == 0xFC) return true; // fc00::/7 (ULA)
            return false;
        }

        static TcpClient ConnectAny(List<IPAddress> ips, int port, int timeoutMs, out double ms, out Exception error)
        {
            ms = 0;
            error = null;
            int n = Math.Min(ips.Count, 3);
            Stopwatch total = Stopwatch.StartNew();
            for (int i = 0; i < n; i++)
            {
                TcpClient client = new TcpClient(ips[i].AddressFamily);
                try
                {
                    IAsyncResult ar = client.BeginConnect(ips[i], port, null, null);
                    if (ar.AsyncWaitHandle.WaitOne(timeoutMs))
                    {
                        try
                        {
                            client.EndConnect(ar);
                            ms = total.Elapsed.TotalMilliseconds;
                            return client;
                        }
                        catch (Exception ex)
                        {
                            error = ex;
                            ms = total.Elapsed.TotalMilliseconds;
                            try { client.Close(); } catch { }
                        }
                    }
                    else
                    {
                        error = new TimeoutException("таймаут подключения");
                        ms = total.Elapsed.TotalMilliseconds;
                        try { client.Close(); } catch { }
                    }
                }
                catch (Exception ex)
                {
                    error = ex;
                    ms = total.Elapsed.TotalMilliseconds;
                    try { client.Close(); } catch { }
                }
            }
            return null;
        }

        static string DescribeTcpError(Exception e)
        {
            if (e == null) return "не удалось подключиться";
            SocketException se = e as SocketException ?? (e.InnerException as SocketException);
            if (e is TimeoutException || (se != null && se.SocketErrorCode == SocketError.TimedOut))
                return "таймаут TCP-подключения — пакеты не доходят (фильтрация или блокировка)";
            if (se != null && (se.SocketErrorCode == SocketError.ConnectionReset || se.SocketErrorCode == SocketError.ConnectionAborted))
                return "сброс TCP-соединения — вероятна блокировка на стороне провайдера";
            if (se != null && se.SocketErrorCode == SocketError.AccessDenied)
                return "подключение запрещено локальным фаерволом";
            return "ошибка TCP: " + FirstLine(e.Message);
        }

        static void ClassifyTlsError(Exception ex, out string verdict, out string detail)
        {
            verdict = Verdicts.TlsBlocked;
            string msg = ex.Message ?? "";
            string low = msg.ToLowerInvariant();
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                if (e is TimeoutException)
                {
                    detail = "таймаут TLS-рукопожатия — пакеты не проходят";
                    return;
                }
                SocketException se = e as SocketException;
                if (se != null)
                {
                    if (se.SocketErrorCode == SocketError.TimedOut)
                    {
                        detail = "таймаут TLS-рукопожатия — пакеты не проходят";
                        return;
                    }
                    if (se.SocketErrorCode == SocketError.ConnectionReset || se.SocketErrorCode == SocketError.ConnectionAborted)
                    {
                        detail = "сброс соединения при TLS-рукопожатии — типичный признак SNI-фильтрации";
                        return;
                    }
                }
            }
            if (ex is AuthenticationException)
            {
                detail = "сервер оборвал TLS-рукопожатие — похоже на SNI-фильтрацию";
                return;
            }
            if (low.Contains("eof") || low.Contains("reset") || low.Contains("closed"))
            {
                detail = "соединение оборвано при TLS-рукопожатии — похоже на SNI-фильтрацию";
                return;
            }
            detail = "ошибка TLS-рукопожатия: " + FirstLine(msg);
        }

        static HttpWebRequest CreateRequest(string url, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Proxy = null;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = true;
            req.MaximumAutomaticRedirections = 5;
            req.UserAgent = UserAgent;
            req.Accept = "text/html,application/xhtml+xml,application/json;q=0.9,*/*;q=0.8";
            req.Headers.Add("Accept-Language", "ru-RU,ru;q=0.9,en;q=0.8");
            req.KeepAlive = false;
            req.AutomaticDecompression = DecompressionMethods.None;
            req.CachePolicy = new HttpRequestCachePolicy(HttpRequestCacheLevel.NoCacheNoStore);
            return req;
        }

        static byte[] ReadUpTo(Stream stream, int limit)
        {
            if (stream == null) return new byte[0];
            var ms = new MemoryStream();
            byte[] buf = new byte[8192];
            int total = 0;
            while (total < limit)
            {
                int n = stream.Read(buf, 0, Math.Min(buf.Length, limit - total));
                if (n <= 0) break;
                ms.Write(buf, 0, n);
                total += n;
            }
            return ms.ToArray();
        }

        static string BlockReason(int? status, byte[] body)
        {
            if (status == 451) return "HTTP 451 — недоступно по юридическим причинам";
            if (body == null || body.Length == 0) return null;
            string text = Encoding.UTF8.GetString(body).ToLowerInvariant();
            foreach (string m in BlockMarkers)
                if (text.Contains(m)) return "в ответе найдена заглушка («" + m + "»)";
            return null;
        }

        static string FirstLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int nl = s.IndexOfAny(new char[] { '\r', '\n' });
            return nl >= 0 ? s.Substring(0, nl) : s;
        }

        static string Append(string a, string b)
        {
            return string.IsNullOrEmpty(a) ? b : a + "; " + b;
        }
    }
}
