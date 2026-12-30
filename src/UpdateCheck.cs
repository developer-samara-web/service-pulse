using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Windows.Forms;

namespace ServiceChecker
{
    // Проверка обновлений через GitHub.
    //
    // Свой commit зашивается в сборку build.py (src/BuildInfo.cs) и сравнивается
    // с HEAD основной ветки репозитория: если в гите есть более новые коммиты —
    // предлагаем обновиться. Сама сборка скачивается из последнего релиза
    // (asset ServicePulse.exe) и подменяет запущенный файл через cmd-скрипт
    // после выхода приложения — Windows не даёт перезаписать работающий exe.
    static class UpdateCheck
    {
        const string Repo = "developer-samara-web/service-pulse";
        const string ApiCommitsUrl = "https://api.github.com/repos/" + Repo + "/commits/main";
        const string ApiReleaseUrl = "https://api.github.com/repos/" + Repo + "/releases/latest";
        const string DownloadUrl = "https://github.com/" + Repo + "/releases/latest/download/ServicePulse.exe";
        const string UserAgent = "ServicePulse/" + "updater";

        public class Info
        {
            public string Commit;      // полный SHA HEAD основной ветки
            public string Tag;         // tag_name последнего релиза (может быть null)
            public string PublishedAt; // published_at последнего релиза (может быть null)
        }

        // Запрашивает HEAD ветки main и последний релиз. null — сеть/API недоступны.
        public static Info Check()
        {
            string sha = GetJsonString(ApiCommitsUrl, "sha");
            if (sha == null) return null;
            var info = new Info { Commit = sha };
            string body = HttpGet(ApiReleaseUrl);
            if (body != null)
            {
                info.Tag = ParseJsonString(body, "tag_name");
                info.PublishedAt = ParseJsonString(body, "published_at");
            }
            return info;
        }

        public static bool IsNewer(Info info)
        {
            if (info == null || string.IsNullOrEmpty(info.Commit)) return false;
            string mine = BuildInfo.Commit;
            if (string.IsNullOrEmpty(mine) || mine == "unknown" || mine == "dev") return false;
            // mine — короткий SHA из git rev-parse --short, info.Commit — полный.
            bool commitDiffers = info.Commit.Length < mine.Length ||
                   string.Compare(info.Commit, 0, mine, 0, mine.Length,
                       StringComparison.OrdinalIgnoreCase) != 0;
            if (!commitDiffers) return false;
            // Защита от «ложного» обновления: если в main есть коммиты, но нового
            // релиза ещё нет, скачался бы старый exe и приложение предлагало бы
            // обновиться по кругу. Предлагаем только если последний релиз новее
            // сборки (published_at > BuildTime). Если даты не парсятся — верим
            // сравнению commit'ов.
            DateTimeOffset rel, built;
            if (info.PublishedAt != null && BuildInfo.BuildTime != null &&
                DateTimeOffset.TryParse(info.PublishedAt, out rel) &&
                DateTimeOffset.TryParse(BuildInfo.BuildTime, out built))
            {
                return rel > built;
            }
            return true;
        }

        // Скачивает свежий exe из последнего релиза. true — файл готов к подмене.
        public static bool DownloadUpdate(string destPath)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(DownloadUrl);
            req.UserAgent = UserAgent;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 60000;
            req.AllowAutoRedirect = true;
            req.MaximumAutomaticRedirections = 5;
            req.Proxy = null;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream src = resp.GetResponseStream())
            using (FileStream dst = new FileStream(destPath, FileMode.Create, FileAccess.Write))
            {
                byte[] buf = new byte[65536];
                int n;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    dst.Write(buf, 0, n);
            }
            return true;
        }

        // Пишет update-скрипт и запускает его: он ждёт завершения этого процесса,
        // подменяет exe свежескачанным и запускает его снова.
        public static void ApplyUpdate(string downloadedPath)
        {
            string dir = Path.GetDirectoryName(Application.ExecutablePath);
            string exe = Application.ExecutablePath;
            string bat = Path.Combine(dir, "ServicePulse.update.bat");
            int pid = Process.GetCurrentProcess().Id;
            string script =
                "@echo off\r\n" +
                ":wait\r\n" +
                "tasklist /FI \"PID eq " + pid + "\" /NH | find \"" + pid + "\" >nul\r\n" +
                "if not errorlevel 1 (ping 127.0.0.1 -n 2 >nul & goto wait)\r\n" +
                "move /y \"" + downloadedPath + "\" \"" + exe + "\" >nul\r\n" +
                "start \"\" \"" + exe + "\"\r\n" +
                "del \"%~f0\"\r\n";
            File.WriteAllText(bat, script, Encoding.ASCII);
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c \"" + bat + "\"",
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                UseShellExecute = false,
            });
        }

        // ------------------------------------------------------------------

        static string GetJsonString(string url, string field)
        {
            return ParseJsonString(HttpGet(url), field);
        }

        static string ParseJsonString(string body, string field)
        {
            if (body == null) return null;
            try
            {
                var obj = MiniJson.Parse(body) as Dictionary<string, object>;
                object v;
                if (obj != null && obj.TryGetValue(field, out v)) return v as string;
            }
            catch { }
            return null;
        }

        static string HttpGet(string url)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = UserAgent;
                req.Timeout = 15000;
                req.ReadWriteTimeout = 15000;
                req.AllowAutoRedirect = true;
                req.Proxy = null;
                req.Headers.Add("Accept", "application/vnd.github+json");
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                using (var sr = new StreamReader(s, Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch { return null; }
        }
    }
}
