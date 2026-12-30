using System;
using System.Windows.Forms;

namespace ServiceChecker
{
    static class Program
    {
        public const string AppName = "ServicePulse";
        public const string AppVersion = "1.0";

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, System.Threading.ThreadExceptionEventArgs e)
            {
                MessageBox.Show("Непредвиденная ошибка:\n" + e.Exception.Message,
                    "ServicePulse", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };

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
                    "ServicePulse", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
