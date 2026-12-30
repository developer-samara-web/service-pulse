using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ServiceChecker
{
    // Результат проверки статуса VPN и доступности IP его сервера.
    public sealed class VpnStatus
    {
        public bool VpnOn;      // найден активный VPN-адаптер
        public string Ip;       // IPv4 «сервера» VPN (шлюз/дефолтный шлюз адаптера)
        public int Reach;       // 0 — нет данных, 1 — доступен, 2 — нет ответа
        public int RttMs;       // время отклика, мс
        public string Adapter;  // имя VPN-адаптера (для подсказки)
        public VpnControlTarget Control; // способ управления VPN (служба/адаптер), null — нет
        public DateTime At;     // время последней пробы
    }

    // Определяет активные VPN-адаптеры, извлекает IP сервера VPN и проверяет его доступность.
    // Выполняет сетевые операции — вызывать из фонового потока.
    public static class VpnProbe
    {
        static readonly string[] VpnKeywords = new string[]
        {
            "vpn", "wireguard", "openvpn", "wintun", "tap-windows", "tap adapter", "tun adapter",
            "tailscale", "nordlynx", "mullvad", "proton", "outline", "amnezia", "shadowsocks",
            "v2ray", "sing-box", "clash", "mihomo", "xray", "hiddify", "nekoray", "nekobox",
            "anyconnect", "globalprotect", "fortissl", "fortinet", "softether", "zerotier",
            "warp", "hamachi", "radmin", "twingate", "ikev2", "l2tp", "sstp", "ipsec"
        };

        static bool ContainsAny(string text, string[] keys)
        {
            for (int i = 0; i < keys.Length; i++)
                if (text.IndexOf(keys[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        // Признак VPN-адаптера по типу и описанию — без учёта состояния Up,
        // чтобы находить и отключённые адаптеры (для включения VPN).
        internal static bool IsVpnAdapter(NetworkInterface nic)
        {
            try
            {
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) return false;
                string desc = ((nic.Description ?? "") + " " + (nic.Name ?? "")).ToLowerInvariant();
                bool isPppoe = desc.IndexOf("pppoe", StringComparison.Ordinal) >= 0;
                return !isPppoe && (nic.NetworkInterfaceType == NetworkInterfaceType.Ppp || ContainsAny(desc, VpnKeywords));
            }
            catch { return false; }
        }

        // VPN-адаптер: PPP (кроме PPPoE) или активный интерфейс с «vpn»-ключевыми словами
        // в имени/описании.
        static bool IsVpnNic(NetworkInterface nic)
        {
            try
            {
                return nic.OperationalStatus == OperationalStatus.Up && IsVpnAdapter(nic);
            }
            catch { return false; }
        }

        public static VpnStatus Probe()
        {
            return Probe(null);
        }

        // overrideIp — ручной IP сервера VPN: если задан и корректен, доступность
        // проверяется именно по нему (даже когда VPN-адаптер не найден).
        public static VpnStatus Probe(string overrideIp)
        {
            var s = new VpnStatus { At = DateTime.Now };
            NetworkInterface[] nics;
            try { nics = NetworkInterface.GetAllNetworkInterfaces(); }
            catch { return s; }

            var vpnNics = new List<NetworkInterface>();
            var localIps = new List<string>();
            foreach (NetworkInterface nic in nics)
            {
                try
                {
                    if (!IsVpnNic(nic)) continue;
                    vpnNics.Add(nic);
                    foreach (UnicastIPAddressInformation ua in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                            localIps.Add(ua.Address.ToString());
                    }
                }
                catch { }
            }
            s.VpnOn = vpnNics.Count > 0;
            if (vpnNics.Count > 0)
            {
                try { s.Adapter = vpnNics[0].Name; } catch { }
            }
            s.Control = VpnControl.Detect(vpnNics.Count > 0);

            // Ручной IP из настроек имеет приоритет над автоопределением.
            IPAddress manual;
            if (!string.IsNullOrWhiteSpace(overrideIp) && IPAddress.TryParse(overrideIp.Trim(), out manual))
            {
                s.Ip = manual.ToString();
                CheckReachability(s);
                return s;
            }

            if (vpnNics.Count == 0) return s;

            var ips = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> add = delegate(string v)
            {
                if (string.IsNullOrWhiteSpace(v)) return;
                IPAddress a;
                if (!IPAddress.TryParse(v.Trim(), out a)) return;
                if (a.AddressFamily != AddressFamily.InterNetwork) return;
                string t = a.ToString();
                if (t == "0.0.0.0" || t.StartsWith("127.", StringComparison.Ordinal)) return;
                if (seen.Add(t)) ips.Add(t);
            };

            // Основной источник: IPv4-шлюзы VPN-адаптеров.
            foreach (NetworkInterface nic in vpnNics)
            {
                try
                {
                    foreach (GatewayIPAddressInformation ga in nic.GetIPProperties().GatewayAddresses)
                        add(ga.Address.ToString());
                }
                catch { }
            }

            // Запасной источник: DefaultIPGateway из WMI для конфигураций с теми же локальными IP.
            if (localIps.Count > 0)
            {
                try
                {
                    using (var searcher = new ManagementObjectSearcher(
                        "SELECT IPAddress, DefaultIPGateway FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled = TRUE"))
                    using (ManagementObjectCollection col = searcher.Get())
                    {
                        foreach (ManagementBaseObject mo in col)
                        {
                            string[] addrs = mo["IPAddress"] as string[];
                            string[] gw = mo["DefaultIPGateway"] as string[];
                            if (addrs == null || gw == null) continue;
                            bool match = false;
                            foreach (string a in addrs)
                                if (localIps.Contains(a)) { match = true; break; }
                            if (!match) continue;
                            foreach (string g in gw) add(g);
                        }
                    }
                }
                catch { }
            }

            if (ips.Count == 0) return s;
            s.Ip = ips[0];
            CheckReachability(s);
            return s;
        }

        // Суммарные счётчики трафика: только по активным VPN-адаптерам, если они есть,
        // иначе по всем остальным активным интерфейсам (кроме loopback и служебных туннелей).
        public static bool ReadTraffic(out bool vpnFound, out long rx, out long tx)
        {
            vpnFound = false;
            rx = 0;
            tx = 0;
            NetworkInterface[] nics;
            try { nics = NetworkInterface.GetAllNetworkInterfaces(); }
            catch { return false; }

            var vpnList = new List<NetworkInterface>();
            var otherList = new List<NetworkInterface>();
            foreach (NetworkInterface nic in nics)
            {
                try
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    NetworkInterfaceType type = nic.NetworkInterfaceType;
                    if (type == NetworkInterfaceType.Loopback) continue;
                    string desc = ((nic.Description ?? "") + " " + (nic.Name ?? "")).ToLowerInvariant();
                    bool isPppoe = desc.IndexOf("pppoe", StringComparison.Ordinal) >= 0;
                    bool isVpn = !isPppoe && (type == NetworkInterfaceType.Ppp || ContainsAny(desc, VpnKeywords));
                    if (type == NetworkInterfaceType.Tunnel && !isVpn) continue;
                    if (isVpn) vpnList.Add(nic);
                    else otherList.Add(nic);
                }
                catch { }
            }

            vpnFound = vpnList.Count > 0;
            List<NetworkInterface> use = vpnFound ? vpnList : otherList;
            bool any = false;
            foreach (NetworkInterface nic in use)
            {
                try
                {
                    IPv4InterfaceStatistics s = nic.GetIPv4Statistics();
                    rx += s.BytesReceived;
                    tx += s.BytesSent;
                    any = true;
                }
                catch { }
            }
            return any;
        }

        // Проверяет доступность IP сервера VPN: сначала ICMP ping, затем TCP 443/80
        // (ICMP может быть закрыт на сервере).
        static void CheckReachability(VpnStatus s)
        {
            IPAddress addr;
            if (!IPAddress.TryParse(s.Ip, out addr)) { s.Reach = 0; return; }

            try
            {
                using (var ping = new Ping())
                {
                    PingReply r = ping.Send(addr, 900);
                    if (r != null && r.Status == IPStatus.Success)
                    {
                        s.Reach = 1;
                        s.RttMs = (int)r.RoundtripTime;
                        return;
                    }
                }
            }
            catch { }

            int[] ports = { 443, 80 };
            foreach (int port in ports)
            {
                try
                {
                    var sw = Stopwatch.StartNew();
                    using (var c = new TcpClient())
                    {
                        var ar = c.BeginConnect(addr, port, null, null);
                        if (ar.AsyncWaitHandle.WaitOne(800))
                        {
                            try { c.EndConnect(ar); } catch { }
                            if (c.Connected)
                            {
                                sw.Stop();
                                s.Reach = 1;
                                s.RttMs = (int)Math.Max(1, sw.ElapsedMilliseconds);
                                return;
                            }
                        }
                    }
                }
                catch { }
            }
            s.Reach = 2;
        }
    }
}
