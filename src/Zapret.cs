using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ServiceChecker
{
    static class ZapretStates
    {
        public const string Off = "off";
        public const string Preparing = "preparing";
        public const string Testing = "testing";
        public const string Active = "active";
        public const string Failed = "failed";
    }

    class ZapretStatus
    {
        public string State = ZapretStates.Off;
        public string Strategy = "";
        public int Step;
        public int Total;
        public int IpCount;
        public string Message = "";

        public bool Busy
        {
            get { return State == ZapretStates.Preparing || State == ZapretStates.Testing; }
        }
    }

    // Встроенный в exe движок zapret (Flowseal/zapret-discord-youtube, winws2 + Lua):
    // сам распаковывает рантайм, резолвит IP YouTube/Discord в ipset, перебирает стратегии
    // и оставляет включённой первую, на которой проходят проверки всех сервисов.
    class ZapretManager : IDisposable
    {
        public const string RuntimeResourceName = "zapret-runtime.zip.gz";
        const string RuntimeMarker = "zapret-flowseal-2026-12-29-2";
        const int ProbeTimeoutMs = 3000;
        const int ProbeWaitMs = 15000;
        const int DnsWaitMs = 5000;
        const int DohRequestTimeoutMs = 3000;
        const int DohWaitMs = 7000;
        const int WinwsStartupWaitMs = 5000;

        static readonly Target[] ProbeTargets = new Target[]
        {
            new Target { Id = "yt", Name = "YouTube", Host = "www.youtube.com", Port = 443, Path = "/" },
            new Target { Id = "ytimg", Name = "YouTube CDN", Host = "i.ytimg.com", Port = 443, Path = "/vi/dQw4w9WgXcQ/hqdefault.jpg" },
            new Target { Id = "discord", Name = "Discord", Host = "discord.com", Port = 443, Path = "/" },
            new Target { Id = "discordapi", Name = "Discord API", Host = "discord.com", Port = 443, Path = "/api/v10/gateway" }
        };

        // DoH (DNS over HTTPS) используется, когда системный DNS не может разрешить домены
        // YouTube/Discord (NXDOMAIN/подмена у провайдера). Запросы идут напрямую, без прокси.
        static readonly string[] DohEndpoints = new string[]
        {
            "https://dns.google/resolve?name={0}&type=A",
            "https://cloudflare-dns.com/dns-query?name={0}&type=A"
        };

        static ZapretManager()
        {
            try
            {
                if (ServicePointManager.DefaultConnectionLimit < 32) ServicePointManager.DefaultConnectionLimit = 32;
                ServicePointManager.Expect100Continue = false;
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
            }
            catch
            {
                try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; } catch { }
            }
        }

        class ServiceListsResult
        {
            public int IpCount;
            public readonly Dictionary<string, List<IPAddress>> Resolved =
                new Dictionary<string, List<IPAddress>>(StringComparer.OrdinalIgnoreCase);
        }

        class RunToken
        {
            public volatile bool Cancelled;
        }

        class WinwsRun
        {
            public Process Process;
            public readonly object Sync = new object();
            public readonly StringBuilder Log = new StringBuilder();
            public volatile bool CaptureStarted;

            public void AddLine(string line)
            {
                if (string.IsNullOrEmpty(line)) return;
                lock (Sync)
                {
                    if (Log.Length > 16000) Log.Remove(0, Log.Length - 12000);
                    Log.AppendLine(line);
                }
                if (line.IndexOf("capture is started", StringComparison.OrdinalIgnoreCase) >= 0)
                    CaptureStarted = true;
            }

            public string FirstError()
            {
                string text;
                lock (Sync) text = Log.ToString();
                string[] lines = text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    string s = lines[i].Trim();
                    if (s.Length == 0) continue;
                    if (s.IndexOf("github version", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (s == "JIT: ON SSE3 SSE4.1 BMI2 fold cse dce fwd dse narrow loop abc sink fuse") continue;
                    if (s.StartsWith("LUA v", StringComparison.OrdinalIgnoreCase)) continue;
                    return s.Length > 180 ? s.Substring(0, 177) + "…" : s;
                }
                return "";
            }
        }

        readonly object statusLock = new object();
        readonly object lifecycleLock = new object();
        readonly object workerGate = new object();
        readonly object procLock = new object();
        readonly Action<bool, string> persist;

        RunToken activeToken;
        Process currentProcess;
        bool disposed;

        string state = ZapretStates.Off;
        string strategy = "";
        int step;
        int total = ZapretStrategies.All.Length;
        int ipCount;
        string message = "";

        // Результаты последнего подбора: имя стратегии → сработала ли.
        // Показываются в выпадающем списке на вкладке «Zapret» и хранятся
        // в services.json (zapret_results), чтобы переживать перезапуск.
        readonly Dictionary<string, bool> stratResults = new Dictionary<string, bool>(StringComparer.Ordinal);
        readonly object stratResultsLock = new object();

        public event Action Changed;

        public ZapretManager(Action<bool, string> persistSettings)
        {
            persist = persistSettings;
        }

        public ZapretStatus Snapshot()
        {
            lock (statusLock)
            {
                return new ZapretStatus
                {
                    State = state,
                    Strategy = strategy,
                    Step = step,
                    Total = total,
                    IpCount = ipCount,
                    Message = message
                };
            }
        }

        // Копия результатов проверки стратегий для UI (вкладка «Zapret»).
        public Dictionary<string, bool> StrategyResults()
        {
            lock (stratResultsLock)
                return new Dictionary<string, bool>(stratResults, StringComparer.Ordinal);
        }

        void RecordStrategyResult(string name, bool ok)
        {
            if (string.IsNullOrEmpty(name)) return;
            lock (stratResultsLock) stratResults[name] = ok;
        }

        // Пишет накопленные результаты в services.json (zapret_results).
        void PersistStrategyResults()
        {
            try
            {
                Dictionary<string, bool> copy;
                lock (stratResultsLock) copy = new Dictionary<string, bool>(stratResults, StringComparer.Ordinal);
                Config fresh = Config.Load();
                fresh.Settings.ZapretResults = copy;
                Config.Save(fresh);
            }
            catch { }
        }

        void RaiseChanged()
        {
            Action h = Changed;
            if (h == null) return;
            try { h(); } catch { }
        }

        bool IsCurrent(RunToken tok)
        {
            if (tok == null || tok.Cancelled) return false;
            lock (lifecycleLock) return object.ReferenceEquals(activeToken, tok);
        }

        void UpdateStatusFor(RunToken tok, string newState, string newStrategy, int newStep, int newTotal,
                             int newIps, string newMessage)
        {
            bool changed = false;
            lock (lifecycleLock)
            {
                if (tok == null || !object.ReferenceEquals(activeToken, tok)) return;
                lock (statusLock)
                {
                    state = newState;
                    strategy = newStrategy ?? "";
                    step = newStep;
                    total = newTotal;
                    ipCount = newIps;
                    message = newMessage ?? "";
                    changed = true;
                }
            }
            if (changed) RaiseChanged();
        }

        void SetStatus(string newState, string newStrategy, int newStep, int newTotal,
                       int newIps, string newMessage)
        {
            lock (statusLock)
            {
                state = newState;
                strategy = newStrategy ?? "";
                step = newStep;
                total = newTotal;
                ipCount = newIps;
                message = newMessage ?? "";
            }
            RaiseChanged();
        }

        void SaveSettings(bool enabled, string newStrategy)
        {
            try
            {
                if (persist != null)
                {
                    persist(enabled, newStrategy);
                    return;
                }
                Config fresh = Config.Load();
                fresh.Settings.Zapret = enabled;
                if (newStrategy != null) fresh.Settings.ZapretStrategy = newStrategy;
                Config.Save(fresh);
            }
            catch { }
        }

        void SetCurrentProcess(Process p)
        {
            lock (procLock) currentProcess = p;
        }

        void ClearCurrentProcess(Process p)
        {
            lock (procLock)
            {
                if (object.ReferenceEquals(currentProcess, p)) currentProcess = null;
            }
        }

        Process TakeCurrentProcess()
        {
            lock (procLock)
            {
                Process p = currentProcess;
                currentProcess = null;
                return p;
            }
        }

        // Запускает подбор стратегий. preferredStrategy (если задана и есть в списке) проверяется первой;
        // при пустой строке используется сохранённая в services.json стратегия.
        public void Start(string preferredStrategy)
        {
            Process old;
            lock (lifecycleLock)
            {
                if (disposed) return;
                if (activeToken != null) activeToken.Cancelled = true;
                old = TakeCurrentProcessLocked();
            }
            if (old != null) KillAndWait(old);

            RunToken tok = new RunToken();
            lock (lifecycleLock)
            {
                if (disposed) return;
                activeToken = tok;
                lock (statusLock)
                {
                    state = ZapretStates.Preparing;
                    strategy = "";
                    step = 0;
                    total = ZapretStrategies.All.Length;
                    ipCount = 0;
                    message = "Подготовка zapret…";
                }
            }
            RaiseChanged();

            Thread th = new Thread(delegate() { RunSession(tok, preferredStrategy ?? ""); });
            th.IsBackground = true;
            th.Name = "ZapretSession";
            th.Start();
        }

        // Ручная остановка: выключает zapret и сохраняет zapret=false (стратегия запоминается).
        public void Stop()
        {
            Process p;
            lock (lifecycleLock)
            {
                if (activeToken != null) activeToken.Cancelled = true;
                activeToken = null;
                p = TakeCurrentProcessLocked();
                lock (statusLock)
                {
                    state = ZapretStates.Off;
                    strategy = "";
                    step = 0;
                    message = "";
                }
            }
            if (p != null) KillAndWait(p);
            if (!disposed) SaveSettings(false, null);
            RaiseChanged();
        }

        // Проверка, что запущенный winws2 ещё жив; вызывается периодически из UI-таймера.
        public void Poll()
        {
            Process p;
            lock (procLock) p = currentProcess;
            if (p == null) return;
            bool dead = false;
            try { dead = p.HasExited; } catch { dead = true; }
            if (!dead) return;

            lock (lifecycleLock)
            {
                // Во время подбора процессом управляет рабочий поток сессии: если winws2
                // завершился, это штатно обрабатывается как неудачная стратегия.
                bool active;
                lock (statusLock) active = (state == ZapretStates.Active);
                if (!active || object.ReferenceEquals(activeToken, null)) return;

                activeToken = null;
                ClearCurrentProcessLocked(p);
                lock (statusLock)
                {
                    state = ZapretStates.Failed;
                    strategy = "";
                    step = 0;
                    message = "winws2 неожиданно завершился";
                }
            }
            try { p.Dispose(); } catch { }
            SaveSettings(false, null);
            RaiseChanged();
        }

        public void Dispose()
        {
            Process p;
            RunToken old;
            lock (lifecycleLock)
            {
                if (disposed) return;
                disposed = true;
                old = activeToken;
                if (old != null) old.Cancelled = true;
                activeToken = null;
                p = TakeCurrentProcessLocked();
                lock (statusLock)
                {
                    state = ZapretStates.Off;
                    strategy = "";
                    step = 0;
                    message = "";
                }
            }
            if (p != null) KillAndWait(p);
            CloseJob();
            // Настройки не меняем: если zapret был включён, при следующем запуске он поднимется сам.
        }

        Process TakeCurrentProcessLocked()
        {
            lock (procLock)
            {
                Process p = currentProcess;
                currentProcess = null;
                return p;
            }
        }

        void ClearCurrentProcessLocked(Process p)
        {
            lock (procLock)
            {
                if (object.ReferenceEquals(currentProcess, p)) currentProcess = null;
            }
        }

        void KillAndWait(Process p)
        {
            if (p == null) return;
            try { if (!p.HasExited) p.Kill(); } catch { }
            try { p.WaitForExit(3000); } catch { }
            try
            {
                if (!p.HasExited)
                {
                    p.Kill();
                    p.WaitForExit(1000);
                }
            }
            catch { }
            try { p.Dispose(); } catch { }
        }

        // ------------------------------------------------------------------
        // Сессия подбора
        // ------------------------------------------------------------------

        void RunSession(RunToken tok, string preferredStrategy)
        {
            // Сессии выполняются строго по одной: если пользователь остановил подбор и сразу
            // запустил заново, новая сессия дождётся завершения старой (она уже отменена).
            lock (workerGate)
            {
                if (!IsCurrent(tok)) return;

                Process proc = null;
                try
                {
                    if (!IsAdministrator())
                    {
                        Fail(tok, "нужны права администратора");
                        return;
                    }

                    if (HasForeignWinws())
                    {
                        Fail(tok, "winws2 уже запущен другим приложением");
                        return;
                    }

                    UpdateStatusFor(tok, ZapretStates.Preparing, "", 0, ZapretStrategies.All.Length, 0,
                        "Распаковка winws2…");
                    string runtimeDir;
                    try
                    {
                        runtimeDir = EnsureRuntime();
                    }
                    catch (Exception ex)
                    {
                        Fail(tok, "ошибка подготовки zapret: " + ex.Message);
                        return;
                    }
                    if (!IsCurrent(tok)) return;

                    UpdateStatusFor(tok, ZapretStates.Preparing, "", 0, ZapretStrategies.All.Length, 0,
                        "Загрузка IP YouTube и Discord…");
                    ServiceListsResult serviceLists;
                    try
                    {
                        serviceLists = BuildServiceLists(runtimeDir, tok);
                    }
                    catch (Exception ex)
                    {
                        if (!IsCurrent(tok)) return;
                        Fail(tok, "не удалось загрузить IP: " + ex.Message);
                        return;
                    }
                    if (!IsCurrent(tok)) return;

                    int resolvedIps = serviceLists.IpCount;
                    Target[] probes = BuildProbeTargets(serviceLists);
                    // Без IP для www.youtube.com проверка любой стратегии упрётся в DNS,
                    // поэтому сразу сообщаем о проблеме с определением адреса.
                    if (!HasFixedIps(probes[0]))
                    {
                        Fail(tok, "не удалось определить IP " + probes[0].Host + " (DNS и DoH недоступны)");
                        return;
                    }

                    List<ZapretStrategies.Strategy> order = BuildOrder(preferredStrategy);
                    int totalCount = ZapretStrategies.All.Length;
                    string lastError = "";
                    int tested = 0;

                    for (int i = 0; i < order.Count; i++)
                    {
                        if (!IsCurrent(tok)) return;
                        ZapretStrategies.Strategy cand = order[i];
                        tested++;
                        UpdateStatusFor(tok, ZapretStates.Testing, cand.Name, tested, totalCount,
                            resolvedIps, "");

                        if (HasForeignWinws())
                        {
                            Fail(tok, "winws2 уже запущен другим приложением");
                            return;
                        }

                        string startError;
                        WinwsRun run = StartWinws(runtimeDir, cand, out startError);
                        if (run == null)
                        {
                            lastError = cand.Name + ": " + (startError.Length > 0 ? startError : "не удалось запустить winws2");
                            RecordStrategyResult(cand.Name, false);
                            continue;
                        }
                        proc = run.Process;
                        SetCurrentProcess(proc);

                        if (!WaitWinwsReady(run, tok))
                        {
                            if (!IsCurrent(tok)) { AbortProcess(ref proc); return; }
                            string why = run.FirstError();
                            bool exited = ProcessExited(proc);
                            if (exited) lastError = cand.Name + ": " + (why.Length > 0 ? why : "winws2 завершился при запуске");
                            else lastError = cand.Name + ": winws2 не начал перехват трафика";
                            RecordStrategyResult(cand.Name, false);
                            AbortProcess(ref proc);
                            continue;
                        }

                        // Небольшая пауза после старта перехвата, чтобы правила WinDivert успели примениться.
                        if (!ShortSleep(tok, 220))
                        {
                            AbortProcess(ref proc);
                            return;
                        }

                        if (ProcessExited(proc))
                        {
                            string why = run.FirstError();
                            lastError = cand.Name + ": " + (why.Length > 0 ? why : "winws2 завершился");
                            RecordStrategyResult(cand.Name, false);
                            AbortProcess(ref proc);
                            continue;
                        }

                        ProbeOutcome po = Probe(probes);
                        if (!IsCurrent(tok))
                        {
                            AbortProcess(ref proc);
                            return;
                        }
                        if (po.Passed)
                        {
                            RecordStrategyResult(cand.Name, true);
                            PersistStrategyResults();
                            SaveSettings(true, cand.Name);
                            if (!IsCurrent(tok))
                            {
                                // Пользователь уже нажал «Стоп», пока сохранялись настройки.
                                SaveSettings(false, null);
                                AbortProcess(ref proc);
                                return;
                            }
                            // Оставляем winws2 работать: процесс остаётся в currentProcess до остановки.
                            proc = null;
                            UpdateStatusFor(tok, ZapretStates.Active, cand.Name, tested, totalCount,
                                resolvedIps, "");
                            return;
                        }

                        lastError = cand.Name + ": " + po.Summary;
                        RecordStrategyResult(cand.Name, false);
                        AbortProcess(ref proc);
                    }

                    if (!IsCurrent(tok)) return;
                    string finalMsg = "нет рабочей стратегии";
                    if (tested > 0 && lastError.Length > 0)
                    {
                        if (finalMsg.Length + lastError.Length + 3 <= 240) finalMsg += " — " + lastError;
                    }
                    Fail(tok, finalMsg);
                }
                catch (Exception ex)
                {
                    AbortProcess(ref proc);
                    if (IsCurrent(tok)) Fail(tok, "ошибка zapret: " + ex.Message);
                }
                finally
                {
                    AbortProcess(ref proc);
                }
            }
        }

        void Fail(RunToken tok, string msg)
        {
            if (!IsCurrent(tok)) return;
            PersistStrategyResults();
            SaveSettings(false, null);
            UpdateStatusFor(tok, ZapretStates.Failed, "", 0, ZapretStrategies.All.Length, Snapshot().IpCount, msg);
        }

        void AbortProcess(ref Process proc)
        {
            if (proc == null) return;
            Process p = proc;
            proc = null;
            ClearCurrentProcess(p);
            KillAndWait(p);
        }

        bool ShortSleep(RunToken tok, int ms)
        {
            int slept = 0;
            while (slept < ms)
            {
                if (!IsCurrent(tok)) return false;
                int chunk = Math.Min(40, ms - slept);
                Thread.Sleep(chunk);
                slept += chunk;
            }
            return IsCurrent(tok);
        }

        static bool ProcessExited(Process p)
        {
            try { return p.HasExited; } catch { return true; }
        }

        static List<ZapretStrategies.Strategy> BuildOrder(string preferred)
        {
            var order = new List<ZapretStrategies.Strategy>();
            ZapretStrategies.Strategy pref = ZapretStrategies.Find(preferred);
            if (pref != null) order.Add(pref);
            foreach (ZapretStrategies.Strategy s in ZapretStrategies.All)
            {
                if (pref != null && object.ReferenceEquals(pref, s)) continue;
                order.Add(s);
            }
            return order;
        }

        WinwsRun StartWinws(string runtimeDir, ZapretStrategies.Strategy cand, out string error)
        {
            error = "";
            string exe = Path.Combine(runtimeDir, "bin", "winws2.exe");
            if (!File.Exists(exe)) { error = "не найден bin\\winws2.exe"; return null; }

            WinwsRun run = new WinwsRun();
            try
            {
                var psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = cand.Args;
                psi.WorkingDirectory = runtimeDir;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;

                var p = new Process();
                p.StartInfo = psi;
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { run.AddLine(e.Data); };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { run.AddLine(e.Data); };
                p.Start();
                run.Process = p;
                AssignToJob(p);
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                return run;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                try { if (run.Process != null) KillAndWait(run.Process); } catch { }
                return null;
            }
        }

        bool WaitWinwsReady(WinwsRun run, RunToken tok)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < WinwsStartupWaitMs)
            {
                if (!IsCurrent(tok)) return false;
                if (run.CaptureStarted) return true;
                if (ProcessExited(run.Process)) return false;
                Thread.Sleep(70);
            }
            return run.CaptureStarted && !ProcessExited(run.Process);
        }

        class ProbeOutcome
        {
            public bool Passed;
            public string Summary = "";
        }

        static bool HasFixedIps(Target t)
        {
            return t != null && t.FixedIps != null && t.FixedIps.Count > 0;
        }

        static bool ProbePassed(CheckResult r)
        {
            return r != null && (r.Verdict == Verdicts.Ok || r.Verdict == Verdicts.Slow);
        }

        static int CountPassed(CheckResult[] results)
        {
            int n = 0;
            foreach (CheckResult r in results) if (ProbePassed(r)) n++;
            return n;
        }

        static CheckResult[] RunProbeTargets(Target[] targets, Settings s)
        {
            var results = new CheckResult[targets.Length];
            var tasks = new Task[targets.Length];
            for (int i = 0; i < targets.Length; i++)
            {
                int idx = i;
                tasks[idx] = Task.Run(delegate
                {
                    try { results[idx] = Checker.Check(targets[idx], s); }
                    catch (Exception ex)
                    {
                        results[idx] = new CheckResult
                        {
                            Id = targets[idx].Id, Name = targets[idx].Name,
                            Host = targets[idx].Host, Port = targets[idx].Port,
                            Verdict = Verdicts.Error, Detail = ex.Message, Error = ex.Message
                        };
                    }
                });
            }
            try { Task.WaitAll(tasks, ProbeWaitMs); } catch { }
            return results;
        }

        ProbeOutcome Probe(Target[] targets)
        {
            var s = new Settings();
            s.Timeout = ProbeTimeoutMs / 1000.0;
            s.Speed = false;
            s.Workers = targets.Length;

            Stopwatch sw = Stopwatch.StartNew();
            CheckResult[] best = RunProbeTargets(targets, s);
            int passed = CountPassed(best);

            // Если все цели упали мгновенно — возможна гонка старта winws2 (правила перехвата
            // ещё не применились): даём перехвату время и повторяем проверку один раз.
            if (passed == 0 && sw.ElapsedMilliseconds < 1500)
            {
                Thread.Sleep(500);
                CheckResult[] again = RunProbeTargets(targets, s);
                if (CountPassed(again) > passed)
                {
                    best = again;
                    passed = CountPassed(best);
                }
            }

            // Часть целей работает, часть упала — вероятен кратковременный всплеск на стороне
            // провайдера, а не проблема стратегии. Перепроверяем только упавшие цели.
            if (passed > 0 && passed < targets.Length)
            {
                var idx = new List<int>();
                for (int i = 0; i < targets.Length; i++)
                    if (!ProbePassed(best[i])) idx.Add(i);
                if (idx.Count > 0)
                {
                    Thread.Sleep(250);
                    var subset = new Target[idx.Count];
                    for (int j = 0; j < idx.Count; j++) subset[j] = targets[idx[j]];
                    CheckResult[] second = RunProbeTargets(subset, s);
                    for (int j = 0; j < idx.Count; j++)
                    {
                        int i = idx[j];
                        if (ProbePassed(second[j])) best[i] = second[j];
                        else if (best[i] == null && second[j] != null) best[i] = second[j];
                    }
                }
            }

            var failed = new List<string>();
            for (int i = 0; i < targets.Length; i++)
            {
                CheckResult r = best[i];
                if (r == null)
                {
                    failed.Add(targets[i].Name + ": нет ответа");
                    continue;
                }
                if (ProbePassed(r)) continue;
                failed.Add(targets[i].Name + ": " + Verdicts.Short(r.Verdict));
            }
            var po = new ProbeOutcome();
            po.Passed = failed.Count == 0;
            po.Summary = po.Passed ? "ok" : string.Join(", ", failed.ToArray());
            return po;
        }

        // ------------------------------------------------------------------
        // Проверки окружения и рантайм
        // ------------------------------------------------------------------

        static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        static bool HasForeignWinws()
        {
            string[] names = new string[] { "winws2", "winws" };
            foreach (string name in names)
            {
                Process[] ps = null;
                try
                {
                    ps = Process.GetProcessesByName(name);
                    if (ps.Length > 0) return true;
                }
                catch { }
                finally
                {
                    if (ps != null) foreach (Process p in ps) { try { p.Dispose(); } catch { } }
                }
            }
            return false;
        }

        static string EnsureRuntime()
        {
            string primary = Path.Combine(Config.ExeDir, "zapret");
            string err1;
            if (TryEnsureRuntimeAt(primary, out err1)) return primary;

            string localRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ServiceChecker");
            string fallback = Path.Combine(localRoot, "zapret");
            string err2;
            if (TryEnsureRuntimeAt(fallback, out err2)) return fallback;
            throw new IOException("не удалось распаковать winws2 (" + err1 + "; " + err2 + ")");
        }

        static bool TryEnsureRuntimeAt(string dir, out string error)
        {
            error = "";
            try
            {
                Directory.CreateDirectory(dir);
                string marker = Path.Combine(dir, ".runtime-version");
                string winws = Path.Combine(dir, "bin", "winws2.exe");
                bool fresh = false;
                if (File.Exists(marker) && RuntimeLooksComplete(dir))
                {
                    try { fresh = File.ReadAllText(marker, Encoding.UTF8).Trim() == RuntimeMarker; }
                    catch { fresh = false; }
                }
                if (!fresh)
                {
                    Assembly asm = Assembly.GetExecutingAssembly();
                    using (Stream res = asm.GetManifestResourceStream(RuntimeResourceName))
                    {
                        if (res == null) { error = "в exe нет встроенного рантайма zapret"; return false; }
                        using (var gz = new GZipStream(res, CompressionMode.Decompress))
                        using (var zip = new ZipArchive(gz, ZipArchiveMode.Read))
                        {
                            foreach (ZipArchiveEntry entry in zip.Entries)
                            {
                                string name = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                                if (name.Length == 0 || name.EndsWith(Path.DirectorySeparatorChar.ToString())) continue;
                                if (Path.IsPathRooted(name) || name.IndexOf("..", StringComparison.Ordinal) >= 0) continue;
                                string dest = Path.Combine(dir, name);
                                string parent = Path.GetDirectoryName(dest);
                                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                                using (Stream src = entry.Open())
                                using (var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                                    src.CopyTo(dst);
                            }
                        }
                    }
                    try { File.Delete(marker); } catch { }
                    File.WriteAllText(marker, RuntimeMarker, new UTF8Encoding(false));
                }

                string lists = Path.Combine(dir, "lists");
                Directory.CreateDirectory(lists);
                EnsureEmptyFile(Path.Combine(lists, "list-general-user.txt"));
                EnsureEmptyFile(Path.Combine(lists, "list-exclude-user.txt"));
                EnsureEmptyFile(Path.Combine(lists, "ipset-exclude-user.txt"));
                return File.Exists(winws) && File.Exists(Path.Combine(dir, "lua", "zapret-lib.lua"));
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        static bool RuntimeLooksComplete(string dir)
        {
            string[] required = new string[]
            {
                Path.Combine("bin", "winws2.exe"),
                Path.Combine("bin", "cygwin1.dll"),
                Path.Combine("bin", "WinDivert.dll"),
                Path.Combine("bin", "WinDivert64.sys"),
                Path.Combine("lua", "blobs.lua"),
                Path.Combine("lua", "zapret-lib.lua"),
                Path.Combine("lua", "zapret-antidpi.lua"),
                Path.Combine("lua", "wssize-retry.lua"),
                Path.Combine("lua", "quic-upgrade.lua"),
                Path.Combine("lists", "list-google-base.txt"),
                Path.Combine("lists", "list-general-base.txt"),
                Path.Combine("lists", "list-exclude.txt"),
                Path.Combine("lists", "ipset-exclude.txt")
            };
            foreach (string rel in required)
                if (!File.Exists(Path.Combine(dir, rel))) return false;
            return true;
        }

        static void EnsureEmptyFile(string path)
        {
            if (!File.Exists(path)) File.WriteAllText(path, "", new UTF8Encoding(false));
        }

        // ------------------------------------------------------------------
        // Автозагрузка IP и списки доменов
        // ------------------------------------------------------------------

        static string[] ReadHostLines(string path)
        {
            var result = new List<string>();
            if (!File.Exists(path)) return result.ToArray();
            foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                string s = raw.Trim();
                if (s.Length == 0) continue;
                if (s.StartsWith("#") || s.StartsWith("!")) continue;
                result.Add(s);
            }
            return result.ToArray();
        }

        static string DnsNameFromListEntry(string entry)
        {
            string e = entry.Trim();
            if (e.StartsWith("^")) e = e.Substring(1);
            if (e.Length == 0 || e.Length > 253) return null;
            foreach (char c in e)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                          (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '_';
                if (!ok) return null;
            }
            if (e.IndexOf('.') < 0) return null;
            return e;
        }

        static bool IsPublicIp(IPAddress ip)
        {
            if (ip == null) return false;
            if (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6Multicast || ip.IsIPv6SiteLocal)
                return false;
            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                byte[] b = ip.GetAddressBytes();
                if (b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224) return false;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return false;
                if (b[0] == 192 && b[1] == 168) return false;
                if (b[0] == 169 && b[1] == 254) return false;
                if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return false;
                if (b[0] == 198 && (b[1] == 18 || b[1] == 19)) return false;
                return true;
            }
            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                byte[] v6 = ip.GetAddressBytes();
                bool allZero = true;
                foreach (byte x in v6) if (x != 0) { allZero = false; break; }
                if (allZero) return false;
                if ((v6[0] & 0xFE) == 0xFC) return false; // fc00::/7 (ULA)
                // IPv4-mapped ::ffff:a.b.c.d — пропускаем, чтобы не дублировать IPv4.
                bool mapped = true;
                for (int i = 0; i < 10; i++) if (v6[i] != 0) { mapped = false; break; }
                if (mapped && v6[10] == 0xFF && v6[11] == 0xFF) return false;
                return true;
            }
            return false;
        }

        // Запрос A-записи через DoH (dns.google, при неудаче cloudflare-dns.com).
        // Возвращает только публичные IPv4-адреса.
        static List<IPAddress> ResolveViaDoh(string host, int timeoutMs)
        {
            var result = new List<IPAddress>();
            foreach (string template in DohEndpoints)
            {
                if (result.Count > 0) break;
                try
                {
                    string url = string.Format(CultureInfo.InvariantCulture, template, Uri.EscapeDataString(host));
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                    req.Proxy = null;
                    req.Method = "GET";
                    req.Timeout = timeoutMs;
                    req.ReadWriteTimeout = timeoutMs;
                    req.UserAgent = "Mozilla/5.0";
                    req.Accept = "application/dns-json";
                    req.KeepAlive = false;
                    req.AutomaticDecompression = DecompressionMethods.None;
                    string text;
                    using (WebResponse resp = req.GetResponse())
                    using (Stream s = resp.GetResponseStream())
                    using (var reader = new StreamReader(s, Encoding.UTF8))
                        text = reader.ReadToEnd();

                    var root = MiniJson.Parse(text) as Dictionary<string, object>;
                    if (root == null) continue;
                    object v;
                    if (root.TryGetValue("Status", out v) && v is double && (double)v != 0) continue;
                    var answers = root.TryGetValue("Answer", out v) ? v as List<object> : null;
                    if (answers == null) continue;
                    foreach (object item in answers)
                    {
                        var a = item as Dictionary<string, object>;
                        if (a == null) continue;
                        if (!a.TryGetValue("data", out v)) continue;
                        string data = v as string;
                        IPAddress ip;
                        if (data == null || !IPAddress.TryParse(data.Trim(), out ip)) continue;
                        if (ip.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (!IsPublicIp(ip)) continue;
                        if (!result.Contains(ip)) result.Add(ip);
                    }
                }
                catch { }
            }
            return result;
        }

        static void AddResolved(Dictionary<string, List<IPAddress>> resolved, string host, IEnumerable<IPAddress> addrs)
        {
            List<IPAddress> list;
            if (!resolved.TryGetValue(host, out list))
            {
                list = new List<IPAddress>();
                resolved[host] = list;
            }
            foreach (IPAddress ip in addrs)
            {
                if (!IsPublicIp(ip)) continue;
                if (!list.Contains(ip)) list.Add(ip);
            }
        }

        static bool HasResolved(Dictionary<string, List<IPAddress>> resolved, string host)
        {
            List<IPAddress> list;
            return resolved.TryGetValue(host, out list) && list.Count > 0;
        }

        // Готовит цели для проверки стратегий: каждая цель получает фиксированные IP,
        // найденные через системный DNS или DoH, чтобы проверка не зависела от DNS-блокировки.
        static Target[] BuildProbeTargets(ServiceListsResult lists)
        {
            var result = new Target[ProbeTargets.Length];
            for (int i = 0; i < ProbeTargets.Length; i++)
            {
                Target src = ProbeTargets[i];
                var t = new Target { Id = src.Id, Name = src.Name, Host = src.Host, Port = src.Port, Path = src.Path };
                List<IPAddress> ips;
                if (lists != null && lists.Resolved.TryGetValue(src.Host, out ips) && ips.Count > 0)
                {
                    var fixedIps = new List<IPAddress>();
                    foreach (IPAddress ip in ips)
                    {
                        if (ip.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (!fixedIps.Contains(ip)) fixedIps.Add(ip);
                        if (fixedIps.Count >= 2) break;
                    }
                    if (fixedIps.Count == 0)
                    {
                        foreach (IPAddress ip in ips)
                        {
                            if (!fixedIps.Contains(ip)) fixedIps.Add(ip);
                            if (fixedIps.Count >= 2) break;
                        }
                    }
                    if (fixedIps.Count > 0) t.FixedIps = fixedIps;
                }
                result[i] = t;
            }
            return result;
        }

        // Резолвит домены YouTube и Discord (системный DNS + DoH для заблокированных имён),
        // обновляет списки и ipset-all.txt. Возвращает количество IP и карту host → IP.
        ServiceListsResult BuildServiceLists(string runtimeDir, RunToken tok)
        {
            string lists = Path.Combine(runtimeDir, "lists");
            Directory.CreateDirectory(lists);

            string[] google = ReadHostLines(Path.Combine(lists, "list-google-base.txt"));
            string[] general = ReadHostLines(Path.Combine(lists, "list-general-base.txt"));
            var utf8 = new UTF8Encoding(false);

            // Актуальные списки для winws2 (пользовательские list-*-user.txt не трогаем).
            File.WriteAllLines(Path.Combine(lists, "list-google.txt"), google, utf8);
            File.WriteAllLines(Path.Combine(lists, "list-general.txt"), general, utf8);
            EnsureEmptyFile(Path.Combine(lists, "list-general-user.txt"));
            EnsureEmptyFile(Path.Combine(lists, "list-exclude-user.txt"));
            EnsureEmptyFile(Path.Combine(lists, "ipset-exclude-user.txt"));

            var dnsHosts = new List<string>();
            var seenHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] all = new string[google.Length + general.Length];
            Array.Copy(google, 0, all, 0, google.Length);
            Array.Copy(general, 0, all, google.Length, general.Length);
            foreach (string entry in all)
            {
                string h = DnsNameFromListEntry(entry);
                if (h == null) continue;
                if (seenHosts.Add(h)) dnsHosts.Add(h);
            }
            // Цели проверки (например, www.youtube.com) тоже резолвим и добавляем в ipset.
            foreach (Target probe in ProbeTargets)
            {
                if (seenHosts.Add(probe.Host)) dnsHosts.Add(probe.Host);
            }

            // 1. Системный DNS.
            var names = new List<string>();
            var tasks = new List<Task<IPAddress[]>>();
            foreach (string h in dnsHosts)
            {
                if (!IsCurrent(tok)) break;
                try
                {
                    tasks.Add(Dns.GetHostAddressesAsync(h));
                    names.Add(h);
                }
                catch { }
            }

            if (tasks.Count > 0)
            {
                // WaitAll ждёт все задачи (или таймаут), затем бросает AggregateException,
                // если часть имён не разрешилась; это нормально — их добьём через DoH.
                try { Task.WaitAll(tasks.ToArray(), DnsWaitMs); } catch { }
            }

            var result = new ServiceListsResult();
            Dictionary<string, List<IPAddress>> resolved = result.Resolved;
            for (int i = 0; i < tasks.Count; i++)
            {
                if (!IsCurrent(tok)) break;
                Task<IPAddress[]> t = tasks[i];
                if (!t.IsCompleted || t.IsFaulted || t.IsCanceled) continue;
                IPAddress[] addrs = null;
                try { addrs = t.Result; } catch { }
                if (addrs == null) continue;
                AddResolved(resolved, names[i], addrs);
            }

            // 2. DoH для имён, которые системный DNS не разрешил (NXDOMAIN/таймаут и т.п.).
            var needDoh = new List<string>();
            foreach (string h in dnsHosts)
            {
                if (!HasResolved(resolved, h)) needDoh.Add(h);
            }
            if (needDoh.Count > 0 && IsCurrent(tok))
            {
                var dohTasks = new Task<List<IPAddress>>[needDoh.Count];
                for (int i = 0; i < needDoh.Count; i++)
                {
                    string h = needDoh[i];
                    dohTasks[i] = Task.Run(delegate { return ResolveViaDoh(h, DohRequestTimeoutMs); });
                }
                try { Task.WaitAll(dohTasks, DohWaitMs); } catch { }
                for (int i = 0; i < needDoh.Count; i++)
                {
                    if (!IsCurrent(tok)) break;
                    Task<List<IPAddress>> t = dohTasks[i];
                    if (!t.IsCompleted || t.IsFaulted || t.IsCanceled) continue;
                    List<IPAddress> ips = null;
                    try { ips = t.Result; } catch { }
                    if (ips != null && ips.Count > 0) AddResolved(resolved, needDoh[i], ips);
                }
            }

            var ordered = new List<string>();
            var seenIps = new HashSet<string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, List<IPAddress>> kv in resolved)
            {
                foreach (IPAddress ip in kv.Value)
                {
                    string text = ip.ToString();
                    string key = text + "|" + (ip.AddressFamily == AddressFamily.InterNetwork ? "32" : "128");
                    if (!seenIps.Add(key)) continue;
                    ordered.Add(text + (ip.AddressFamily == AddressFamily.InterNetwork ? "/32" : "/128"));
                }
            }
            ordered.Sort(StringComparer.Ordinal);
            File.WriteAllLines(Path.Combine(lists, "ipset-all.txt"), ordered.ToArray(), utf8);
            result.IpCount = ordered.Count;
            return result;
        }

        // ------------------------------------------------------------------
        // Job Object: winws2 автоматически завершается вместе с приложением,
        // даже если процесс ServicePulse.exe был снят аварийно.
        // ------------------------------------------------------------------

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct IO_COUNTERS
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string lpName);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetInformationJobObject(IntPtr hJob, int infoClass,
            ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, uint length);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr hObject);

        IntPtr jobHandle = IntPtr.Zero;

        IntPtr EnsureJob()
        {
            if (jobHandle != IntPtr.Zero) return jobHandle;
            try
            {
                IntPtr job = CreateJobObject(IntPtr.Zero, null);
                if (job == IntPtr.Zero) return IntPtr.Zero;
                var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                uint len = (uint)Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
                if (!SetInformationJobObject(job, 9, ref info, len))
                {
                    CloseHandle(job);
                    return IntPtr.Zero;
                }
                jobHandle = job;
            }
            catch { jobHandle = IntPtr.Zero; }
            return jobHandle;
        }

        void AssignToJob(Process p)
        {
            try
            {
                IntPtr job = EnsureJob();
                if (job != IntPtr.Zero) AssignProcessToJobObject(job, p.Handle);
            }
            catch { }
        }

        void CloseJob()
        {
            IntPtr job = jobHandle;
            jobHandle = IntPtr.Zero;
            if (job != IntPtr.Zero)
            {
                try { CloseHandle(job); } catch { }
            }
        }
    }
}
