using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;

namespace ServiceChecker
{
    class Target
    {
        public string Id;
        public string Name;
        public string Host;
        public int Port = 443;
        public string Path = "/";
        public string SpeedUrl;
        public bool Control;
        public string Note = "";
        // Заранее найденные IP (DoH/системный DNS) для проверки в обход системного DNS.
        // В services.json не сохраняется.
        public List<IPAddress> FixedIps;

        public string Url { get { return "https://" + Host + Path; } }
        public string SpeedTestUrl { get { return string.IsNullOrEmpty(SpeedUrl) ? Url : SpeedUrl; } }
    }

    class Settings
    {
        public double Timeout = 6.0;
        public bool Speed = false;
        public long SpeedBytes = 2000000;
        public double MinSpeed = 2.0;
        public int Workers = 8;
        public int IntervalSec = 600; // интервал фоновой автопроверки, сек (по умолчанию 10 минут)
        public string Theme = "dark"; // "dark" или "light" (светлая в стиле samara.fun)
        public bool Zapret = false;          // автоматически включать обход блокировок (winws2) при запуске
        public string ZapretStrategy = "";   // последняя рабочая стратегия winws2; пусто — подобрать заново
        public Dictionary<string, bool> ZapretResults = new Dictionary<string, bool>(); // имя стратегии → работала ли при последнем подборе
        public string VpnIp = "";     // ручной IP сервера VPN для проверки доступности; пусто — определять автоматически
        public string VpnUntil = "";  // дата окончания подписки VPN ("yyyy-MM-dd" и др.); пусто — полоса прогресса скрыта
        public bool Autostart = false; // добавлять ServicePulse в автозагрузку Windows (Run key HKCU)
    }

    class Config
    {
        public readonly List<Target> Targets = new List<Target>();
        public readonly Settings Settings = new Settings();

        public const string FileName = "services.json";

        public static string ExeDir
        {
            get { return Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); }
        }

        public static string UserConfigPath
        {
            get { return Path.Combine(ExeDir, FileName); }
        }

        // Достаёт встроенную копию services.json рядом с exe при первом запуске.
        public static void EnsureUserConfig()
        {
            try
            {
                string path = UserConfigPath;
                if (File.Exists(path)) return;
                string text = ReadEmbedded();
                if (text != null) File.WriteAllText(path, text, new UTF8Encoding(false));
            }
            catch { }
        }

