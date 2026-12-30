using System;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using Microsoft.Win32;

namespace ServiceChecker
{
    // Цель управления VPN: туннельная служба (AmneziaWG/WireGuard), её сохранённая
    // копия или сетевой адаптер.
    public sealed class VpnControlTarget
    {
        public int Kind;        // 0 — нет, 1 — живая служба, 2 — адаптер, 3 — сохранённая служба
        public string Name;     // имя службы или адаптера
        public string ServiceName; // туннельная служба для Kind=2 (может быть null)
        public bool On;         // состояние на момент обнаружения (Running / Up)
    }

    // Управление VPN без ручных действий пользователя.
    //
    // AmneziaWG (AmneziaVPN): туннель — служба AmneziaWGTunnel$…, но её одного
    // недостаточно: клиент AmneziaVPN после поднятия службы сам добавляет пира
    // (Endpoint/ключи) через UAPI и настраивает маршруты, а при остановке службы
    // обнаруживает backendFailure и удаляет её. Поэтому для AmneziaVPN включение
    // и выключение выполняются через кнопку подключения самого клиента
    // (UI Automation: AutomationId содержит «ConnectButton», не зависит от языка).
    // Клиент при этом остаётся в согласованном состоянии («Подключено» ↔
    // «Подключиться»). Если клиент не запущен, он запускается; если нужно
    // выключить VPN без запущенного клиента — просто останавливается служба.
    //
    // WireGuard и другие службы: остановка/запуск туннельной службы; если клиент
    // удалил службу, она пересоздаётся из сохранённой в DPAPI команды ImagePath.
    // VPN без туннельной службы: admin=disable/enable активного VPN-адаптера.
    public static class VpnControl
    {
        static readonly string[] ServicePrefixes = { "AmneziaWGTunnel$", "WireGuardTunnel$" };
        const string CacheKeyPath = @"Software\ServiceChecker";
        const string CacheValueName = "VpnTunnelCmd";
        static readonly object cacheLock = new object();
        static DateTime detectedAt = DateTime.MinValue;
        static VpnControlTarget cached;
        static string lastDetectLog;

        sealed class TunnelDef
        {
            public string Name;
            public string ImagePath;
        }

