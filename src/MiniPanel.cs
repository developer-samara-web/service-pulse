using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ServiceChecker
{
    // Мини-панель в правом нижнем углу: статусы VPN и Zapret, IP сервера и скорость получения.
    // Появляется при сворачивании главного окна, перетаскивается мышью, клик открывает окно.
    // Кнопок управления (отключения/остановки) в панели нет — только статусы.
    class MiniPanel : Form
    {
        public const int MW = 244, MH = 124;

        readonly MainForm owner;
        bool light;
        Color CBg, CBorder, CText, CSub, CMuted, CGreen, CRed, CSep, CMenuBg, CAccent, CCard;

        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        const int WM_NCLBUTTONDOWN = 0xA1, HTCAPTION = 2;

        float S = 1f;
        readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        Bitmap surface; // кадр панели для UpdateLayeredWindow (32bpp PArgb)

        bool placed;
        ContextMenuStrip menu;

        System.Windows.Forms.Timer timer;
        System.Windows.Forms.Timer waveTimer; // анимация волнистой заливки статусов
        float wavePhase;
        volatile bool probing;
        VpnStatus vpn = new VpnStatus();
        ZapretStatus zap = new ZapretStatus();
        string zapSig = "";

        bool leftDown, dragged;
        Point dragStart;

        readonly Stopwatch watch = new Stopwatch();
        bool prevVpnOn, havePrev;
        long prevRx, prevTx;
        double rxMbps, txMbps;

        public MiniPanel(MainForm ownerForm, bool lightTheme)
        {
            owner = ownerForm;
            light = lightTheme;
            ApplyPalette();

            Text = "Мини-панель";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = CBg;
            DoubleBuffered = true;
            Cursor = Cursors.SizeAll;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            using (Graphics g = CreateGraphics()) S = g.DpiX / 96f;
            ClientSize = new Size((int)Math.Round(MW * S), (int)Math.Round(MH * S));

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 1000;
            timer.Tick += delegate { RefreshZapretStatus(); TakeSample(false); };

            waveTimer = new System.Windows.Forms.Timer();
            waveTimer.Interval = 50;
            waveTimer.Tick += delegate
            {
                // Фаза волны зациклена по периоду синуса (2π/0.8).
                wavePhase = (wavePhase + 0.11f) % 7.8539816f;
                // Слоистое окно (UpdateLayeredWindow) не перерисовывается по Invalidate(),
                // поэтому кадр обновляется прямо из таймера анимации.
                if (Visible) RenderLayered();
            };

            MouseDown += OnPanelMouseDown;
            MouseMove += OnPanelMouseMove;
            MouseUp += OnPanelMouseUp;

            BuildMenu();
        }

        // Показ без активации: главное окно сворачивается, фокус остаётся у другого приложения.
        protected override bool ShowWithoutActivation { get { return true; } }

        // Панель рисуется с попиксельной прозрачностью (WS_EX_LAYERED +
        // UpdateLayeredWindow): фон полностью прозрачный, а скруглённые края
        // карточек получают плавное сглаживание без цветового «ореола»,
        // который давал TransparencyKey.
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Layered.WS_EX_LAYERED;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                // Системное скругление DWM отключаем, чтобы оно не подменяло наш радиус.
                int pref = 1; // DWMWCP_DONOTROUND
                DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int));
                int dark = light ? 0 : 1;
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                int noBorder = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
                DwmSetWindowAttribute(Handle, 34, ref noBorder, sizeof(int));
            }
            catch { }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (IsHandleCreated && WindowState == FormWindowState.Normal) RenderLayered();
        }

        void ApplyPalette()
        {
            if (light)
            {
                CBg = Color.White;
                CBorder = Color.FromArgb(18, 17, 41, 80);
                CText = Color.FromArgb(17, 41, 80);
                CSub = Color.FromArgb(59, 80, 112);
                CMuted = Color.FromArgb(148, 163, 184);
                CGreen = Color.FromArgb(22, 163, 112);
                CRed = Color.FromArgb(229, 57, 53);
                CSep = Color.FromArgb(226, 236, 249);
                CMenuBg = Color.White;
                CAccent = Color.FromArgb(69, 147, 248);
                CCard = Color.FromArgb(240, 246, 253);
            }
            else
            {
                CBg = Color.FromArgb(22, 24, 29);
                CBorder = Color.Transparent;
                CText = Color.FromArgb(244, 246, 249);
                CSub = Color.FromArgb(141, 147, 160);
                CMuted = Color.FromArgb(98, 104, 118);
                CGreen = Color.FromArgb(61, 220, 132);
                CRed = Color.FromArgb(255, 96, 92);
                CSep = Color.FromArgb(40, 44, 54);
                CMenuBg = Color.FromArgb(26, 29, 36);
                CAccent = Color.FromArgb(64, 132, 255);
                CCard = Color.FromArgb(31, 35, 44);
            }
        }

        // Тема меняется на лету из главного окна.
        public void ApplyTheme(bool lightTheme)
        {
            light = lightTheme;
            ApplyPalette();
            BackColor = CBg;
            try
            {
                if (IsHandleCreated)
                {
                    int dark = light ? 0 : 1;
                    DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                    int noBorder = unchecked((int)0xFFFFFFFE);
                    DwmSetWindowAttribute(Handle, 34, ref noBorder, sizeof(int));
                }
            }
            catch { }
            BuildMenu();
            if (Visible) RenderLayered();
        }

        public void ShowPanel()
        {
            if (!placed)
            {
                placed = true;
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                int margin = (int)Math.Round(16 * S);
                Location = new Point(wa.Right - Width - margin, wa.Bottom - Height - margin);
            }
            if (!Visible) Show();
            RefreshZapretStatus();
            RenderLayered();
        }

        // ------------------------------------------------------------------
        // Контекстное меню (правая кнопка мыши)
        // ------------------------------------------------------------------

        void BuildMenu()
        {
            ContextMenuStrip old = menu;
            menu = new ContextMenuStrip();
            menu.Renderer = new MainForm.AppMenuRenderer(light);
            menu.BackColor = CMenuBg;
            menu.ForeColor = CText;
            menu.ShowImageMargin = true;
            menu.Font = MainForm.MenuFont;

            var open = new ToolStripMenuItem("Открыть окно");
            open.Font = MainForm.MenuBoldFont;
            open.ForeColor = CText;
            open.Image = MainForm.MenuGlyph("\uE73F", CText);
            open.ImageScaling = ToolStripItemImageScaling.None;
            open.Click += delegate { if (owner != null) owner.RestoreFromTray(); };
            menu.Items.Add(open);

            var hide = new ToolStripMenuItem("Скрыть панель");
            hide.ForeColor = CText;
            hide.Image = MainForm.MenuGlyph("\uE921", CText);
            hide.ImageScaling = ToolStripItemImageScaling.None;
            hide.Click += delegate { Hide(); };
            menu.Items.Add(hide);

            menu.Items.Add(new ToolStripSeparator());

            var exit = new ToolStripMenuItem("Выход");
            exit.ForeColor = CText;
            exit.Image = MainForm.MenuGlyph("\uE8BB", CText);
            exit.ImageScaling = ToolStripItemImageScaling.None;
            exit.Click += delegate
            {
                if (owner == null) return;
                try { BeginInvoke((Action)owner.ExitApp); }
                catch { owner.ExitApp(); }
            };
            menu.Items.Add(exit);

            DisposeMenuLater(old);
        }

        void DisposeMenuLater(ContextMenuStrip m)
        {
            if (m == null) return;
            if (IsHandleCreated)
            {
                try { BeginInvoke((Action)delegate { try { m.Dispose(); } catch { } }); }
                catch { try { m.Dispose(); } catch { } }
            }
            else { try { m.Dispose(); } catch { } }
        }

        // ------------------------------------------------------------------
        // Ввод: перетаскивание, клик для открытия окна, меню по правой кнопке
        // ------------------------------------------------------------------

        void OnPanelMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                leftDown = false;
                dragged = false;
                if (menu != null) menu.Show(this, e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            leftDown = true;
            dragged = false;
            dragStart = PointToScreen(e.Location);
        }

        void OnPanelMouseMove(object sender, MouseEventArgs e)
        {
            if (!leftDown || dragged) return;
            Point p = PointToScreen(e.Location);
            int dx = Math.Abs(p.X - dragStart.X), dy = Math.Abs(p.Y - dragStart.Y);
            if (dx <= 3 && dy <= 3) return;
            leftDown = false;
            dragged = true;
            try
            {
                ReleaseCapture();
                SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
            }
            catch { }
        }

        void OnPanelMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            bool click = leftDown && !dragged;
            leftDown = false;
            dragged = false;
            if (click && owner != null) owner.RestoreFromTray();
        }

        // ------------------------------------------------------------------
        // Данные: статус VPN, статус Zapret, IP сервера и его доступность
        // ------------------------------------------------------------------

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible)
            {
                RefreshZapretStatus();
                TakeSample(true);
                timer.Stop();
                timer.Start();
                waveTimer.Stop();
                waveTimer.Start();
                RenderLayered();
            }
            else
            {
                timer.Stop();
                waveTimer.Stop();
            }
        }

        // Статус Zapret берётся из главного окна; панель перерисовывается только при изменении.
        // Вызывается таймером раз в секунду и главным окном при каждом событии Zapret.
        internal void RefreshZapretStatus()
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired)
            {
                try { BeginInvoke((Action)RefreshZapretStatus); } catch { }
                return;
            }
            ZapretStatus z = owner != null ? owner.ZapretSnapshot : null;
            if (z == null) z = new ZapretStatus();
            string sig = z.State + "|" + z.Step.ToString(CultureInfo.InvariantCulture) + "|" +
                z.Total.ToString(CultureInfo.InvariantCulture) + "|" + (z.Strategy ?? "") + "|" + (z.Message ?? "");
            bool changed = sig != zapSig;
            zap = z;
            zapSig = sig;
            if (changed && Visible) RenderLayered();
        }

        void TakeSample(bool initial)
        {
            if (probing) return;
            probing = true;
            System.Threading.Tasks.Task.Run(delegate
            {
                VpnStatus s = VpnProbe.Probe(owner != null ? owner.VpnIpSetting : null);
                bool vt;
                long rx, tx;
                bool ok = VpnProbe.ReadTraffic(out vt, out rx, out tx);
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        vpn = s;
                        if (ok)
                        {
                            double sec = watch.Elapsed.TotalSeconds;
                            if (initial || !havePrev || s.VpnOn != prevVpnOn || rx < prevRx || tx < prevTx || sec <= 0.05)
                            {
                                rxMbps = 0;
                                txMbps = 0;
                            }
                            else
                            {
                                rxMbps = (rx - prevRx) * 8.0 / sec / 1000000.0;
                                txMbps = (tx - prevTx) * 8.0 / sec / 1000000.0;
                            }
                            prevRx = rx;
                            prevTx = tx;
                            prevVpnOn = s.VpnOn;
                            havePrev = true;
                            watch.Restart();
                        }
                        else
                        {
                            rxMbps = 0;
                            txMbps = 0;
                            havePrev = false;
                            watch.Restart();
                        }
                        probing = false;
                        if (Visible) RenderLayered();
                    });
                }
                catch { probing = false; }
            });
        }

        static string FormatSpeed(double mbps)
        {
            if (double.IsNaN(mbps) || double.IsInfinity(mbps) || mbps < 0) mbps = 0;
            if (mbps >= 1.0) return mbps.ToString("0.0", CultureInfo.InvariantCulture) + " Мбит/с";
            double kbps = Math.Round(mbps * 1000.0);
            return kbps.ToString("0", CultureInfo.InvariantCulture) + " Кбит/с";
        }

        // Подпись, цвет и насыщенность статуса Zapret для строки панели.
        void ZapretState(out string text, out Color color, out bool strong)
        {
            string st = zap != null ? zap.State : ZapretStates.Off;
            if (st == ZapretStates.Active) { text = "активен"; color = CGreen; strong = true; return; }
            if (st == ZapretStates.Preparing) { text = "подготовка…"; color = CAccent; strong = true; return; }
            if (st == ZapretStates.Testing)
            {
                text = zap.Total > 0
                    ? "подбор " + zap.Step.ToString(CultureInfo.InvariantCulture) + " из " + zap.Total.ToString(CultureInfo.InvariantCulture)
                    : "подбор…";
                color = CAccent;
                strong = true;
                return;
            }
            if (st == ZapretStates.Failed) { text = "не найден"; color = CRed; strong = true; return; }
            text = "выключен";
            color = CMuted;
            strong = false;
        }

        // ------------------------------------------------------------------
        // Отрисовка
        // ------------------------------------------------------------------

        Font F(float px, bool semibold = false)
        {
            string fam = semibold ? "Segoe UI Semibold" : "Segoe UI";
            string key = fam + "|" + px.ToString("0.##", CultureInfo.InvariantCulture);
            Font f;
            if (!fonts.TryGetValue(key, out f))
            {
                try { f = new Font(fam, px, FontStyle.Regular, GraphicsUnit.Pixel); }
                catch { f = new Font("Segoe UI", px, FontStyle.Regular, GraphicsUnit.Pixel); }
                fonts[key] = f;
            }
            return f;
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

        // Единый радиус скругления всех карточек мини-панели.
        const float CardR = 12f;

        // Карточка статуса: точка-индикатор, название слева и состояние справа.
        // При fillFrac > 0 фон заливается слева направо волнистой границей
        // (анимация волны — как в блоке VPN главного окна).
        void DrawStatusCard(Graphics g, RectangleF card, float fillFrac, Color fillCol,
            Color dot, string name, string state, Color stateCol, bool strong)
        {
            using (GraphicsPath p = RoundRect(card, CardR))
            {
                using (var b = new SolidBrush(CCard)) g.FillPath(b, p);
                if (CBorder.A > 0)
                {
                    RectangleF edge = new RectangleF(card.X + 0.5f, card.Y + 0.5f, card.Width - 1f, card.Height - 1f);
                    using (GraphicsPath pe = RoundRect(edge, CardR - 0.5f))
                    using (var pen = new Pen(CBorder, 1f)) g.DrawPath(pen, pe);
                }
            }
            if (fillFrac > 0f) DrawWaveFill(g, card, fillFrac, fillCol);

            float cy = card.Y + card.Height / 2f;
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, card.X + 12f, cy - 3.5f, 7f, 7f);
            DrawStr(g, name, F(11.5f, true), CText,
                    new RectangleF(card.X + 24f, card.Y, 60f, card.Height));
            DrawStr(g, state, F(10.5f, strong), stateCol,
                    new RectangleF(card.X + 88f, card.Y, card.Right - card.X - 88f - 10f, card.Height),
                    StringAlignment.Far, StringAlignment.Center);
        }

        // Карточка VPN мини-панели: статус в первой строке, IP сервера —
        // второй строкой; фон — та же волнистая заливка по дням подписки.
        void DrawVpnMiniCard(Graphics g, RectangleF card, float fillFrac, Color fillCol)
        {
            using (GraphicsPath p = RoundRect(card, CardR))
            {
                using (var b = new SolidBrush(CCard)) g.FillPath(b, p);
                if (CBorder.A > 0)
                {
                    RectangleF edge = new RectangleF(card.X + 0.5f, card.Y + 0.5f, card.Width - 1f, card.Height - 1f);
                    using (GraphicsPath pe = RoundRect(edge, CardR - 0.5f))
                    using (var pen = new Pen(CBorder, 1f)) g.DrawPath(pen, pe);
                }
            }
            if (fillFrac > 0f) DrawWaveFill(g, card, fillFrac, fillCol);

            // Строка 1: точка, «VPN» и состояние справа.
            float cy = card.Y + 11f;
            Color dot = vpn.VpnOn ? CGreen : CMuted;
            Color stCol = vpn.VpnOn ? CGreen : CMuted;
            string st = vpn.VpnOn ? "включён" : "выключен";
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, card.X + 12f, cy - 3.5f, 7f, 7f);
            DrawStr(g, "VPN", F(11.5f, true), CText,
                    new RectangleF(card.X + 24f, card.Y + 1f, 60f, 20f));
            DrawStr(g, st, F(10.5f, vpn.VpnOn), stCol,
                    new RectangleF(card.X + 88f, card.Y + 1f, card.Right - card.X - 88f - 10f, 20f),
                    StringAlignment.Far, StringAlignment.Center);
            // Строка 2: IP сервера VPN.
            DrawStr(g, vpn.Ip != null ? vpn.Ip : "—", F(10f), CMuted,
                    new RectangleF(card.X + 24f, card.Y + 23f, card.Width - 34f, 15f));
        }

        // Волнистая заливка карточки статуса слева направо на долю frac;
        // правая граница — вертикальная синусоида, дрейфующая с wavePhase.
        void DrawWaveFill(Graphics g, RectangleF card, float frac, Color col)
        {
            if (frac <= 0f) return;
            float baseX = card.X + card.Width * frac;
            const float amp = 2.6f, k = 0.22f, step = 2.5f;
            float top = card.Y + 1f, bottom = card.Bottom - 1f;
            var wavePts = new List<PointF>();
            for (float y = top; y <= bottom; y += step)
                wavePts.Add(new PointF(baseX + amp * (float)Math.Sin(wavePhase * 0.8f + y * k), y));
            if (wavePts.Count < 2) return;
            using (var path = new GraphicsPath())
            {
                path.StartFigure();
                path.AddLine(card.X + 1f, top, wavePts[0].X, wavePts[0].Y);
                path.AddLines(wavePts.ToArray());
                PointF last = wavePts[wavePts.Count - 1];
                path.AddLine(last.X, last.Y, card.X + 1f, bottom);
                path.CloseFigure();
                using (GraphicsPath clip = RoundRect(card, CardR - 0.5f))
                {
                    GraphicsState st = g.Save();
                    g.SetClip(clip, CombineMode.Intersect);
                    using (var br = new SolidBrush(Color.FromArgb(light ? 34 : 40, col)))
                        g.FillPath(br, path);
                    g.Restore(st);
                }
            }
        }

        static Color LerpColor(Color a, Color b, float t)
        {
            if (t < 0) t = 0; if (t > 1) t = 1;
            return Color.FromArgb(
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        // Дней до окончания подписки VPN (vpn_until из services.json).
        int? VpnDaysLeft()
        {
            string s = owner != null ? owner.VpnUntilSetting : null;
            if (string.IsNullOrWhiteSpace(s)) return null;
            DateTime d;
            string v = s.Trim();
            string[] fmts = { "yyyy-MM-dd", "dd.MM.yyyy", "dd/MM/yyyy", "yyyy/MM/dd" };
            bool ok = DateTime.TryParseExact(v, fmts, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out d);
            if (!ok && !DateTime.TryParse(v, CultureInfo.CurrentCulture, DateTimeStyles.None, out d))
                return null;
            return (int)(d.Date - DateTime.Today).Days;
        }

        // Доля заливки и цвет карточки Zapret: во время подбора — прогресс
        // step/total, активен — полная зелёная заливка, иначе без заливки.
        void ZapretFill(out float frac, out Color col)
        {
            frac = 0f;
            col = CAccent;
            string st = zap != null ? zap.State : ZapretStates.Off;
            if (st == ZapretStates.Testing && zap.Total > 0)
            {
                frac = zap.Step / (float)zap.Total;
                if (frac > 1f) frac = 1f;
                col = CAccent;
            }
            else if (st == ZapretStates.Active) { frac = 1f; col = CGreen; }
            else if (st == ZapretStates.Preparing) { frac = 0.12f; col = CAccent; }
            else if (st == ZapretStates.Failed) { frac = 0.12f; col = CRed; }
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            RenderLayered();
        }

        // Рисует карточки панели в прозрачный 32-битный bitmap и отправляет кадр
        // в окно через UpdateLayeredWindow: фон панели прозрачный, а края карточек
        // сглаживаются альфа-каналом.
        void RenderLayered()
        {
            if (!IsHandleCreated || !Visible) return;
            if (WindowState != FormWindowState.Normal) return;
            int w = ClientSize.Width, h = ClientSize.Height;
            if (w <= 0 || h <= 0) return;
            if (surface == null || surface.Width != w || surface.Height != h)
            {
                if (surface != null) { try { surface.Dispose(); } catch { } }
                surface = Layered.NewSurface(w, h);
            }
            using (Graphics g = Graphics.FromImage(surface))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                g.Clear(Color.Transparent);
                g.ScaleTransform(S, S);

                // Три карточки статуса друг под другом с отступами; выключенные
                // VPN и Zapret не показываются, видимые сдвигаются вверх.
                // У VPN — волнистая заливка по остатку дней подписки (vpn_until),
                // у Zapret — прогресс подбора стратегий; волна анимируется.
                const float cardX = 16f, cardW = MW - 32f, gap = 6f;
                float y = 6f;

                if (vpn.VpnOn)
                {
                    int? days = VpnDaysLeft();
                    float vFrac = 0f;
                    Color vCol = CGreen;
                    if (days.HasValue)
                    {
                        int d = days.Value;
                        vFrac = d <= 0 ? 0.05f : (d >= 30 ? 1f : d / 30f);
                        vCol = LerpColor(CGreen, CRed, 1f - vFrac);
                    }
                    DrawVpnMiniCard(g, new RectangleF(cardX, y, cardW, 42), vFrac, vCol);
                    y += 42f + gap;
                }

                if (zap != null && zap.State != ZapretStates.Off)
                {
                    string zText;
                    Color zCol;
                    bool zStrong;
                    ZapretState(out zText, out zCol, out zStrong);
                    float zFrac;
                    Color zFill;
                    ZapretFill(out zFrac, out zFill);
                    DrawStatusCard(g, new RectangleF(cardX, y, cardW, 28), zFrac, zFill,
                        zCol, "Zapret", zText, zCol, zStrong);
                    y += 28f + gap;
                }

                DrawStatusCard(g, new RectangleF(cardX, y, cardW, 28), 0f, CAccent,
                    CAccent, "Скорость", "↓ " + FormatSpeed(rxMbps), CText, true);
            }
            Layered.Present(Handle, surface);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { timer.Stop(); timer.Dispose(); } catch { }
                try { waveTimer.Stop(); waveTimer.Dispose(); } catch { }
                if (menu != null) { try { menu.Dispose(); } catch { } menu = null; }
                if (surface != null) { try { surface.Dispose(); } catch { } surface = null; }
                try
                {
                    foreach (Font f in fonts.Values) f.Dispose();
                    fonts.Clear();
                }
                catch { }
            }
            base.Dispose(disposing);
        }
    }
}