        static string ReadEmbedded()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream(FileName))
                {
                    if (s == null) return null;
                    using (var r = new StreamReader(s, Encoding.UTF8))
                        return r.ReadToEnd();
                }
            }
            catch { return null; }
        }

        public static Config Load()
        {
            EnsureUserConfig();
            string text;
            string path = UserConfigPath;
            if (File.Exists(path)) text = File.ReadAllText(path, Encoding.UTF8);
            else
            {
                text = ReadEmbedded();
                if (text == null) throw new FileNotFoundException("Не найден файл настроек " + FileName);
            }
            return Parse(text);
        }

        // Сохраняет конфигурацию в пользовательский services.json рядом с exe.
        public static void Save(Config cfg)
        {
            EnsureUserConfig();
            var sb = new StringBuilder();
            sb.Append("{\n  \"defaults\": {\n");
            sb.Append("    \"timeout\": ").Append(cfg.Settings.Timeout.ToString("0.###", CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("    \"speed\": ").Append(cfg.Settings.Speed ? "true" : "false").Append(",\n");
            sb.Append("    \"speed_bytes\": ").Append(cfg.Settings.SpeedBytes.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("    \"min_speed\": ").Append(cfg.Settings.MinSpeed.ToString("0.###", CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("    \"workers\": ").Append(cfg.Settings.Workers.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("    \"interval_sec\": ").Append(cfg.Settings.IntervalSec.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            string theme = string.Equals(cfg.Settings.Theme, "light", StringComparison.OrdinalIgnoreCase) ? "light" : "dark";
            sb.Append("    \"theme\": \"").Append(theme).Append("\",\n");
            sb.Append("    \"zapret\": ").Append(cfg.Settings.Zapret ? "true" : "false").Append(",\n");
            sb.Append("    \"zapret_strategy\": \"").Append(JsonEsc(cfg.Settings.ZapretStrategy ?? "")).Append("\",\n");
            sb.Append("    \"zapret_results\": {");
            var rk = new List<string>(cfg.Settings.ZapretResults.Keys);
            rk.Sort(StringComparer.Ordinal);
            for (int i = 0; i < rk.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append("\"").Append(JsonEsc(rk[i])).Append("\": ")
                  .Append(cfg.Settings.ZapretResults[rk[i]] ? "true" : "false");
            }
            sb.Append("},\n");
            sb.Append("    \"vpn_ip\": \"").Append(JsonEsc(cfg.Settings.VpnIp ?? "")).Append("\",\n");
            sb.Append("    \"vpn_until\": \"").Append(JsonEsc(cfg.Settings.VpnUntil ?? "")).Append("\",\n");
            sb.Append("    \"autostart\": ").Append(cfg.Settings.Autostart ? "true" : "false").Append("\n");
            sb.Append("  },\n  \"targets\": [\n");
            for (int i = 0; i < cfg.Targets.Count; i++)
            {
                Target t = cfg.Targets[i];
                var lines = new List<string>();
                lines.Add("      \"id\": \"" + JsonEsc(t.Id) + "\"");
                lines.Add("      \"name\": \"" + JsonEsc(t.Name) + "\"");
                lines.Add("      \"host\": \"" + JsonEsc(t.Host) + "\"");
                lines.Add("      \"port\": " + t.Port.ToString(CultureInfo.InvariantCulture));
                lines.Add("      \"path\": \"" + JsonEsc(string.IsNullOrEmpty(t.Path) ? "/" : t.Path) + "\"");
                if (!string.IsNullOrEmpty(t.SpeedUrl)) lines.Add("      \"speed_url\": \"" + JsonEsc(t.SpeedUrl) + "\"");
                if (t.Control) lines.Add("      \"control\": true");
                if (!string.IsNullOrEmpty(t.Note)) lines.Add("      \"note\": \"" + JsonEsc(t.Note) + "\"");
                sb.Append("    {\n").Append(string.Join(",\n", lines.ToArray())).Append("\n    }");
                sb.Append(i < cfg.Targets.Count - 1 ? ",\n" : "\n");
            }
            sb.Append("  ]\n}\n");
            File.WriteAllText(UserConfigPath, sb.ToString(), new UTF8Encoding(false));
        }

        static string JsonEsc(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        static Config Parse(string text)
        {
            var root = MiniJson.Parse(text) as Dictionary<string, object>;
            if (root == null) throw new FormatException("Корень services.json должен быть объектом");

            var cfg = new Config();
            object raw;
            var defs = root.TryGetValue("defaults", out raw) ? raw as Dictionary<string, object> : null;
            if (defs != null)
            {
                cfg.Settings.Timeout = GetDouble(defs, "timeout", cfg.Settings.Timeout);
                cfg.Settings.Speed = GetBool(defs, "speed", cfg.Settings.Speed);
                cfg.Settings.SpeedBytes = (long)GetDouble(defs, "speed_bytes", cfg.Settings.SpeedBytes);
                cfg.Settings.MinSpeed = GetDouble(defs, "min_speed", cfg.Settings.MinSpeed);
                cfg.Settings.Workers = (int)GetDouble(defs, "workers", cfg.Settings.Workers);
                cfg.Settings.IntervalSec = (int)GetDouble(defs, "interval_sec", cfg.Settings.IntervalSec);
                string theme = GetString(defs, "theme", cfg.Settings.Theme);
                cfg.Settings.Theme = string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase) ? "light" : "dark";
                cfg.Settings.Zapret = GetBool(defs, "zapret", cfg.Settings.Zapret);
                cfg.Settings.ZapretStrategy = GetString(defs, "zapret_strategy", "");
                cfg.Settings.ZapretResults = GetBoolMap(defs, "zapret_results");
                cfg.Settings.VpnIp = GetString(defs, "vpn_ip", "");
                cfg.Settings.VpnUntil = GetString(defs, "vpn_until", "");
                cfg.Settings.Autostart = GetBool(defs, "autostart", cfg.Settings.Autostart);
            }

            var arr = root.TryGetValue("targets", out raw) ? raw as List<object> : null;
            if (arr == null || arr.Count == 0) throw new FormatException("В services.json нет целей (targets)");

            var seen = new HashSet<string>();
            foreach (object item in arr)
            {
                var obj = item as Dictionary<string, object>;
                if (obj == null) continue;
                string host = GetString(obj, "host", "");
                if (host.Length == 0) continue;
                string id = GetString(obj, "id", host);
                if (!seen.Add(id)) throw new FormatException("Повторяющийся id цели: " + id);

                var t = new Target();
                t.Id = id;
                t.Name = GetString(obj, "name", host);
                t.Host = host;
                t.Port = (int)GetDouble(obj, "port", 443);
                string p = GetString(obj, "path", "/");
                if (p.Length == 0) p = "/";
                if (!p.StartsWith("/")) p = "/" + p;
                t.Path = p;
                t.SpeedUrl = GetString(obj, "speed_url", null);
                t.Control = GetBool(obj, "control", false);
                t.Note = GetString(obj, "note", "");
                cfg.Targets.Add(t);
            }
            if (cfg.Targets.Count == 0) throw new FormatException("В services.json нет корректных целей");
            return cfg;
        }

        static string GetString(Dictionary<string, object> o, string k, string def)
        {
            object v;
            if (o.TryGetValue(k, out v) && v != null) return Convert.ToString(v, CultureInfo.InvariantCulture);
            return def;
        }

        static double GetDouble(Dictionary<string, object> o, string k, double def)
        {
            object v;
            if (o.TryGetValue(k, out v) && v is double) return (double)v;
            return def;
        }

        static Dictionary<string, bool> GetBoolMap(Dictionary<string, object> o, string k)
        {
            var map = new Dictionary<string, bool>(StringComparer.Ordinal);
            object v;
            if (!o.TryGetValue(k, out v)) return map;
            var d = v as Dictionary<string, object>;
            if (d == null) return map;
            foreach (var kv in d)
                if (kv.Value is bool) map[kv.Key] = (bool)kv.Value;
            return map;
        }

        static bool GetBool(Dictionary<string, object> o, string k, bool def)
        {
            object v;
            if (o.TryGetValue(k, out v) && v is bool) return (bool)v;
            return def;
        }
    }
}
