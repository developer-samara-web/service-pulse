using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace ServiceChecker
{
    // Диалог «Новый сервис» в стиле основного окна (тёмная или светлая тема).
    class AddServiceDialog : Form
    {
        public const int DW = 372, DH = 410;

        // Палитра диалога: тёмная (основное окно) или светлая в стиле samara.fun.
        readonly bool light;
        Color CBg, CInset, CInsetHover, CText, CSub, CMuted, CRed, CAccent;
        Color CFieldBorder, CCardBorder, CBtnOk, CBtnOkHover, CBtnOkText, CInsetTextHover;

        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("user32.dll")] static extern bool SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool redraw);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObj);
        const int WM_NCLBUTTONDOWN = 0xA1, HTCAPTION = 2;

        float S = 1f;
        readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();

        TextBox tbHost, tbName, tbPath;
        Panel pnlHost, pnlName, pnlPath;
        string errorText = "";
        int errorField = -1;
        RectangleF btnOk, btnCancel, closeRect;

        public string ResultHost = "";
        public int ResultPort = 443;
        public string ResultPath = "/";
        public string ResultName = "";

        public AddServiceDialog(bool lightTheme)
        {
            light = lightTheme;
            if (light)
            {
                CBg = Color.White;
                CInset = Color.FromArgb(243, 247, 253);
                CInsetHover = Color.FromArgb(232, 241, 253);
                CText = Color.FromArgb(17, 41, 80);
                CSub = Color.FromArgb(59, 80, 112);
                CMuted = Color.FromArgb(148, 163, 184);
                CRed = Color.FromArgb(220, 38, 38);
                CAccent = Color.FromArgb(69, 147, 248);
                CFieldBorder = Color.FromArgb(226, 236, 249);
                CCardBorder = Color.FromArgb(18, 17, 41, 80);
                CBtnOk = Color.FromArgb(69, 147, 248);
                CBtnOkHover = Color.FromArgb(48, 132, 241);
                CBtnOkText = Color.White;
                CInsetTextHover = Color.FromArgb(17, 41, 80);
            }
            else
            {
                CBg = Color.FromArgb(22, 24, 29);
                CInset = Color.FromArgb(31, 35, 44);
                CInsetHover = Color.FromArgb(44, 49, 61);
                CText = Color.FromArgb(244, 246, 249);
                CSub = Color.FromArgb(141, 147, 160);
                CMuted = Color.FromArgb(98, 104, 118);
                CRed = Color.FromArgb(255, 96, 92);
                CAccent = Color.FromArgb(64, 132, 255);
                CFieldBorder = Color.Empty;
                CCardBorder = Color.Transparent;
                CBtnOk = Color.FromArgb(240, 243, 248);
                CBtnOkHover = Color.FromArgb(220, 226, 236);
                CBtnOkText = CBg;
                CInsetTextHover = Color.White;
            }

            Text = "Новый сервис";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            KeyPreview = true;
            BackColor = CBg;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            using (Graphics g = CreateGraphics()) S = g.DpiX / 96f;
            ClientSize = new Size((int)Math.Round(DW * S), (int)Math.Round(DH * S));

            btnOk = new RectangleF(DW - 22 - 126, 350, 126, 38);
            btnCancel = new RectangleF(btnOk.X - 10 - 98, 350, 98, 38);
            closeRect = new RectangleF(DW - 22 - 28, 12, 28, 28);

            pnlHost = MakeField(102, 0, out tbHost);
            pnlName = MakeField(174, 1, out tbName);
            pnlPath = MakeField(246, 2, out tbPath);

            MouseMove += delegate(object s, MouseEventArgs e)
            {
                PointF p = new PointF(e.X / S, e.Y / S);
                bool overButton = btnOk.Contains(p) || btnCancel.Contains(p) || closeRect.Contains(p);
                Cursor = overButton ? Cursors.Hand : (p.Y <= 76f ? Cursors.SizeAll : Cursors.Default);
            };
            MouseLeave += delegate { Cursor = Cursors.Default; Invalidate(); };
            MouseDown += OnDialogMouseDown;
            KeyDown += OnDialogKeyDown;
            Shown += delegate { tbHost.Focus(); };
        }

        Font F(float px, bool bold = false, bool semibold = false)
        {
            string fam = semibold ? "Segoe UI Semibold" : "Segoe UI";
            FontStyle fs = bold ? FontStyle.Bold : FontStyle.Regular;
            string key = fam + "|" + px.ToString("0.##", CultureInfo.InvariantCulture) + "|" + (int)fs;
            Font f;
            if (!fonts.TryGetValue(key, out f))
            {
                try { f = new Font(fam, px, fs, GraphicsUnit.Pixel); }
                catch { f = new Font("Segoe UI", px, FontStyle.Bold, GraphicsUnit.Pixel); }
                fonts[key] = f;
            }
            return f;
        }

        Font IconFont(float px)
        {
            string key = "mdl2|" + px.ToString("0.##", CultureInfo.InvariantCulture);
            Font f;
            if (!fonts.TryGetValue(key, out f))
            {
                try { f = new Font("Segoe MDL2 Assets", px, FontStyle.Regular, GraphicsUnit.Pixel); }
                catch { f = new Font("Segoe UI Symbol", px, FontStyle.Regular, GraphicsUnit.Pixel); }
                fonts[key] = f;
            }
            return f;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                // Радиус углов диалога — как у блоков главного окна (14 px);
                // системное скругление DWM отключаем, чтобы оно не подменяло радиус.
                int pref = 1; // DWMWCP_DONOTROUND
                DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int));
                int dark = light ? 0 : 1;
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                int noBorder = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
                DwmSetWindowAttribute(Handle, 34, ref noBorder, sizeof(int));
            }
            catch { }
            ApplyWindowRegion();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Normal) ApplyWindowRegion();
        }

        // Скругление углов диалога областью с радиусом блоков (14 px).
        void ApplyWindowRegion()
        {
            if (!IsHandleCreated) return;
            try
            {
                int w = Width, h = Height;
                if (w <= 0 || h <= 0) return;
                int r = (int)Math.Round(MainForm.WindowCornerRadius * S);
                IntPtr rgn = CreateRoundRectRgn(0, 0, w + 1, h + 1, r * 2, r * 2);
                if (rgn != IntPtr.Zero && !SetWindowRgn(Handle, rgn, true)) DeleteObject(rgn);
            }
            catch { }
        }

        // ------------------------------------------------------------------
        // Поля ввода
        // ------------------------------------------------------------------

        class BufferedPanel : Panel
        {
            public BufferedPanel() { DoubleBuffered = true; }
        }

        Panel MakeField(int logicalY, int index, out TextBox tb)
        {
            var pnl = new BufferedPanel();
            pnl.BackColor = CBg;
            pnl.Location = new Point((int)Math.Round(22 * S), (int)Math.Round(logicalY * S));
            pnl.Size = new Size((int)Math.Round((DW - 44) * S), (int)Math.Round(42 * S));

            var box = new TextBox();
            box.BorderStyle = BorderStyle.None;
            box.BackColor = CInset;
            box.ForeColor = CText;
            box.Font = F(12.5f);
            box.AutoSize = false;
            box.Location = new Point((int)Math.Round(12 * S), (int)Math.Round(9 * S));
            box.Size = new Size(pnl.Width - (int)Math.Round(24 * S), (int)Math.Round(24 * S));
            box.MaxLength = 200;
            pnl.Controls.Add(box);

            Panel ownerPanel = pnl;
            box.GotFocus += delegate { ownerPanel.Invalidate(); };
            box.LostFocus += delegate { ownerPanel.Invalidate(); };
            box.KeyDown += OnDialogKeyDown;
            box.TextChanged += delegate
            {
                if (errorText.Length > 0) { errorText = ""; errorField = -1; Invalidate(); }
                foreach (Panel pp in new Panel[] { pnlHost, pnlName, pnlPath }) if (pp != null) pp.Invalidate();
            };
            pnl.Paint += delegate(object s, PaintEventArgs pe)
            {
                Graphics g = pe.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                RectangleF r = new RectangleF(0.75f, 0.75f, pnl.Width - 1.5f, pnl.Height - 1.5f);
                float fieldRadius = MainForm.BtnRadius(42f, 42f) * S;
                using (GraphicsPath path = RoundRect(r, fieldRadius))
                using (var b = new SolidBrush(CInset)) g.FillPath(b, path);
                Color bc = errorField == index ? CRed : (box.Focused ? CAccent : CFieldBorder);
                if (bc != Color.Empty && bc.A > 0)
                {
                    using (GraphicsPath path = RoundRect(r, fieldRadius))
                    using (var pen = new Pen(bc, 1.6f)) g.DrawPath(pen, path);
                }
            };
            Controls.Add(pnl);
            tb = box;
            return pnl;
        }

        static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        void FillRound(Graphics g, RectangleF r, float radius, Color c)
        {
            using (GraphicsPath p = RoundRect(r, radius))
            using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        void StrokeRound(Graphics g, RectangleF r, float radius, Color c, float width)
        {
            using (GraphicsPath p = RoundRect(r, radius))
            using (var pen = new Pen(c, width)) g.DrawPath(pen, p);
        }

        void DrawStr(Graphics g, string s, Font f, Color c, RectangleF r,
                     StringAlignment h = StringAlignment.Near, StringAlignment v = StringAlignment.Center)
        {
            using (var b = new SolidBrush(c))
            using (var sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.Alignment = h;
                sf.LineAlignment = v;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(s, f, b, r, sf);
            }
        }

        // Глиф Segoe MDL2 Assets, отцентрированный по видимым границам глифа.
        void DrawGlyph(Graphics g, string glyph, float px, Color c, RectangleF r)
        {
            try
            {
                using (var fam = new FontFamily("Segoe MDL2 Assets"))
                using (var path = new GraphicsPath())
                {
                    path.AddString(glyph, fam, (int)FontStyle.Regular, px, new PointF(0f, 0f), StringFormat.GenericTypographic);
                    RectangleF b = path.GetBounds();
                    if (b.Width <= 0.01f || b.Height <= 0.01f) return;
                    float tx = r.X + (r.Width - b.Width) / 2f - b.X;
                    float ty = r.Y + (r.Height - b.Height) / 2f - b.Y;
                    using (var m = new Matrix())
                    {
                        m.Translate(tx, ty);
                        path.Transform(m);
                    }
                    using (var br = new SolidBrush(c)) g.FillPath(br, path);
                }
            }
            catch
            {
                DrawStr(g, glyph, IconFont(px), c, r, StringAlignment.Center, StringAlignment.Center);
            }
        }

        // ------------------------------------------------------------------
        // Отрисовка
        // ------------------------------------------------------------------

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.Clear(CBg);
            g.ScaleTransform(S, S);

            PointF m = PointToClient(Cursor.Position);
            PointF mouse = new PointF(m.X / S, m.Y / S);

            DrawStr(g, "Новый сервис", F(18, true), CText, new RectangleF(22, 14, 260, 28));
            DrawStr(g, "Сохранится в services.json и сразу проверится", F(11), CSub, new RectangleF(22, 43, 300, 18));

            // Кнопка закрытия
            bool ch = closeRect.Contains(mouse);
            if (ch) FillRound(g, closeRect, MainForm.BtnRadius(closeRect), Color.FromArgb(229, 72, 77));
            DrawGlyph(g, "\uE8BB", 11f, ch ? Color.White : CSub, closeRect);

            // Подписи полей (левый край совпадает с полями — 22 px)
            DrawStr(g, "Домен или адрес", F(11, true), CSub, new RectangleF(22, 80, DW - 44, 16));
            DrawStr(g, "Название (необязательно)", F(11, true), CSub, new RectangleF(22, 156, DW - 44, 16));
            DrawStr(g, "Путь (необязательно, по умолчанию /)", F(11, true), CSub, new RectangleF(22, 228, DW - 44, 16));

            // Подсказка или ошибка
            if (errorText.Length > 0)
            {
                using (var b = new SolidBrush(CRed))
                using (var sf = new StringFormat())
                {
                    sf.Trimming = StringTrimming.EllipsisWord;
                    g.DrawString(errorText, F(11), b, new RectangleF(22, 298, DW - 44, 38), sf);
                }
            }
            else
            {
                DrawStr(g, "Например: example.com, host:8443 или https://example.com/page", F(10.5f), CMuted,
                        new RectangleF(22, 298, DW - 44, 32), StringAlignment.Near, StringAlignment.Near);
            }

            // Кнопки
            bool okHover = btnOk.Contains(mouse);
            FillRound(g, btnOk, MainForm.BtnRadius(btnOk), okHover ? CBtnOkHover : CBtnOk);
            DrawStr(g, "Добавить", F(12.5f, true), CBtnOkText, btnOk, StringAlignment.Center, StringAlignment.Center);

            bool cancelHover = btnCancel.Contains(mouse);
            FillRound(g, btnCancel, MainForm.BtnRadius(btnCancel), cancelHover ? CInsetHover : CInset);
            DrawStr(g, "Отмена", F(12.5f, true), cancelHover ? CInsetTextHover : CSub, btnCancel, StringAlignment.Center, StringAlignment.Center);

            // Тонкая обводка карточки в светлой теме.
            if (CCardBorder.A > 0)
                StrokeRound(g, new RectangleF(0.5f, 0.5f, DW - 1f, DH - 1f), MainForm.WindowCornerRadius - 0.5f, CCardBorder, 1f);
        }

        // ------------------------------------------------------------------
        // Ввод и валидация
        // ------------------------------------------------------------------

        void OnDialogMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            PointF p = new PointF(e.X / S, e.Y / S);
            if (closeRect.Contains(p)) { DialogResult = DialogResult.Cancel; return; }
            if (btnCancel.Contains(p)) { DialogResult = DialogResult.Cancel; return; }
            if (btnOk.Contains(p)) { TrySubmit(); return; }
            if (p.Y <= 76f)
            {
                ReleaseCapture();
                SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
            }
        }

        void OnDialogKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                DialogResult = DialogResult.Cancel;
            }
            else if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                TrySubmit();
            }
        }

        void SetError(string msg, int field, TextBox focus)
        {
            errorText = msg;
            errorField = field;
            foreach (Panel pp in new Panel[] { pnlHost, pnlName, pnlPath }) if (pp != null) pp.Invalidate();
            Invalidate();
            if (focus != null) focus.Focus();
        }

        void TrySubmit()
        {
            string host, path, name, error;
            int port, errorField;
            if (!TryParseInput(tbHost.Text, tbName.Text, tbPath.Text,
                    out host, out port, out path, out name, out error, out errorField))
            {
                TextBox focus = errorField == 2 ? tbPath : tbHost;
                SetError(error, errorField, focus);
                return;
            }

            ResultHost = host;
            ResultPort = port;
            ResultPath = path;
            ResultName = name;
            DialogResult = DialogResult.OK;
        }

        // Разбор и проверка полей «домен / название / путь» — общая для диалога
        // и встроенной панели добавления сервиса в главном окне.
        // При ошибке возвращает false, текст в error и индекс поля в errorField
        // (0 — адрес, 2 — путь).
        public static bool TryParseInput(string hostRaw, string nameRaw, string pathRaw,
            out string host, out int port, out string path, out string name,
            out string error, out int errorField)
        {
            host = null; port = 443; path = "/"; name = null;
            error = null; errorField = 0;

            string raw = (hostRaw ?? "").Trim();
            if (raw.Length == 0) { error = "Укажите домен, например example.com"; return false; }

            string s = raw;
            int scheme = s.IndexOf("://", StringComparison.Ordinal);
            if (scheme >= 0) s = s.Substring(scheme + 3);
            else if (s.StartsWith("//", StringComparison.Ordinal)) s = s.Substring(2);

            string hostPart = s, urlPath = "";
            int slash = s.IndexOf('/');
            if (slash >= 0) { hostPart = s.Substring(0, slash); urlPath = s.Substring(slash); }
            int qm = hostPart.IndexOfAny(new char[] { '?', '#' });
            if (qm >= 0) hostPart = hostPart.Substring(0, qm);
            hostPart = hostPart.Trim();

            int colon = hostPart.LastIndexOf(':');
            if (colon > 0 && hostPart.IndexOf(':') == colon)
            {
                string portStr = hostPart.Substring(colon + 1);
                int p;
                if (!int.TryParse(portStr, NumberStyles.None, CultureInfo.InvariantCulture, out p) || p < 1 || p > 65535)
                {
                    error = "Некорректный порт — укажите число от 1 до 65535.";
                    return false;
                }
                port = p;
                hostPart = hostPart.Substring(0, colon);
            }
            hostPart = hostPart.Trim().TrimEnd('.').ToLowerInvariant();
            if (hostPart.Length == 0) { error = "Укажите домен, например example.com"; return false; }

            // Кириллические домены переводим в punycode.
            try
            {
                bool ascii = true;
                foreach (char c in hostPart) if (c > 127) { ascii = false; break; }
                if (!ascii) hostPart = new IdnMapping().GetAscii(hostPart);
            }
            catch
            {
                error = "Некорректный домен: " + hostPart;
                return false;
            }
            if (hostPart.Length > 253 || !Regex.IsMatch(hostPart, "^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+$"))
            {
                error = "Некорректный домен. Пример: example.com или www.example.com";
                return false;
            }

            path = (pathRaw ?? "").Trim();
            if (path.Length == 0) path = urlPath.Length > 0 ? urlPath : "/";
            if (!path.StartsWith("/", StringComparison.Ordinal)) path = "/" + path;
            foreach (char c in path)
            {
                if (char.IsWhiteSpace(c) || c < 33)
                {
                    error = "Путь не должен содержать пробелы. Пример: / или /page";
                    errorField = 2;
                    return false;
                }
            }

            name = (nameRaw ?? "").Trim();
            if (name.Length == 0) name = hostPart;
            if (name.Length > 60) name = name.Substring(0, 60);

            host = hostPart;
            return true;
        }
    }
}
