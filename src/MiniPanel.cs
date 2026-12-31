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
        public const int MW = 132, MH = 98;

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

        // Наведение на карточки статусов: при hover поверх иконки появляется
        // кнопка включения/отключения VPN или Zapret. Прямоугольники хранятся
        // в логических координатах и обновляются при каждой отрисовке.
        bool hoverVpn, hoverZap;
        RectangleF vpnCardRectL, zapCardRectL;
        RectangleF vpnBtnRectL, zapBtnRectL;

        // Полупрозрачность панели: 0.55 в обычном состоянии, 1.0 при наведении.
        bool hoverTarget;
        float opacity = 0.55f;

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
                // Плавный переход прозрачности к цели (наведение мыши).
                float target = hoverTarget ? 1f : 0.55f;
                opacity += (target - opacity) * 0.22f;
                if (Math.Abs(target - opacity) < 0.005f) opacity = target;
                // Слоистое окно (UpdateLayeredWindow) не перерисовывается по Invalidate(),
                // поэтому кадр обновляется прямо из таймера анимации.
                if (Visible) RenderLayered();
            };

            MouseEnter += delegate { hoverTarget = true; };
            MouseLeave += delegate
            {
                hoverTarget = false;
                hoverVpn = hoverZap = false;
                Cursor = Cursors.SizeAll;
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
                CBorder = Color.FromArgb(30, 17, 41, 80);
                CText = Color.FromArgb(17, 41, 80);
                CSub = Color.FromArgb(59, 80, 112);
                CMuted = Color.FromArgb(122, 144, 172);
                CGreen = Color.FromArgb(22, 163, 112);
                CRed = Color.FromArgb(229, 57, 53);
                CSep = Color.FromArgb(226, 236, 249);
                CMenuBg = Color.White;
                CAccent = Color.FromArgb(47, 128, 237);
                CCard = Color.FromArgb(244, 248, 253);
            }
            else
            {
                // Тёмная тема в стиле референса: глубокий тёмно-синий, карточки
                // с тонкой синеватой обводкой.
                CBg = Color.FromArgb(15, 27, 46);
                CBorder = Color.FromArgb(30, 46, 71);
                CText = Color.FromArgb(237, 243, 250);
                CSub = Color.FromArgb(167, 182, 204);
                CMuted = Color.FromArgb(117, 133, 158);
                CGreen = Color.FromArgb(61, 214, 140);
                CRed = Color.FromArgb(255, 107, 102);
                CSep = Color.FromArgb(34, 50, 77);
                CMenuBg = Color.FromArgb(14, 26, 44);
                CAccent = Color.FromArgb(47, 128, 237);
                CCard = Color.FromArgb(15, 27, 46);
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

        // Наведение на карточки статусов: запоминает, над какой карточкой
        // курсор, и перерисовывает панель, когда набор изменился.
        void UpdateHover(Point clientPt)
        {
            PointF lp = new PointF(clientPt.X / S, clientPt.Y / S);
            bool hv = vpnCardRectL.Contains(lp);
            bool hz = zapCardRectL.Contains(lp);
            bool overBtn = (hv && vpnBtnRectL.Contains(lp)) || (hz && zapBtnRectL.Contains(lp));
            Cursor = overBtn ? Cursors.Hand : Cursors.SizeAll;
            if (hv != hoverVpn || hz != hoverZap)
            {
                hoverVpn = hv;
                hoverZap = hz;
                if (Visible) RenderLayered();
            }
        }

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
            UpdateHover(e.Location);
            leftDown = true;
            dragged = false;
            dragStart = PointToScreen(e.Location);
        }

        void OnPanelMouseMove(object sender, MouseEventArgs e)
        {
            UpdateHover(e.Location);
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
            if (!click || owner == null) return;
            // Клик по кнопке на карточке — действие, остальное — открыть окно.
            PointF lp = new PointF(e.X / S, e.Y / S);
            if (hoverVpn && vpnBtnRectL.Contains(lp)) owner.ToggleVpnMini();
            else if (hoverZap && zapBtnRectL.Contains(lp)) owner.ToggleZapretMini();
            else owner.RestoreFromTray();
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

        // Короткая подпись состояния Zapret для узкой карточки мини-панели.
        void ZapretStateShort(out string text, out Color color)
        {
            string st = zap != null ? zap.State : ZapretStates.Off;
            if (st == ZapretStates.Active) { text = "активен"; color = CGreen; return; }
            if (st == ZapretStates.Preparing) { text = "подготовка"; color = CAccent; return; }
            if (st == ZapretStates.Testing)
            {
                text = zap.Total > 0
                    ? zap.Step.ToString(CultureInfo.InvariantCulture) + "/" + zap.Total.ToString(CultureInfo.InvariantCulture)
                    : "подбор…";
                color = CAccent;
                return;
            }
            if (st == ZapretStates.Failed) { text = "ошибка"; color = CRed; return; }
            text = "выключен";
            color = CMuted;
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

        // Единый радиус скругления карточек статусов; у карточки скорости
        // («Скорость») радиус меньше — она ниже и уже.
        const float CardR = 10f;
        const float SpeedCardR = 6f;

        // Глиф Segoe MDL2 Assets, отцентрированный по видимым границам глифа
        // (как DrawGlyph в главном окне).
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
                DrawStr(g, glyph, F(px), c, r, StringAlignment.Center, StringAlignment.Center);
            }
        }

        // Фон карточки статуса: подложка, волнистая заливка, тонировка при
        // наведении (hoverTint) и обводка — именно в таком порядке: заливки
        // полупрозрачные и не должны перекрывать/«съедать» тонкую обводку.
        void DrawMiniCardBg(Graphics g, RectangleF card, float fillFrac, Color fillCol,
            float radius, Color hoverTint)
        {
            float r = radius > 0f ? radius : CardR;
            using (GraphicsPath p = RoundRect(card, r))
                using (var b = new SolidBrush(CCard)) g.FillPath(b, p);
            if (fillFrac > 0f)
                DrawWaveFill(g, card, fillFrac, fillCol, r);
            if (hoverTint.A > 0)
                using (GraphicsPath pt = RoundRect(card, r))
                    using (var bt = new SolidBrush(hoverTint)) g.FillPath(bt, pt);
            if (CBorder.A > 0)
            {
                RectangleF edge = new RectangleF(card.X + 0.5f, card.Y + 0.5f, card.Width - 1f, card.Height - 1f);
                using (GraphicsPath pe = RoundRect(edge, r - 0.5f))
                using (var pen = new Pen(CBorder, 1f)) g.DrawPath(pen, pe);
            }
        }

        // Плитка-иконка по центру карточки — как в блоках главного окна.
        void DrawIconTile(Graphics g, RectangleF card, string glyph, Color col)
        {
            const float ts = 22f;
            RectangleF tile = new RectangleF(card.X + (card.Width - ts) / 2f,
                card.Y + (card.Height - ts) / 2f, ts, ts);
            using (GraphicsPath p = RoundRect(tile, 6f))
                using (var b = new SolidBrush(Color.FromArgb(light ? 26 : 36, col)))
                    g.FillPath(b, p);
            using (GraphicsPath pe = RoundRect(new RectangleF(tile.X + 0.5f, tile.Y + 0.5f, ts - 1f, ts - 1f), 5.5f))
                using (var pen = new Pen(Color.FromArgb(light ? 46 : 62, col), 1f))
                    g.DrawPath(pen, pe);
            DrawGlyph(g, glyph, 12f, col, tile);
        }

        // Карточка статуса: иконка по центру на фоне с волнистой заливкой.
        // При наведении (actGlyph != null) вместо плитки с иконкой статуса
        // показывается крупный глиф действия, а карточка тонируется цветом
        // действия (hoverTint — приглушённая заливка на весь фон карточки).
        void DrawStatusCard(Graphics g, RectangleF card, float fillFrac, Color fillCol,
            string glyph, Color iconCol, Color hoverTint, string actGlyph, Color actCol)
        {
            DrawMiniCardBg(g, card, fillFrac, fillCol, -1f, hoverTint);
            if (actGlyph != null)
                DrawGlyph(g, actGlyph, 17f, actCol, ActionZone(card));
            else
                DrawIconTile(g, card, glyph, iconCol);
        }

        // Центральная зона действия на карточке статуса (~38×38): клик по ней
        // выполняет действие, клик по остальной части карточки открывает окно.
        RectangleF ActionZone(RectangleF card)
        {
            const float sz = 30f;
            return new RectangleF(card.X + (card.Width - sz) / 2f,
                card.Y + (card.Height - sz) / 2f, sz, sz);
        }

        // Приглушённые тонировки карточки при наведении: полупрозрачные,
        // чтобы не кричать поверх статуса. Красный — «выключить»,
        // синий — «включить», янтарный — «стоп», серый — «занято».
        Color TintRed()   { return light ? Color.FromArgb(46, 229, 57, 53)  : Color.FromArgb(52, 255, 107, 102); }
        Color TintBlue()  { return light ? Color.FromArgb(44, 47, 128, 237) : Color.FromArgb(48, 74, 150, 255); }
        Color TintAmber() { return light ? Color.FromArgb(46, 217, 119, 6)  : Color.FromArgb(50, 245, 166, 35); }
        Color TintGray()  { return light ? Color.FromArgb(42, 122, 144, 172): Color.FromArgb(46, 122, 144, 172); }

        // Действие карточки VPN при наведении: глиф + цвет иконки + тонировка.
        // Включён → красная подложка (клик выключает), выключен → синяя
        // (клик включает). Во время переключения — серая, действие недоступно.
        string VpnAction(out Color iconCol, out Color tint)
        {
            iconCol = CAccent; tint = Color.Transparent;
            VpnControlTarget ctl = vpn != null ? vpn.Control : null;
            if (ctl == null || ctl.Kind == 0) return null;
            if (owner != null && owner.VpnBusyMini)
            {
                iconCol = CMuted; tint = TintGray();
                return "\uE7E8";
            }
            if (ctl.On) { iconCol = CRed; tint = TintRed(); }
            else { iconCol = CAccent; tint = TintBlue(); }
            return "\uE7E8";
        }

        // Действие карточки Zapret: активен → красная подложка (стоп),
        // выключен → синяя (включить), подбор → янтарная (отмена),
        // ошибка → синяя с «обновить» (повторить подбор).
        string ZapretAction(out Color iconCol, out Color tint)
        {
            iconCol = CAccent; tint = Color.Transparent;
            string st = zap != null ? zap.State : ZapretStates.Off;
            bool busy = zap != null && (zap.Busy || st == ZapretStates.Preparing || st == ZapretStates.Testing);
            if (busy)
            {
                iconCol = light ? Color.FromArgb(217, 119, 6) : Color.FromArgb(245, 166, 35);
                tint = TintAmber();
                return "\uE71A";
            }
            if (st == ZapretStates.Active) { iconCol = CRed; tint = TintRed(); return "\uE7E8"; }
            if (st == ZapretStates.Failed) { iconCol = CAccent; tint = TintBlue(); return "\uE72C"; }
            tint = TintBlue();
            return "\uE7E8";
        }

        SizeF MeasureX(Graphics g, string s, Font f)
        {
            using (var sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.FormatFlags = StringFormatFlags.NoWrap;
                return g.MeasureString(s, f, 4096, sf);
            }
        }

        // Карточка скорости: только значение без подписей, по центру; стрелка
        // в акцентном синем, число — белым. Радиус скругления заметно меньше,
        // чем у карточек статусов (карточка ниже и уже).
        void DrawSpeedCard(Graphics g, RectangleF card)
        {
            DrawMiniCardBg(g, card, 0f, CAccent, SpeedCardR, Color.Transparent);
            Font f = F(10.5f, true);
            string arrow = "↓ ";
            string val = FormatSpeed(rxMbps);
            float aw = MeasureX(g, arrow, f).Width;
            float vw = MeasureX(g, val, f).Width;
            float x0 = card.X + (card.Width - (aw + vw)) / 2f;
            DrawStr(g, arrow, f, CAccent, new RectangleF(x0, card.Y, aw + 4f, card.Height),
                    StringAlignment.Near, StringAlignment.Center);
            DrawStr(g, val, f, CText, new RectangleF(x0 + aw, card.Y, vw + 6f, card.Height),
                    StringAlignment.Near, StringAlignment.Center);
        }

        // Волнистая заливка карточки статуса слева направо на долю frac;
        // правая граница — вертикальная синусоида, дрейфующая с wavePhase.
        void DrawWaveFill(Graphics g, RectangleF card, float frac, Color col, float radius)
        {
            if (frac <= 0f) return;
            if (frac > 1f) frac = 1f;
            float r = Math.Max(1f, radius);
            if (frac >= 0.999f)
            {
                using (GraphicsPath full = RoundRect(card, r))
                using (var fb = new SolidBrush(Color.FromArgb(light ? 30 : 40, col)))
                    g.FillPath(fb, full);
                return;
            }
            float baseX = card.X + card.Width * frac;
            const float amp = 2.6f, k = 0.22f, step = 2.5f;
            float minX = card.X + r + 0.5f;
            float maxX = card.Right - 1.5f;
            var wavePts = new List<PointF>();
            for (float y = card.Y; y < card.Bottom; y += step)
            {
                float x = baseX + amp * (float)Math.Sin(wavePhase * 0.8f + y * k);
                if (x < minX) x = minX;
                if (x > maxX) x = maxX;
                wavePts.Add(new PointF(x, y));
            }
            float bx = baseX + amp * (float)Math.Sin(wavePhase * 0.8f + card.Bottom * k);
            if (bx < minX) bx = minX;
            if (bx > maxX) bx = maxX;
            wavePts.Add(new PointF(bx, card.Bottom));
            if (wavePts.Count < 2) return;
            // Точный контур: дуга верхнего левого угла → волна → дуга
            // нижнего левого угла. Без SetClip — углы остаются гладкими.
            using (var path = new GraphicsPath())
            {
                float d = r * 2f;
                path.AddArc(card.X, card.Y, d, d, 180, 90);
                path.AddLine(card.X + r, card.Y, wavePts[0].X, wavePts[0].Y);
                path.AddLines(wavePts.ToArray());
                PointF last = wavePts[wavePts.Count - 1];
                path.AddLine(last.X, card.Bottom, card.X + r, card.Bottom);
                path.AddArc(card.X, card.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                using (var br = new SolidBrush(Color.FromArgb(light ? 30 : 40, col)))
                    g.FillPath(br, path);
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
        // (В мини-панели заливка у Zapret отключена.)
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
        }        protected override void OnPaintBackground(PaintEventArgs e) { }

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
                g.PixelOffsetMode = PixelOffsetMode.Default;
                // Слоистое окно композитит альфу без субпиксельного ClearType,
                // поэтому на мини-панели используем чёткий монохромный грид-фит.
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                g.ScaleTransform(S, S);

                // Компактная раскладка: вверху карточки статусов VPN и Zapret
                // рядом (или одна во всю ширину, если вторая выключена),
                // внизу — карточка скорости без подписей.
                // У VPN — волнистая заливка по дням подписки (vpn_until),
                // у Zapret — прогресс подбора стратегий; волна анимируется.
                const float m = 8f, gap = 6f;
                float topW = MW - m * 2f;
                float y = m;

                // Карточки видны и в выключенном состоянии — иначе кнопки
                // включения на них было бы не достать.
                VpnControlTarget vpnCtl = vpn != null ? vpn.Control : null;
                bool showVpn = vpn.VpnOn || (vpnCtl != null && vpnCtl.Kind != 0);
                bool showZap = true;
                // Карточка скрылась, пока курсор был над ней — сбрасываем hover,
                // иначе её кнопка останется «залипшей» до следующего движения мыши.
                if (!showVpn) hoverVpn = false;
                if (!showZap) hoverZap = false;
                int nTop = (showVpn ? 1 : 0) + (showZap ? 1 : 0);
                // Ширина ряда карточек статусов — ей же подгоняется карточка скорости.
                const float ch = 45f;
                float rowW = nTop * ch + Math.Max(0, nTop - 1) * gap;
                vpnCardRectL = zapCardRectL = vpnBtnRectL = zapBtnRectL = RectangleF.Empty;
                if (nTop > 0)
                {
                    // Карточки статусов — квадратные 45×45, ряд центрируется.
                    float x = m + (topW - rowW) / 2f;
                    if (showVpn)
                    {
                        int? days = VpnDaysLeft();
                        float vFrac = 0f;
                        // VPN в мини-панели — в акцентном синем, без зелёного и красного.
                        Color vCol = light ? CAccent : Color.FromArgb(74, 150, 255);
                        if (days.HasValue)
                        {
                            int d = days.Value;
                            vFrac = d <= 0 ? 0.05f : (d >= 30 ? 1f : d / 30f);
                        }
                        RectangleF vpnCard = new RectangleF(x, y, ch, ch);
                        vpnCardRectL = vpnCard;
                        // При наведении — тонировка и глиф действия.
                        Color vTint = Color.Transparent, vActCol = CMuted;
                        string vAct = hoverVpn ? VpnAction(out vActCol, out vTint) : null;
                        // Горизонтальная волна: точный скруглённый контур без клипа.
                        DrawStatusCard(g, vpnCard, vFrac, vCol,
                            "\uEA18", CAccent, vTint, vAct, vActCol);
                        if (vAct != null) vpnBtnRectL = ActionZone(vpnCard);
                        x += ch + gap;
                    }
                    if (showZap)
                    {
                        string zText;
                        Color zCol;
                        ZapretStateShort(out zText, out zCol);
                        // У Zapret заливка отключена — только иконка на подложке.
                        RectangleF zapCard = new RectangleF(x, y, ch, ch);
                        zapCardRectL = zapCard;
                        Color zTint = Color.Transparent, zActCol = CMuted;
                        string zAct = hoverZap ? ZapretAction(out zActCol, out zTint) : null;
                        DrawStatusCard(g, zapCard, 0f, zCol,
                            "\uE945", zCol, zTint, zAct, zActCol);
                        if (zAct != null) zapBtnRectL = ActionZone(zapCard);
                    }
                    y += ch + gap;
                }

                // Карточка скорости — той же ширины, что и ряд карточек статусов.
                float spW = nTop > 0 ? rowW : topW;
                DrawSpeedCard(g, new RectangleF(m + (topW - spW) / 2f, y, spW, 30));
            }
            Layered.Present(Handle, surface, (byte)Math.Round(opacity * 255f));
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