        // Диагностика в %LOCALAPPDATA%\ServiceChecker\vpn.log — помогает разбирать
        // редкие гонки с клиентом VPN, не видимые в UI.
        static void Log(string msg)
        {
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ServiceChecker");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "vpn.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + msg + Environment.NewLine);
            }
            catch { }
        }

        // Ищет способ управления VPN: живая туннельная служба (предпочтительно
        // запущенная), иначе активный VPN-адаптер, иначе сохранённая команда
        // удалённой службы. Отключённые чужие адаптеры (например, TAP другого
        // VPN-клиента) целью не считаются. adapterVpnUp — поднят ли сейчас хоть
        // один VPN-адаптер: если да, а сохранённого туннеля нет, активен другой
        // VPN и старый кэш не трогаем. Результат кэшируется на 1,5 с — зонд VPN
        // опрашивается каждые 2 с.
        public static VpnControlTarget Detect(bool adapterVpnUp)
        {
            lock (cacheLock)
            {
                if (cached != null && (DateTime.Now - detectedAt).TotalMilliseconds < 1500) return cached;
                VpnControlTarget svc = FindService();
                TunnelDef def = LoadTunnelDef();
                if (svc != null)
                {
                    // Служба жива — запоминаем её команду запуска на случай удаления.
                    string ip = ReadServiceImagePath(svc.Name);
                    if (!string.IsNullOrEmpty(ip))
                    {
                        SaveTunnelDef(svc.Name, ip);
                        def = new TunnelDef { Name = svc.Name, ImagePath = ip };
                    }
                }
                VpnControlTarget ad = FindAdapter(def);
                VpnControlTarget t;
                if (svc != null)
                {
                    t = svc;
                }
                else if (ad != null)
                {
                    // Имя туннельной службы: только если адаптер похож на Amnezia
                    // или на сохранённый туннель (иначе кэш чужого VPN не должен
                    // приводить к управлению им через Amnezia-клиент).
                    string svcName = null;
                    if (def != null && (IsAmneziaName(ad.Name) || AdapterMatchesDef(ad.Name, def)))
                        svcName = def.Name;
                    t = new VpnControlTarget { Kind = 2, Name = ad.Name, ServiceName = svcName, On = ad.On };
                }
                else
                {
                    t = (def != null && !adapterVpnUp)
                        ? new VpnControlTarget { Kind = 3, Name = def.Name, On = false }
                        : new VpnControlTarget();
                }
                cached = t;
                detectedAt = DateTime.Now;
                if (t.Kind != 0)
                {
                    string key = t.Kind + "|" + t.Name + "|" + t.On;
                    if (key != lastDetectLog)
                    {
                        lastDetectLog = key;
                        Log("detect: kind=" + t.Kind + " name=" + t.Name + " on=" + t.On);
                    }
                }
                return t;
            }
        }

        static bool IsTunnelServiceName(string n)
        {
            for (int i = 0; i < ServicePrefixes.Length; i++)
                if (n.StartsWith(ServicePrefixes[i], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static bool IsAmneziaTunnel(string serviceName)
        {
            return serviceName != null &&
                serviceName.StartsWith("AmneziaWGTunnel$", StringComparison.OrdinalIgnoreCase);
        }

        static bool IsAmneziaName(string name)
        {
            return name != null && name.IndexOf("amnezia", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool AdapterMatchesDef(string adapterName, TunnelDef def)
        {
            if (adapterName == null || def == null || def.Name == null) return false;
            int d = def.Name.IndexOf('$');
            if (d < 0) return false;
            string suffix = def.Name.Substring(d + 1);
            return suffix.Length > 0 && string.Equals(adapterName, suffix, StringComparison.OrdinalIgnoreCase);
        }

        // Живая туннельная служба: запущенная важнее остановленной, Amnezia и
        // сохранённая в кэше — важнее прочих.
        static VpnControlTarget FindService()
        {
            ServiceController[] all = null;
            try { all = ServiceController.GetServices(); }
            catch { return null; }
            try
            {
                TunnelDef def = LoadTunnelDef();
                string bestName = null;
                bool bestOn = false;
                int bestScore = -1;
                for (int i = 0; i < all.Length; i++)
                {
                    ServiceController sc = all[i];
                    try
                    {
                        string n = sc.ServiceName ?? "";
                        if (!IsTunnelServiceName(n)) continue;
                        ServiceControllerStatus st;
                        try { st = sc.Status; }
                        catch { st = ServiceControllerStatus.Stopped; }
                        bool on = st == ServiceControllerStatus.Running ||
                                  st == ServiceControllerStatus.StartPending;
                        int score = on ? 4 : 0;
                        if (IsAmneziaTunnel(n)) score += 2;
                        if (def != null && string.Equals(def.Name, n, StringComparison.OrdinalIgnoreCase)) score += 1;
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestName = n;
                            bestOn = on;
                        }
                    }
                    catch { }
                }
                if (bestName == null) return null;
                return new VpnControlTarget { Kind = 1, Name = bestName, On = bestOn };
            }
            finally
            {
                if (all != null)
                    foreach (ServiceController s in all) { try { s.Dispose(); } catch { } }
            }
        }

        // Активный (Up) VPN-адаптер; среди нескольких предпочитаем совпадающий
        // с сохранённой/живой Amnezia-службой. Отключённые адаптеры других
        // VPN-клиентов игнорируются, чтобы не переключать чужой TAP.
        static VpnControlTarget FindAdapter(TunnelDef def)
        {
            NetworkInterface best = null;
            int bestScore = -1;
            string suffix = null;
            if (def != null && def.Name != null)
            {
                int d = def.Name.IndexOf('$');
                if (d >= 0) suffix = def.Name.Substring(d + 1);
            }
            try
            {
                foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    try
                    {
                        if (!VpnProbe.IsVpnAdapter(nic)) continue;
                        if (nic.OperationalStatus != OperationalStatus.Up) continue;
                        string n = nic.Name ?? "";
                        string desc = nic.Description ?? "";
                        int score = 0;
                        if (suffix != null && suffix.Length > 0 &&
                            string.Equals(n, suffix, StringComparison.OrdinalIgnoreCase)) score += 4;
                        if (IsAmneziaName(n) || IsAmneziaName(desc)) score += 2;
                        if (score > bestScore)
                        {
                            bestScore = score;
                            best = nic;
                        }
                    }
                    catch { }
                }
            }
            catch { }
            if (best == null) return null;
            string name;
            try { name = best.Name; }
            catch { return null; }
            if (string.IsNullOrEmpty(name)) return null;
            return new VpnControlTarget { Kind = 2, Name = name, On = true };
        }

        static bool AdapterIsUp(string name)
        {
            try
            {
                foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    try
                    {
                        if (!string.Equals(nic.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                        return nic.OperationalStatus == OperationalStatus.Up;
                    }
                    catch { }
                }
            }
            catch { }
            return false;
        }

        static bool TryGetServiceStatus(string name, out ServiceControllerStatus status)
        {
            status = ServiceControllerStatus.Stopped;
            try
            {
                using (var sc = new ServiceController(name))
                {
                    status = sc.Status;
                    return true;
                }
            }
            catch { return false; }
        }

        static bool ServiceIsActive(string name)
        {
            ServiceControllerStatus st;
            if (!TryGetServiceStatus(name, out st)) return false;
            return st == ServiceControllerStatus.Running || st == ServiceControllerStatus.StartPending;
        }

        // ------------------------------------------------------------------
        // AmneziaVPN: управление через кнопку подключения клиента (UI Automation)
        // ------------------------------------------------------------------

        // Фактическое состояние туннеля Amnezia: служба запущена И адаптер поднят.
        // (Остановленная служба без адаптера или «зомби»-адаптер без службы — выкл.)
        static bool AmneziaUpNow()
        {
            bool svcOn = false;
            VpnControlTarget svc = FindService();
            if (svc != null && IsAmneziaTunnel(svc.Name)) svcOn = svc.On;
            if (!svcOn)
            {
                TunnelDef def = LoadTunnelDef();
                if (def != null && IsAmneziaTunnel(def.Name)) svcOn = ServiceIsActive(def.Name);
            }
            bool adOn = false;
            try
            {
                foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    try
                    {
                        if (!VpnProbe.IsVpnAdapter(nic)) continue;
                        if (nic.OperationalStatus != OperationalStatus.Up) continue;
                        string n = nic.Name ?? "";
                        string desc = nic.Description ?? "";
                        if (IsAmneziaName(n) || IsAmneziaName(desc) ||
                            desc.IndexOf("wireguard", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            adOn = true;
                            break;
                        }
                    }
                    catch { }
                }
            }
            catch { }
            return svcOn && adOn;
        }

        static Process FindClientProcess()
        {
            try
            {
                Process[] ps = Process.GetProcessesByName("AmneziaVPN");
                Process withWindow = null, any = null;
                for (int i = 0; i < ps.Length; i++)
                {
                    try
                    {
                        if (any == null) any = ps[i];
                        if (withWindow == null && ps[i].MainWindowHandle != IntPtr.Zero) withWindow = ps[i];
                    }
                    catch { }
                }
                return withWindow ?? any;
            }
            catch { return null; }
        }

        // Путь к AmneziaVPN.exe: из команды службы (AmneziaVPN-service.exe лежит
        // рядом), иначе стандартная папка установки.
        static string ResolveClientExe()
        {
            string ip = null;
            VpnControlTarget svc = FindService();
            if (svc != null) ip = ReadServiceImagePath(svc.Name);
            if (string.IsNullOrEmpty(ip))
            {
                TunnelDef def = LoadTunnelDef();
                if (def != null) ip = def.ImagePath;
            }
            if (!string.IsNullOrEmpty(ip))
            {
                try
                {
                    string[] parts = ip.Split(new char[] { '"' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length > 0)
                    {
                        string exe = parts[0].Trim().Replace('/', '\\');
                        int idx = exe.LastIndexOf("AmneziaVPN-service.exe", StringComparison.OrdinalIgnoreCase);
                        if (idx >= 0) exe = exe.Substring(0, idx) + "AmneziaVPN.exe";
                        if (File.Exists(exe)) return exe;
                    }
                }
                catch { }
            }
            try
            {
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (!string.IsNullOrEmpty(pf))
                {
                    string guess = Path.Combine(Path.Combine(pf, "AmneziaVPN"), "AmneziaVPN.exe");
                    if (File.Exists(guess)) return guess;
                }
            }
            catch { }
            return null;
        }

        // Запуск GUI-клиента без повышения прав (через explorer), чтобы он не
        // унаследовал админ-токен нашего процесса.
        static void StartClient()
        {
            string exe = ResolveClientExe();
            if (string.IsNullOrEmpty(exe)) return;
            Log("amnezia: launching client " + exe);
            try
            {
                var psi = new ProcessStartInfo("explorer.exe", "\"" + exe + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                Process.Start(psi);
                return;
            }
            catch { }
            try { Process.Start(exe); }
            catch { }
        }

        static AutomationElement FindClientWindow(Process proc)
        {
            try
            {
                if (proc.MainWindowHandle != IntPtr.Zero)
                {
                    AutomationElement el = AutomationElement.FromHandle(proc.MainWindowHandle);
                    if (el != null) return el;
                }
            }
            catch { }
            try
            {
                var cond = new PropertyCondition(AutomationElement.ProcessIdProperty, proc.Id);
                AutomationElementCollection wins = AutomationElement.RootElement.FindAll(TreeScope.Children, cond);
                for (int i = 0; i < wins.Count; i++)
                {
                    try { if (wins[i] != null) return wins[i]; }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        static AutomationElement FindButton(AutomationElement win, string mode)
        {
            try
            {
                var cond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
                AutomationElementCollection buttons = win.FindAll(TreeScope.Descendants, cond);
                for (int i = 0; i < buttons.Count; i++)
                {
                    try
                    {
                        AutomationElement b = buttons[i];
                        if (mode == "connect")
                        {
                            string aid = b.Current.AutomationId ?? "";
                            if (aid.IndexOf("ConnectButton", StringComparison.Ordinal) >= 0) return b;
                        }
                        else
                        {
                            string nm = (b.Current.Name ?? "").Trim();
                            if (string.Equals(nm, "Назад", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(nm, "Back", StringComparison.OrdinalIgnoreCase))
                                return b;
                        }
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        static void InvokeElement(AutomationElement el)
        {
            object pat;
            if (!el.TryGetCurrentPattern(InvokePattern.Pattern, out pat))
                throw new InvalidOperationException("Кнопка не поддерживает нажатие.");
            ((InvokePattern)pat).Invoke();
        }

        // Переключает VPN через AmneziaVPN-клиент. Возвращает текст ошибки или null.
        // Решение «включать/выключать» принимается по фактическому состоянию
        // туннеля непосредственно перед нажатием (после ожидания переходных
        // состояний службы).
        static string ToggleAmneziaSta()
        {
            // Дожидаемся завершения переходных состояний службы (StartPending/StopPending).
            DateTime settle = DateTime.Now.AddSeconds(4);
            while (DateTime.Now < settle)
            {
                VpnControlTarget svc = FindService();
                if (svc != null && IsAmneziaTunnel(svc.Name))
                {
                    ServiceControllerStatus st;
                    if (TryGetServiceStatus(svc.Name, out st) &&
                        (st == ServiceControllerStatus.StartPending || st == ServiceControllerStatus.StopPending))
                    {
                        Thread.Sleep(250);
                        continue;
                    }
                }
                break;
            }

            bool actualOn = AmneziaUpNow();
            bool wantOn = !actualOn;
            Log("amnezia: actualOn=" + actualOn + " wantOn=" + wantOn);

            if (actualOn == wantOn) return null;

            if (!wantOn)
            {
                // Выключение: если клиент не запущен — просто останавливаем службу.
                if (FindClientProcess() == null)
                {
                    VpnControlTarget svc = FindService();
                    if (svc == null || !IsAmneziaTunnel(svc.Name)) return null;
                    Log("amnezia: stopping service directly " + svc.Name);
                    StopTunnelServiceDirect(svc.Name);
                    DateTime until0 = DateTime.Now.AddSeconds(12);
                    while (DateTime.Now < until0)
                    {
                        if (!AmneziaUpNow()) return null;
                        Thread.Sleep(250);
                    }
                    return "Служба туннеля не остановилась.";
                }
            }

            // Ищем окно клиента и кнопку подключения; при необходимости запускаем клиент.
            DateTime deadline = DateTime.Now.AddSeconds(22);
            AutomationElement btn = null;
            bool launched = false;
            bool backTried = false;
            while (DateTime.Now < deadline)
            {
                Process proc = FindClientProcess();
                AutomationElement win = proc != null ? FindClientWindow(proc) : null;
                if (win != null)
                {
                    btn = FindButton(win, "connect");
                    if (btn == null && !backTried)
                    {
                        AutomationElement back = FindButton(win, "back");
                        if (back != null)
                        {
                            Log("amnezia: dismissing start page");
                            try { InvokeElement(back); } catch { }
                            backTried = true;
                            Thread.Sleep(700);
                            continue;
                        }
                    }
                    if (btn != null) break;
                }
                if (!launched)
                {
                    StartClient();
                    launched = true;
                }
                Thread.Sleep(350);
            }
            if (btn == null)
                return "Не найдено окно AmneziaVPN с кнопкой подключения.";

            Log("amnezia: clicking ConnectButton");
            try { InvokeElement(btn); }
            catch (Exception ex) { return "Не удалось нажать кнопку подключения AmneziaVPN: " + ex.Message; }

            // Проверяем, что туннель действительно пришёл в нужное состояние.
            DateTime until = DateTime.Now.AddSeconds(22);
            while (DateTime.Now < until)
            {
                Thread.Sleep(300);
                if (AmneziaUpNow() == wantOn)
                {
                    Log("amnezia: state reached wantOn=" + wantOn);
                    return null;
                }
            }
            return wantOn
                ? "VPN не подключился: AmneziaVPN не поднял туннель."
                : "VPN не отключился: туннель остался активен.";
        }

        // UIA-клиент работает в отдельном STA-потоке; ожидание ограничено.
        static string ToggleAmnezia()
        {
            string res = null;
            var th = new Thread(delegate()
            {
                try { res = ToggleAmneziaSta(); }
                catch (Exception ex) { res = ex.Message; }
            });
            th.SetApartmentState(ApartmentState.STA);
            th.IsBackground = true;
            th.Start();
            if (!th.Join(60000))
                return "AmneziaVPN не ответил вовремя.";
            return res;
        }

        // ------------------------------------------------------------------
        // Сохранённая команда туннеля (DPAPI, в реестре HKCU — привязана к пользователю)
        // ------------------------------------------------------------------

        static string ReadServiceImagePath(string name)
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Services\" + name, false))
                {
                    object v = k == null ? null : k.GetValue("ImagePath");
                    return v as string;
                }
            }
            catch { return null; }
        }

        static TunnelDef LoadTunnelDef()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(CacheKeyPath, false))
                {
                    object v = k == null ? null : k.GetValue(CacheValueName);
                    if (v == null) return null;
                    byte[] raw = ProtectedData.Unprotect(Convert.FromBase64String((string)v),
                        null, DataProtectionScope.CurrentUser);
                    string s = Encoding.UTF8.GetString(raw);
                    int nl = s.IndexOf('\n');
                    if (nl <= 0) return null;
                    string name = s.Substring(0, nl);
                    string imagePath = s.Substring(nl + 1);
                    if (!IsTunnelServiceName(name) || imagePath.Length == 0) return null;
                    return new TunnelDef { Name = name, ImagePath = imagePath };
                }
            }
            catch { return null; }
        }

        static string savedDefKey; // последняя сохранённая связка «имя + ImagePath»

        static void SaveTunnelDef(string name, string imagePath)
        {
            string key = name + "\n" + imagePath;
            if (key == savedDefKey) return;
            try
            {
                byte[] enc = ProtectedData.Protect(
                    Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser);
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(CacheKeyPath, true))
                {
                    if (k != null)
                        k.SetValue(CacheValueName, Convert.ToBase64String(enc), RegistryValueKind.String);
                }
                savedDefKey = key;
            }
            catch { }
        }

        // Клиент удалил туннельную службу при отключении — восстанавливаем её
        // запись в реестре из сохранённой команды (sc.exe не подходит: ImagePath
        // содержит переводы строк и вложенные кавычки).
        static void EnsureTunnelService(string name)
        {
            try
            {
                using (var sc = new ServiceController(name))
                {
                    var _ = sc.Status; // бросает исключение, если службы нет
                    return;
                }
            }
            catch { }

            TunnelDef def = LoadTunnelDef();
            if (def == null || !string.Equals(def.Name, name, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrEmpty(def.ImagePath))
            {
                Log("ensure: no cached def for " + name);
                throw new InvalidOperationException(
                    "Команда туннеля не сохранена — сначала подключитесь через VPN-клиент.");
            }
            Log("ensure: recreating service " + name);
            // Основной способ — Win32_Service.Create через WMI: SCM регистрирует
            // службу штатно, а ImagePath передаётся строкой (переводы строк и
            // кавычки не ломают парсинг, в отличие от sc.exe).
            try
            {
                using (var mc = new ManagementClass("Win32_Service"))
                using (var inParams = mc.GetMethodParameters("Create"))
                {
                    inParams["Name"] = name;
                    inParams["DisplayName"] = "VPN tunnel";
                    inParams["PathName"] = def.ImagePath;
                    inParams["ServiceType"] = 16;      // SERVICE_WIN32_OWN_PROCESS
                    inParams["ErrorControl"] = 1;      // SERVICE_ERROR_NORMAL
                    inParams["StartMode"] = 3;         // SERVICE_DEMAND_START
                    inParams["DesktopInteract"] = false;
                    inParams["StartName"] = "LocalSystem";
                    using (var outParams = mc.InvokeMethod("Create", inParams, null))
                    {
                        uint ret = outParams != null && outParams["ReturnValue"] != null
                            ? Convert.ToUInt32(outParams["ReturnValue"]) : 1;
                        if (ret != 0)
                            throw new InvalidOperationException("Win32_Service.Create вернул код " + ret);
                    }
                }
                Log("ensure: WMI create ok");
                return;
            }
            catch (Exception ex)
            {
                Log("ensure: WMI create failed: " + ex.Message + " — checking if service appeared");
                // Служба могла появиться, пока мы создавали (клиент подключился) —
                // не затираем её запись fallback'ом.
                try
                {
                    using (var sc = new ServiceController(name))
                    {
                        var _ = sc.Status;
                        Log("ensure: service exists now, skipping registry fallback");
                        return;
                    }
                }
                catch { }
            }
            // Fallback — запись в реестре (проверенный способ, SCM видит сразу).
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + name, true))
            {
                if (k == null) throw new InvalidOperationException("Не удалось создать запись службы в реестре.");
                k.SetValue("Type", 16, RegistryValueKind.DWord);          // SERVICE_WIN32_OWN_PROCESS
                k.SetValue("Start", 3, RegistryValueKind.DWord);         // SERVICE_DEMAND_START
                k.SetValue("ErrorControl", 1, RegistryValueKind.DWord);  // SERVICE_ERROR_NORMAL
                k.SetValue("ImagePath", def.ImagePath, RegistryValueKind.ExpandString);
                k.SetValue("DisplayName", "VPN tunnel", RegistryValueKind.String);
                k.SetValue("ObjectName", "LocalSystem", RegistryValueKind.String);
            }
            Log("ensure: registry create ok");
        }

        // Открывает ServiceController, дожидаясь появления свежесозданной
        // через реестр службы. Ожидание долгое (~30 с): если прежняя служба
        // была «marked for deletion» (клиент держит дескриптор), новая запись
        // в SCM «прорезается» только после закрытия старых дескрипторов.
        static ServiceController OpenService(string name)
        {
            for (int i = 0; i < 60; i++)
            {
                try
                {
                    var sc = new ServiceController(name);
                    var _ = sc.Status;
                    return sc;
                }
                catch
                {
                    if (i == 59) throw;
                    Thread.Sleep(500);
                }
            }
            return null;
        }

        // Прямая остановка туннельной службы через SCM с ожиданием остановки.
        static void StopTunnelServiceDirect(string name)
        {
            using (ServiceController sc = OpenService(name))
            {
                ServiceControllerStatus st = sc.Status;
                if (st == ServiceControllerStatus.StopPending)
                {
                    try { sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15)); }
                    catch { }
                    st = sc.Status;
                }
                if (st == ServiceControllerStatus.Stopped) return;
                try { sc.Stop(); } catch { /* служба могла быть уже удалена */ }
                try { sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15)); }
                catch { /* удаление после остановки — штатное поведение клиента */ }
                ServiceControllerStatus fst;
                try { fst = sc.Status; } catch { fst = ServiceControllerStatus.Stopped; }
                Log("stop " + name + ": actual=" + fst);
                if (fst == ServiceControllerStatus.Running || fst == ServiceControllerStatus.StartPending)
                    throw new InvalidOperationException("Служба не остановилась.");
            }
        }

        // Гарантирует, что туннельная служба существует и запущена:
        // при отсутствии восстанавливает из кэша, при остановленной — стартует.
        static void EnsureServiceRunning(string name)
        {
            // Клиент мог удалить службу после отключения — восстановим из кэша.
            EnsureTunnelService(name);
            using (ServiceController sc = OpenService(name))
            {
                ServiceControllerStatus st = sc.Status;
                if (st == ServiceControllerStatus.StopPending)
                {
                    // Дожидаемся завершения остановки, затем решаем по факту.
                    try { sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15)); }
                    catch { }
                    st = sc.Status;
                }
                bool isOn = st == ServiceControllerStatus.Running ||
                            st == ServiceControllerStatus.StartPending;
                if (isOn) return;

                sc.Start();
                try
                {
                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
                }
                catch
                {
                    // WaitForStatus мог упасть на пересозданной службе —
                    // проверяем фактическое состояние.
                    ServiceControllerStatus fst;
                    try { fst = sc.Status; } catch { fst = ServiceControllerStatus.Stopped; }
                    Log("ensure service " + name + ": start wait failed, actual=" + fst);
                    if (fst != ServiceControllerStatus.Running &&
                        fst != ServiceControllerStatus.StartPending)
                        throw;
                }
            }
        }

        // Приводит туннельную службу (не-Amnezia) к нужному состоянию:
        // turnOn=true — Running, false — остановлена/отсутствует. Уже находящаяся
        // в целевом состоянии служба не трогается, повторный вызов безопасен.
        static void ToggleTunnelService(string name, bool turnOn)
        {
            if (turnOn)
            {
                EnsureServiceRunning(name);
                return;
            }
            EnsureTunnelService(name);
            StopTunnelServiceDirect(name);
        }

        // Отключает/включает адаптер через netsh и ждёт смены OperationalStatus.
        // Правильный синтаксис: netsh interface set interface name="…" admin=disabled|enabled.
        static string RunNetsh(string args)
        {
            var psi = new ProcessStartInfo("netsh", args)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            try
            {
                Encoding oem = Encoding.GetEncoding(866);
                psi.StandardOutputEncoding = oem;
                psi.StandardErrorEncoding = oem;
            }
            catch { }
            using (Process p = new Process())
            {
                p.StartInfo = psi;
                p.Start();
                // Читаем оба потока асинхронно, чтобы не было взаимной блокировки
                // на переполненных буферах, и не дольше 15 секунд.
                Task<string> outTask = p.StandardOutput.ReadToEndAsync();
                Task<string> errTask = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(15000))
                {
                    try { p.Kill(); } catch { }
                    throw new InvalidOperationException("netsh не ответил вовремя.");
                }
                string stdout = "", stderr = "";
                try { if (outTask.Wait(1500)) stdout = outTask.Result ?? ""; } catch { }
                try { if (errTask.Wait(1500)) stderr = errTask.Result ?? ""; } catch { }
                if (p.ExitCode != 0)
                {
                    string msg = (stderr + " " + stdout).Trim();
                    if (msg.Length > 240) msg = msg.Substring(0, 240);
                    throw new InvalidOperationException("netsh: " +
                        (msg.Length > 0 ? msg : "код " + p.ExitCode));
                }
                return stdout;
            }
        }

        static void SetAdapterAdmin(string name, bool enable)
        {
            RunNetsh("interface set interface name=\"" + name + "\" admin=" + (enable ? "enabled" : "disabled"));
            // Ждём применения состояния (до ~5 с).
            for (int i = 0; i < 20; i++)
            {
                if (AdapterIsUp(name) == enable) return;
                Thread.Sleep(250);
            }
            throw new InvalidOperationException(
                "Состояние адаптера не изменилось: " + name);
        }

        // Переключает VPN в направлении, противоположном фактическому состоянию
        // на момент вызова (а не снимку из UI — снимок мог устареть).
        // Возвращает текст ошибки или null.
        public static string Toggle(VpnControlTarget t)
        {
            if (t == null || t.Kind == 0) return "Способ управления VPN не найден.";
            try
            {
                bool amnezia = IsAmneziaName(t.Name) || IsAmneziaName(t.ServiceName);
                if (amnezia)
                {
                    Log("toggle start: amnezia kind=" + t.Kind + " name=" + t.Name + " snapshotOn=" + t.On);
                    string aerr = ToggleAmnezia();
                    lock (cacheLock) { cached = null; detectedAt = DateTime.MinValue; }
                    if (aerr != null)
                    {
                        Log("toggle FAIL amnezia name=" + t.Name + ": " + aerr);
                        return aerr;
                    }
                    Log("toggle ok: amnezia name=" + t.Name + " on=" + AmneziaUpNow());
                    return null;
                }

                bool actualOn;
                if (t.Kind == 2) actualOn = AdapterIsUp(t.Name);
                else actualOn = ServiceIsActive(t.Name);
                bool wantOn = !actualOn;
                Log("toggle start: kind=" + t.Kind + " name=" + t.Name + " actualOn=" + actualOn + " wantOn=" + wantOn);
                if (t.Kind == 1 || t.Kind == 3)
                {
                    ToggleTunnelService(t.Name, wantOn);
                }
                else
                {
                    if (wantOn && !string.IsNullOrEmpty(t.ServiceName))
                    {
                        // Сначала поднимаем туннель (мог быть отключён через GUI),
                        // затем включаем адаптер — иначе трафик уйдёт в «пустой» tun.
                        EnsureServiceRunning(t.ServiceName);
                    }
                    SetAdapterAdmin(t.Name, wantOn);
                }
                lock (cacheLock) { cached = null; detectedAt = DateTime.MinValue; }
                Log("toggle ok: kind=" + t.Kind + " name=" + t.Name + " wantOn=" + wantOn);
                return null;
            }
            catch (Exception ex)
            {
                Log("toggle FAIL kind=" + t.Kind + " name=" + t.Name + ": " + ex);
                lock (cacheLock) { cached = null; detectedAt = DateTime.MinValue; }
                return ex.Message;
            }
        }
    }
}
