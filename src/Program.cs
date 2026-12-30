using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ServiceChecker
{
    static class Program
    {
        public const string AppName = "ServicePulse";

        static Mutex singleInstance;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindow(string lpClassName, string lpWindowName);
        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        const int SW_RESTORE = 9;

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, System.Threading.ThreadExceptionEventArgs e)
            {
                MessageBox.Show("Непредвиденная ошибка:\n" + e.Exception.Message,
                    AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            };

            // Один экземпляр: повторный запуск выводит уже открытое окно.
            bool created;
            singleInstance = new Mutex(true, "ServicePulse.SingleInstance", out created);
            if (!created)
            {
                IntPtr h = FindWindow(null, AppName);
                if (h != IntPtr.Zero)
                {
                    ShowWindow(h, SW_RESTORE);
                    SetForegroundWindow(h);
                }
                return;
            }
            GC.KeepAlive(singleInstance); // мьютекс держим до конца работы приложения

            try
            {
                Config cfg = Config.Load(); // читаем конфиг до создания окна — ошибку покажем понятно
                Application.Run(new MainForm(cfg));
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Не удалось запустить приложение:\n" + ex.Message +
                    "\n\nФайл настроек: " + Config.UserConfigPath,
                    AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
