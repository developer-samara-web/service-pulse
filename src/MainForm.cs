using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ServiceChecker
{
    partial class MainForm : Form
    {
        // Логическая сетка (масштабируется под DPI системы).
        public const int W = 420, H = 640;
        public const int CardX = 14, CardW = W - 28;
        public const int CardGap = 8;
        // Два одинаковых блока сверху: VPN и Zapret (одна высота и вёрстка).
        // Верхний отступ шапки (14 px) совпадает с боковыми полями карточек (CardX).
        public const int VpnY = 50, VpnH = 64;
        public const int ZapretY = VpnY + VpnH + CardGap, ZapretH = 64; // 122
        // Разделительные линии: под блоками VPN/Zapret и под строкой фильтров.
        // Промежутки симметричны: 10 px с каждой стороны каждой линии.
        public const int SepY = ZapretY + ZapretH + 10; // 196
        // Строка под блоками, вне карточек: фильтры «Все / Доступны / Проблемы», обновить и настройки.
        public const int ToolbarY = SepY + 10, ToolbarH = 32; // 206
        public const int Sep2Y = ToolbarY + ToolbarH + 10; // 248
        public const int ListY = Sep2Y + 10; // 258
        public const int ListBottomMargin = 14;
        // Шапка карточки «Мои сервисы» и отступы компактного списка.
        public const int ListHeaderH = 50, ListBottomPad = 12;
        public const int RowH = 56, RowGap = 6;

        // Палитра: тёмная (референс — глубокий тёмно-синий фон, карточки с тонкой
        // обводкой, синий акцент) и светлая в том же стиле.
        bool light;
        Color CBg { get { return light ? Color.FromArgb(245, 248, 253) : Color.FromArgb(10, 18, 32); } }
        Color CBgTop { get { return light ? Color.White : Color.FromArgb(13, 24, 42); } }
        Color CBgBottom { get { return light ? Color.FromArgb(243, 247, 253) : Color.FromArgb(8, 15, 27); } }
        Color CCard { get { return light ? Color.White : Color.FromArgb(15, 27, 46); } }
        Color CCardHover { get { return light ? Color.FromArgb(244, 248, 253) : Color.FromArgb(20, 35, 58); } }
        Color CCardBorder { get { return light ? Color.FromArgb(22, 17, 41, 80) : Color.FromArgb(30, 46, 71); } }
        Color CRow { get { return light ? Color.FromArgb(247, 250, 255) : Color.FromArgb(16, 30, 51); } }
        Color CRowHover { get { return light ? Color.FromArgb(237, 244, 254) : Color.FromArgb(22, 39, 64); } }
        Color CRowBorder { get { return light ? Color.FromArgb(26, 17, 41, 80) : Color.FromArgb(35, 52, 80); } }
        Color CInset { get { return light ? Color.FromArgb(238, 244, 251) : Color.FromArgb(11, 22, 39); } }
        Color CInsetHover { get { return light ? Color.FromArgb(224, 235, 248) : Color.FromArgb(19, 35, 58); } }
        Color CInsetText { get { return light ? Color.FromArgb(17, 41, 80) : Color.FromArgb(234, 240, 248); } }
        Color CInsetTextHover { get { return light ? Color.FromArgb(47, 128, 237) : Color.White; } }
        Color CCardInset { get { return light ? Color.FromArgb(245, 249, 254) : Color.FromArgb(12, 24, 41); } }
        Color CFieldBg { get { return light ? Color.White : Color.FromArgb(10, 20, 35); } }
        Color CFieldBorder { get { return light ? Color.FromArgb(213, 225, 239) : Color.FromArgb(38, 57, 87); } }
        Color CText { get { return light ? Color.FromArgb(17, 41, 80) : Color.FromArgb(237, 243, 250); } }
        Color CSub { get { return light ? Color.FromArgb(59, 80, 112) : Color.FromArgb(167, 182, 204); } }
        Color CMuted { get { return light ? Color.FromArgb(122, 144, 172) : Color.FromArgb(117, 133, 158); } }
        Color CPlaceholder { get { return light ? Color.FromArgb(148, 163, 184) : Color.FromArgb(110, 127, 152); } }
        Color CBodyText { get { return light ? Color.FromArgb(59, 80, 112) : Color.FromArgb(196, 208, 224); } }
        Color CGreen { get { return light ? Color.FromArgb(22, 163, 112) : Color.FromArgb(61, 214, 140); } }
        Color CRed { get { return light ? Color.FromArgb(229, 57, 53) : Color.FromArgb(255, 107, 102); } }
        Color CAmber { get { return light ? Color.FromArgb(217, 119, 6) : Color.FromArgb(245, 166, 35); } }
        Color CPurple { get { return light ? Color.FromArgb(124, 92, 255) : Color.FromArgb(167, 139, 250); } }
        Color CAccent { get { return Color.FromArgb(47, 128, 237); } }
        Color CAccentHover { get { return light ? Color.FromArgb(31, 111, 220) : Color.FromArgb(74, 147, 245); } }
        Color CAccentText { get { return light ? Color.FromArgb(47, 128, 237) : Color.FromArgb(74, 150, 255); } }
        Color CPillActiveBg { get { return CAccent; } }
        Color CPillActiveText { get { return Color.White; } }
        Color CScrollTrack { get { return light ? Color.FromArgb(232, 239, 247) : Color.FromArgb(20, 32, 51); } }
        Color CScrollThumb { get { return light ? Color.FromArgb(185, 202, 223) : Color.FromArgb(44, 66, 98); } }
        Color CMiniPlaceholder { get { return light ? Color.FromArgb(226, 234, 246) : Color.FromArgb(28, 44, 69); } }
        Color CMiniProblem { get { return light ? Color.FromArgb(250, 214, 214) : Color.FromArgb(74, 43, 51); } }
        Color CMiniPending { get { return light ? Color.FromArgb(190, 204, 224) : Color.FromArgb(120, 205, 211, 224); } }
        Color CMiniOk { get { return light ? Color.FromArgb(170, 69, 147, 248) : Color.FromArgb(235, 76, 141, 255); } }
        Color CMenuBg { get { return light ? Color.White : Color.FromArgb(14, 26, 44); } }
        Color CMenuLine { get { return light ? Color.FromArgb(220, 230, 243) : Color.FromArgb(34, 50, 77); } }
        Color CMenuHover { get { return light ? Color.FromArgb(238, 244, 252) : Color.FromArgb(23, 40, 65); } }
        Color CTrayBg { get { return light ? Color.FromArgb(17, 41, 80) : Color.FromArgb(14, 26, 44); } }

        static bool IsLightTheme(string theme)
        {
            return string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase);
        }

        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("user32.dll")] static extern bool SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool redraw);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObj);
        const int WM_NCLBUTTONDOWN = 0xA1, HTCAPTION = 2;
        const int WS_CLIPCHILDREN = 0x02000000;
        public const float UiRadius = 12f; // единый радиус скругления панелей, карточек и полей (кнопки — пропорционально меньше)
        public const float WindowCornerRadius = 14f; // радиус скругления углов окна (fallback без DWM)
        bool dwmRound;
        public const int MinAutoIntervalSec = 5;

        class Clickable
        {
            public RectangleF Rect;
            public Action Action;
        }

        Config cfg;
        Target[] targets;
        readonly Dictionary<string, CheckResult> results = new Dictionary<string, CheckResult>();
        readonly Dictionary<string, List<double>> history = new Dictionary<string, List<double>>();
        readonly Dictionary<string, string> prevVerdicts = new Dictionary<string, string>(); // вердикты прошлой завершённой проверки
        readonly List<Clickable> clickables = new List<Clickable>();
        RectangleF listViewport;

        // Разметка строк списка (обычные и раскрытые строки разной высоты);
        // пересчитывается при каждой отрисовке, используется для попадания кликом и прокрутки.
        struct ListRowLayout { public Target Target; public float Top; public float Height; }
        readonly List<ListRowLayout> rowLayout = new List<ListRowLayout>();
        float listContentH;

        readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        float S = 1f;
        int caretBlinkStart;         // фаза мигания каретки в полях ввода

        bool running;
        int done;
        DateTime? finishedAt;
        System.Windows.Forms.Timer animTimer;
        float spinAngle;
        float wavePhase;   // фаза «плавающей» волнистой границы блока VPN
        float scroll;
        string filter = "all";
        string expandedId; // id сервиса, у которого в списке раскрыта панель подробностей
        bool scrollToExpanded; // после раскрытия прокрутить строку в видимую область
        // Анимация раскрытия/сворачивания панели подробностей: panelT —
        // прогресс 0..1, panelAnimId — строка, panelClosing — направление.
        float panelT = 1f;
        string panelAnimId;
        bool panelClosing;

        // Мгновенно сбрасывает раскрытую строку вместе с состоянием анимации.
        void ClearExpanded()
        {
            expandedId = null;
            panelAnimId = null;
            panelClosing = false;
            panelT = 1f;
        }
        PointF mouse = new PointF(-1, -1);
        bool pinOnTop;
        ContextMenuStrip menu;
        ContextMenuStrip trayMenu;
        MiniPanel mini;

        // Глифы иконок меню (Segoe MDL2 Assets) — кэшируются, цвет задаётся при создании.
        static readonly Dictionary<string, Image> menuGlyphs = new Dictionary<string, Image>();
        public static readonly Font MenuFont = new Font("Segoe UI", 9f);
        public static readonly Font MenuBoldFont = new Font("Segoe UI", 9f, FontStyle.Bold);

        NotifyIcon notify;
        System.Windows.Forms.Timer autoTimer;
        System.Windows.Forms.Timer vpnTimer;
        volatile bool vpnProbing;
        int vpnProbeSeq;            // поколение зонда: устаревшие результаты отбрасываются
        VpnStatus vpn = new VpnStatus();
        bool vpnBusy;               // идёт переключение VPN (служба/адаптер/клиент)
        RectangleF vpnPillRect = RectangleF.Empty; // кнопка-пилюля VPN из последней отрисовки

        // Страница «Настройки» внутри карточки «Мои сервисы» — дата подписки VPN.
        bool showSettings;
        string untilText = "";      // дата окончания подписки VPN (yyyy-MM-dd), выбор — календарём
        string setErrorText = "";
        string setSavedHint = "";

        // Страница «Новый сервис» внутри карточки «Мои сервисы» — занимает
        // место списка вместо отдельного диалога.
        bool addServiceOpen;
        TextBox addHostEdit, addNameEdit, addPathEdit;
        Label addHostPh, addNamePh, addPathPh;
        int addFocusField = -1;      // индекс поля в фокусе (0 — адрес, 1 — имя, 2 — путь)
        string addErrorText = "";
        int addErrorField = -1;
        ZapretManager zapret;
        string lastZapretMenuState = ZapretStates.Off;
        bool zapretRefreshPending;
        bool exiting;
        bool trayHintShown;
        bool updatePromptShown;   // авто-проверка обновлений уже предлагала установку
        bool autostartOn;         // переключатель «Автозапуск» на странице настроек
        int settingsTab;          // вкладка настроек: 0 — Общие, 1 — VPN, 2 — Zapret, 3 — Обновления
        int updState;             // 0 — не проверялось, 1 — проверка, 2 — актуально, 3 — доступно, 4 — ошибка
        UpdateCheck.Info updInfo;
        Bitmap appIconBmp;        // иконка приложения для вкладки «Обновления»
        float setScroll;          // вертикальная прокрутка вкладки «Обходы»
        float stratScroll;        // прокрутка внутри списка стратегий
        float stratListViewH;     // видимая высота списка стратегий
        RectangleF stratListRect; // rect списка стратегий (координаты вьюпорта)
        DateTime calMonth;        // отображаемый месяц календаря
        string stratPending;      // выбранная в селекте стратегия до «Сохранить» (null — не менялась)
        string editingId;         // id сервиса, у которого открыта форма редактирования
        TextBox editNameEdit, editHostEdit;
        Label editNamePh, editHostPh;

        public MainForm(Config config)
        {
            cfg = config;
            light = IsLightTheme(cfg.Settings.Theme);
            targets = cfg.Targets.ToArray();

            Text = Program.AppName;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            BackColor = CBg;
            DoubleBuffered = true;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            S = GetScale();
            ClientSize = new Size((int)Math.Round(W * S), (int)Math.Round(H * S));

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            zapret = new ZapretManager(PersistZapretSettings);
            zapret.Changed += OnZapretChanged;

            BuildMenu();
            BuildTray();

            animTimer = new System.Windows.Forms.Timer();
            animTimer.Interval = 45;
            animTimer.Tick += delegate
            {
                // Фаза волны зациклена: sin(wavePhase*0.8+…) имеет период
                // 2π/0.8 по wavePhase — зацикливаем, чтобы не копить погрешность float.
                wavePhase = (wavePhase + 0.11f) % 7.8539816f;
                if (running) spinAngle = (spinAngle + 14f) % 360f;
                // Анимация раскрытия панели подробностей (~30 кадров, плавно).
                if (panelAnimId != null && expandedId == panelAnimId)
                {
                    float target = panelClosing ? 0f : 1f;
                    panelT += (target - panelT) * 0.18f;
                    if (Math.Abs(target - panelT) < 0.008f)
                    {
                        panelT = target;
                        if (panelClosing) { ClearExpanded(); panelT = 1f; }
                        panelAnimId = null;
                    }
                }
                // Обычное окно (не слоистое): Invalidate вызывает WM_PAINT и
                // перерисовку с настоящим ClearType.
                if (Visible) Invalidate();
            };

            autoTimer = new System.Windows.Forms.Timer();
            autoTimer.Interval = 600000; // 10 минут; после первой проверки ставится из interval_sec
            autoTimer.Tick += delegate
            {
                if (!running && !exiting) StartCheck(); // плановая фоновая проверка
            };

            vpnTimer = new System.Windows.Forms.Timer();
            vpnTimer.Interval = 2000;
            vpnTimer.Tick += delegate { ProbeVpnAsync(); if (zapret != null) zapret.Poll(); };

            MouseMove += OnMouseMove;
            MouseLeave += delegate { mouse = new PointF(-1, -1); Invalidate(); };
            MouseDown += OnMouseDown;
            MouseWheel += OnMouseWheel;
            KeyDown += OnKeyDown;
            Shown += delegate
            {
                animTimer.Start(); // постоянная анимация: спиннер проверки + волна VPN
                vpnTimer.Start();
                ProbeVpnAsync();
                StartCheck();
                // Если zapret был включён при прошлом выходе — поднимаем сохранённую стратегию
                // (или заново подбираем рабочую, если она перестала работать).
                if (cfg.Settings.Zapret && zapret != null) zapret.Start(cfg.Settings.ZapretStrategy);
                ApplyWindowShape();
                Invalidate();
                Update();
                StartUpdateCheck(false); // фоновая проверка новых коммитов в гите
            };

            // Поля страницы «Новый сервис» — три TextBox поверх окна,
            // показываются только когда страница открыта.
            addHostEdit = MakeAddServiceBox(0);
            addNameEdit = MakeAddServiceBox(1);
            addPathEdit = MakeAddServiceBox(2);

            // Поля формы редактирования сервиса (название + адрес) —
            // показываются только когда editingId != null.
            editNameEdit = MakeInputTextBox("Название", 80, out editNamePh);
            editHostEdit = MakeInputTextBox("example.com или https://example.com/page", 200, out editHostPh);
            editNameEdit.KeyDown += OnEditServiceKeyDown;
            editHostEdit.KeyDown += OnEditServiceKeyDown;
            ApplyInputTheme();
        }

        // Общее создание инпута и его placeholder'а (Label поверх TextBox):
        // нативный cue banner не используем — он рисуется системным серым
        // цветом и плохо читается на тёмном фоне.
        TextBox MakeInputTextBox(string placeholder, int maxLength, out Label ph)
        {
            var tb = new TextBox();
            tb.BorderStyle = BorderStyle.None;
            tb.Visible = false;
            tb.Font = new Font("Segoe UI", 13f, FontStyle.Regular, GraphicsUnit.Pixel);
            tb.MaxLength = maxLength;
            tb.BackColor = CFieldBg;
            tb.ForeColor = CText;
            Controls.Add(tb);

            var lbl = new Label();
            lbl.AutoSize = false;
            lbl.TextAlign = ContentAlignment.MiddleLeft;
            lbl.Text = placeholder;
            lbl.Font = tb.Font;
            lbl.BackColor = CFieldBg;
            lbl.ForeColor = CPlaceholder;
            lbl.Cursor = Cursors.IBeam;
            lbl.Visible = false;
            TextBox tbRef = tb;
            lbl.MouseDown += delegate(object s, MouseEventArgs me)
            {
                if (me.Button == MouseButtons.Left) tbRef.Focus();
            };
            Controls.Add(lbl);
            ph = lbl;
            return tb;
        }

        TextBox MakeAddServiceBox(int index)
        {
            Label ph;
            string placeholder = index == 0 ? "example.com или https://example.com/page"
                               : (index == 1 ? "Например, Example" : "Например, /");
            TextBox tb = MakeInputTextBox(placeholder, 200, out ph);
            if (index == 0) addHostPh = ph; else if (index == 1) addNamePh = ph; else addPathPh = ph;
            tb.TabIndex = index;
            int idx = index;
            tb.GotFocus += delegate { addFocusField = idx; ResetCaretBlink(); UpdatePlaceholders(); Invalidate(); };
            tb.LostFocus += delegate { if (addFocusField == idx) { addFocusField = -1; UpdatePlaceholders(); Invalidate(); } };
            tb.TextChanged += delegate
            {
                if (addErrorText.Length > 0 || addErrorField >= 0) { addErrorText = ""; addErrorField = -1; }
                ResetCaretBlink();
                UpdatePlaceholders();
                Invalidate();
            };
            tb.KeyDown += OnAddServiceKeyDown;
            return tb;
        }

        // Placeholder (пример заполнения) виден у любого пустого поля страницы,
        // кроме поля в фокусе (там должна быть видна каретка); исчезает, как
        // только в поле появляется текст.
        void UpdatePlaceholder(TextBox tb, Label ph)
        {
            if (tb == null || ph == null) return;
            // Плейсхолдер — отдельный Label поверх TextBox: пока поле в фокусе,
            // его прячем, чтобы была видна каретка пустого поля.
            bool show = tb.Visible && tb.Text.Length == 0 && !tb.Focused;
            if (ph.Visible != show)
            {
                ph.Visible = show;
                if (show) ph.BringToFront();
            }
        }

        void UpdatePlaceholders()
        {
            UpdatePlaceholder(addHostEdit, addHostPh);
            UpdatePlaceholder(addNameEdit, addNamePh);
            UpdatePlaceholder(addPathEdit, addPathPh);
            UpdatePlaceholder(editNameEdit, editNamePh);
            UpdatePlaceholder(editHostEdit, editHostPh);
        }

        void BringPlaceholdersToFront()
        {
            Label[] phs = { addHostPh, addNamePh, addPathPh, editNamePh, editHostPh };
            for (int i = 0; i < phs.Length; i++)
                if (phs[i] != null && phs[i].Visible) phs[i].BringToFront();
        }

        // Цвета инпутов и placeholder'ов при смене темы (поля — child-окна,
        // поэтому перекрашиваем их вручную вместе с перерисовкой формы).
        void ApplyInputTheme()
        {
            TextBox[] boxes = { addHostEdit, addNameEdit, addPathEdit, editNameEdit, editHostEdit };
            Label[] phs = { addHostPh, addNamePh, addPathPh, editNamePh, editHostPh };
            for (int i = 0; i < boxes.Length; i++)
            {
                if (boxes[i] != null)
                {
                    boxes[i].BackColor = CFieldBg;
                    boxes[i].ForeColor = CText;
                }
                if (phs[i] != null)
                {
                    phs[i].BackColor = CFieldBg;
                    phs[i].ForeColor = CPlaceholder;
                }
            }
        }

        // Ставит TextBox (и его placeholder) по вертикальному центру поля формы.
        void PlaceInput(TextBox tb, Label ph, RectangleF r)
        {
            int h = tb.Height;
            int x = (int)Math.Round((r.X + 14) * S);
            int w = (int)Math.Round((r.Width - 28) * S);
            int y = (int)Math.Round((r.Y + (r.Height - h / S) / 2f) * S);
            tb.SetBounds(x, y, w, h);
            if (ph != null) ph.SetBounds(x, y, w, h);
        }

        // Геометрия полей страницы «Новый сервис» — совпадает с AddFieldRectsLocal в MainFormPaint.
        RectangleF[] AddFieldRects()
        {
            return AddFieldRectsLocal(WatchlistCardRect());
        }

        void PositionAddServiceBoxes()
        {
            RectangleF[] rs = AddFieldRects();
            PlaceInput(addHostEdit, addHostPh, rs[0]);
            PlaceInput(addNameEdit, addNamePh, rs[1]);
            PlaceInput(addPathEdit, addPathPh, rs[2]);
        }

        void ToggleAddService()
        {
            if (addServiceOpen) { CloseAddService(); return; }
            if (showSettings) CloseSettings();
            addServiceOpen = true;
            addErrorText = "";
            addErrorField = -1;
            addFocusField = -1;
            PositionAddServiceBoxes();
            addHostEdit.Visible = addNameEdit.Visible = addPathEdit.Visible = true;
            addHostPh.Visible = addNamePh.Visible = addPathPh.Visible = true;
            addHostEdit.BringToFront();
            addNameEdit.BringToFront();
            addPathEdit.BringToFront();
            BringPlaceholdersToFront();
            addHostEdit.Focus();
            addHostEdit.SelectAll();
            UpdatePlaceholders();
            Invalidate();
        }

        void CloseAddService()
        {
            if (!addServiceOpen) return;
            addServiceOpen = false;
            addHostEdit.Visible = addNameEdit.Visible = addPathEdit.Visible = false;
            addHostPh.Visible = addNamePh.Visible = addPathPh.Visible = false;
            addFocusField = -1;
            Invalidate();
        }

        void OnAddServiceKeyDown(object sender, KeyEventArgs e)
        {
            ResetCaretBlink();
            if (e.KeyCode == Keys.Enter) { SubmitAddService(); e.Handled = true; e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape) { CloseAddService(); e.Handled = true; e.SuppressKeyPress = true; }
        }

        void FocusAddField(int index)
        {
            TextBox[] boxes = { addHostEdit, addNameEdit, addPathEdit };
            if (index < 0 || index > 2) return;
            boxes[index].Focus();
        }

        void SubmitAddService()
        {
            string host, path, name, error;
            int port, errorField;
            if (!AddServiceDialog.TryParseInput(addHostEdit.Text, addNameEdit.Text, addPathEdit.Text,
                    out host, out port, out path, out name, out error, out errorField))
            {
                addErrorText = error;
                addErrorField = errorField;
                FocusAddField(errorField == 2 ? 2 : 0);
                Invalidate();
                return;
            }
            try
            {
                Config fresh = Config.Load();
                fresh.Targets.Add(new Target
                {
                    Id = MakeUniqueId(fresh, host),
                    Name = name,
                    Host = host,
                    Port = port,
                    Path = path
                });
                Config.Save(fresh);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось сохранить сервис в services.json:\n" + ex.Message,
                    "ServicePulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            addHostEdit.Text = addNameEdit.Text = addPathEdit.Text = "";
            CloseAddService();
            filter = "all";
            ClearExpanded();
            scrollToExpanded = false;
            StartCheck();
        }

        // ------------------------------------------------------------------
        // Страница «Настройки»: параметры VPN для отслеживания
        // (vpn_ip — ручной IP сервера, vpn_until — дата окончания подписки).
        // ------------------------------------------------------------------

        // ------------------------------------------------------------------
        // Автозапуск: значение в HKCU\...\Run; источник истины — реестр,
        // в services.json дублируем для переноса настройки между машинами.
        // ------------------------------------------------------------------

        const string AutostartRegPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string AutostartRegName = "ServicePulse";

        static bool ReadAutostart()
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(AutostartRegPath, false))
                {
                    object v = key != null ? key.GetValue(AutostartRegName) : null;
                    if (v == null) return false;
                    string p = v.ToString().Trim().Trim('"');
                    return string.Equals(p, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return false; }
        }

        static void WriteAutostart(bool on)
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(AutostartRegPath, true))
                {
                    if (key == null) return;
                    if (on) key.SetValue(AutostartRegName, "\"" + Application.ExecutablePath + "\"");
                    else key.DeleteValue(AutostartRegName, false);
                }
            }
            catch { }
        }

        // Выбор темы с вкладки «Общие»: light=true — светлая, false — тёмная.
        void SetThemeMode(bool wantLight)
        {
            if (wantLight == light) return;
            ToggleTheme();
        }

        // Переключатель срабатывает сразу: пишет в реестр и дублирует в services.json.
        void ToggleAutostart()
        {
            SetAutostart(!autostartOn);
        }

        void SetAutostart(bool on)
        {
            if (autostartOn == on) return;
            autostartOn = on;
            WriteAutostart(autostartOn);
            try
            {
                Config fresh = Config.Load();
                fresh.Settings.Autostart = autostartOn;
                Config.Save(fresh);
                cfg.Settings.Autostart = autostartOn;
            }
            catch { }
            setErrorText = "";

            setSavedHint = "Сохранено";
            Invalidate();
        }

        void ToggleSettings()
        {
            if (showSettings) CloseSettings(); else OpenSettings();
        }

        // Открывает страницу настроек сразу на нужной вкладке (0..2).
        void OpenSettingsTab(int tab)
        {
            if (!showSettings) OpenSettings();
            SetSettingsTab(tab);
        }

        // Переключение вкладок настроек; на вкладке «Обновления» запускется проверка.
        // Автоподбор стратегии — общий код для кнопки и пункта дропдауна.
        void ZapretAutoSelect()
        {
            try
            {
                Config fresh = Config.Load();
                fresh.Settings.ZapretStrategy = "";
                Config.Save(fresh);
                cfg.Settings.ZapretStrategy = "";
            }
            catch { }
            zapret.Start("");
        }

        // Пункт дропдауна стратегий: "" — автоподбор, иначе имя стратегии.
        // Выбор не применяется сразу — ждёт кнопки «Сохранить» на вкладке.
        void SelectStrategy(string name)
        {
            stratPending = name;
            Invalidate();
        }

        // «Сохранить» на вкладке Zapret: применяет отложенный выбор
        // (пустая строка — автоподбор) и сбрасывает его.
        void SaveZapretTab()
        {
            string name = stratPending ?? (cfg.Settings.ZapretStrategy ?? "");
            stratPending = null;
            if (name.Length == 0) ZapretAutoSelect();
            else SetZapretStrategy(name);
            Invalidate();
        }

        // Выбор дня в календаре: дата хранится в untilText (текстовый
        // эквивалент бывшего TextBox), календарь на вкладке остаётся открытым.
        void PickDate(DateTime d)
        {
            untilText = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            Invalidate();
        }

        void SetSettingsTab(int tab)
        {
            settingsTab = tab;
            setScroll = 0;
            if (tab == 2) StartUpdateTabCheck();
            Invalidate();
        }

        // Проверка обновлений для вкладки: результат складываем в поля,
        // а не в MessageBox — страница сама показывает состояние.
        void StartUpdateTabCheck()
        {
            if (updState == 1) return;
            updState = 1;
            updInfo = null;
            Invalidate();
            var t = new System.Threading.Thread((System.Threading.ThreadStart)delegate
            {
                UpdateCheck.Info info = null;
                try { info = UpdateCheck.Check(); } catch { }
                if (!IsHandleCreated) return;
                BeginInvoke(new Action(delegate
                {
                    if (info == null) updState = 4;
                    else if (UpdateCheck.IsNewer(info)) { updState = 3; updInfo = info; }
                    else updState = 2;
                    Invalidate();
                }));
            });
            t.IsBackground = true;
            t.Start();
        }

        // «Автозапуск обхода» на вкладке «Обходы»: флаг zapret в services.json —
        // запускать winws2 при старте приложения. На работающий zapret не влияет.
        void SetZapretAutostart(bool on)
        {
            try
            {
                Config fresh = Config.Load();
                fresh.Settings.Zapret = on;
                Config.Save(fresh);
                cfg.Settings.Zapret = on;
            }
            catch { }
            setErrorText = "";

            setSavedHint = "Сохранено";
            Invalidate();
        }

        // «Сбросить стратегию»: забывает последнюю рабочую стратегию winws2 —
        // при следующем запуске обхода стратегии подберутся заново.
        void ResetZapretStrategy()
        {
            try
            {
                Config fresh = Config.Load();
                fresh.Settings.ZapretStrategy = "";
                Config.Save(fresh);
                cfg.Settings.ZapretStrategy = "";
            }
            catch { }
            setErrorText = "";

            setSavedHint = "Сохранено";
            Invalidate();
        }

        // Ручной выбор стратегии zapret: сохраняет имя в services.json и,
        // если обход сейчас активен, перезапускает его с этой стратегией.
        void SetZapretStrategy(string name)
        {
            try
            {
                Config fresh = Config.Load();
                fresh.Settings.ZapretStrategy = name ?? "";
                Config.Save(fresh);
                cfg.Settings.ZapretStrategy = fresh.Settings.ZapretStrategy;
            }
            catch { }
            ZapretStatus z = zapret.Snapshot();
            if (z.State == ZapretStates.Active || z.State == ZapretStates.Testing)
                zapret.Start(name ?? "");
            setSavedHint = "Сохранено";
            setErrorText = "";

            Invalidate();
        }

        // ------------------------------------------------------------------
        // Форма редактирования сервиса в раскрытой строке списка.
        // ------------------------------------------------------------------

        void StartEditService(Target t, RectangleF row)
        {
            editingId = t.Id;
            ClearExpanded();
            scrollToExpanded = false;
            editNameEdit.Text = t.Name ?? "";
            string addr = t.Host;
            if (t.Port != 443) addr += ":" + t.Port.ToString(CultureInfo.InvariantCulture);
            editHostEdit.Text = addr;
            RectangleF panel = EditPanelRect(row);
            PositionEditBoxes(panel);
            editNameEdit.Visible = editHostEdit.Visible = true;
            editNamePh.Visible = editNameEdit.Text.Length == 0;
            editHostPh.Visible = editHostEdit.Text.Length == 0;
            editHostEdit.BringToFront();
            editNameEdit.BringToFront();
            BringPlaceholdersToFront();
            editNameEdit.Focus();
            editNameEdit.SelectAll();
            Invalidate();
        }

        void CancelEditService()
        {
            if (editingId == null) return;
            editingId = null;
            editNameEdit.Visible = editHostEdit.Visible = false;
            editNamePh.Visible = editHostPh.Visible = false;
            Invalidate();
        }

        void OnEditServiceKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { SaveServiceEdit(); e.Handled = true; e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape) { CancelEditService(); e.Handled = true; e.SuppressKeyPress = true; }
        }

        void SaveServiceEdit()
        {
            if (editingId == null) return;
            string id = editingId;
            Target cur = null;
            foreach (Target t in cfg.Targets) if (t.Id == id) { cur = t; break; }
            if (cur == null) { CancelEditService(); return; }

            string name = (editNameEdit.Text ?? "").Trim();
            string host, path, derived;
            int port, errField;
            string error;
            // Адрес разбираем тем же парсером, что и форма добавления;
            // название берём из отдельного поля, путь сохраняем прежний.
            if (!AddServiceDialog.TryParseInput(editHostEdit.Text, name, cur.Path,
                    out host, out port, out path, out derived, out error, out errField))
            {
                MessageBox.Show(this, error, "ServicePulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (name.Length == 0) name = derived;

            try
            {
                Config fresh = Config.Load();
                foreach (Target t in fresh.Targets)
                {
                    if (t.Id != id) continue;
                    t.Name = name;
                    t.Host = host;
                    t.Port = port;
                    break;
                }
                Config.Save(fresh);
                cfg = fresh;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось сохранить сервис:\n" + ex.Message,
                    "ServicePulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            results.Remove(id);
            history.Remove(id);
            prevVerdicts.Remove(id);
            ClearExpanded();
            CancelEditService();
            StartCheck();
        }

        // Прячет edit-поля, когда строка уходит из видимой области или
        // открывается страница настроек/добавления.
        void HideEditBoxes()
        {
            if (editNameEdit != null && editNameEdit.Visible)
            {
                editNameEdit.Visible = editHostEdit.Visible = false;
                editNamePh.Visible = editHostPh.Visible = false;
            }
        }

        void PositionEditBoxes(RectangleF panel)
        {
            // Те же отступы, что в DrawEditPanel: поле 16, метка 13 → поле 44.
            float fx = panel.X + 16f, fw = panel.Width - 32f;
            RectangleF f1 = new RectangleF(fx, panel.Y + 34f, fw, 44f);
            RectangleF f2 = new RectangleF(fx, panel.Y + 111f, fw, 44f);
            PlaceInput(editNameEdit, editNamePh, f1);
            PlaceInput(editHostEdit, editHostPh, f2);
        }

        void OpenSettings()
        {
            showSettings = true;
            CloseAddService();
            HideEditBoxes();
            editingId = null;
            setScroll = 0;
            stratPending = null;
            setErrorText = "";

            setSavedHint = "";
            untilText = cfg.Settings.VpnUntil ?? "";
            autostartOn = ReadAutostart();
            // Месяц календаря — по сохранённой дате, иначе текущий.
            DateTime selMonth;
            calMonth = DateTime.TryParse(untilText.Trim(), out selMonth)
                ? new DateTime(selMonth.Year, selMonth.Month, 1) : DateTime.Today;
            UpdatePlaceholders();
            Invalidate();
        }

        void CloseSettings()
        {
            if (!showSettings) return;
            showSettings = false;
            Invalidate();
        }

        void SaveSettings()
        {
            string untilRaw = (untilText ?? "").Trim();
            string until = "";
            if (untilRaw.Length > 0)
            {
                DateTime d;
                if (!DateTime.TryParse(untilRaw, CultureInfo.CurrentCulture, DateTimeStyles.None, out d))
                {
                    setErrorText = "Дата не распознана — пример: 2027-01-15";
                    Invalidate();
                    return;
                }
                until = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }

            try
            {
                Config fresh = Config.Load();
                fresh.Settings.VpnUntil = until;
                fresh.Settings.Autostart = autostartOn;
                Config.Save(fresh);
                cfg.Settings.VpnUntil = fresh.Settings.VpnUntil;
                cfg.Settings.Autostart = fresh.Settings.Autostart;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось сохранить настройки в services.json:\n" + ex.Message,
                    "ServicePulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            setErrorText = "";

            setSavedHint = "Сохранено";
            ProbeVpnAsync();
            Invalidate();
        }

        float GetScale()
        {
            using (Graphics g = CreateGraphics()) return g.DpiX / 96f;
        }

        // Обычное (не слоистое) окно: так текст рисуется с настоящим ClearType,
        // а не размывается альфа-композицией слоистого окна. Скругление углов
        // делает DWM (Windows 11), на старых системах — оконная область-регион.
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_CLIPCHILDREN;
                return cp;
            }
        }

        // Скругление углов окна: DWM на Win11, иначе — регион со скруглением.
        // Важно: если окно создаётся до установки ClientSize (CreateGraphics
        // в GetScale), OnResize может успеть поставить регион по размеру 300×300
        // ещё до OnHandleCreated. Поэтому при переходе на DWM-скругление старый
        // регион обязательно сбрасывается, иначе он навсегда обрежет окно.
        bool rgnApplied;

        void ApplyWindowShape()
        {
            if (!IsHandleCreated) return;
            try
            {
                if (dwmRound)
                {
                    int pref = 2; // DWMWCP_ROUND
                    if (DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int)) == 0)
                    {
                        if (rgnApplied && SetWindowRgn(Handle, IntPtr.Zero, true)) rgnApplied = false;
                        return;
                    }
                    dwmRound = false;
                }
                int w = Width, h = Height;
                if (w <= 0 || h <= 0) return;
                int r = (int)Math.Round(WindowCornerRadius * S * 2f);
                IntPtr rgn = CreateRoundRectRgn(0, 0, w + 1, h + 1, r, r);
                if (rgn != IntPtr.Zero)
                {
                    // При успехе регион переходит во владение системы.
                    if (SetWindowRgn(Handle, rgn, true)) rgnApplied = true;
                    else DeleteObject(rgn);
                }
            }
            catch { }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                dwmRound = true;
                int pref = 2; // DWMWCP_ROUND
                if (DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int)) != 0) dwmRound = false;
                int dark = light ? 0 : 1;
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                // Убираем тонкую рамку/обводку, которую DWM рисует вокруг окна.
                int noBorder = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
                DwmSetWindowAttribute(Handle, 34, ref noBorder, sizeof(int));
            }
            catch { dwmRound = false; }
            ApplyWindowShape();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (IsHandleCreated && WindowState == FormWindowState.Normal)
            {
                ApplyWindowShape();
                Invalidate();
            }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible && IsHandleCreated) Invalidate();
        }

        void ResetCaretBlink()
        {
            caretBlinkStart = Environment.TickCount;
        }

        // ------------------------------------------------------------------
        // Проверка
        // ------------------------------------------------------------------

        // Обновляет статус VPN и доступность IP сервера в фоне. Во время
        // переключения VPN зонд не запускается, а результат зонда, начатого до
        // переключения, отбрасывается по номеру поколения — иначе устаревший
        // статус мог бы на мгновение вернуть старую надпись на пилюле.
        void ProbeVpnAsync()
        {
            if (vpnBusy || vpnProbing) return;
            vpnProbing = true;
            int seq = ++vpnProbeSeq;
            Task.Run(delegate
            {
                VpnStatus s = VpnProbe.Probe(cfg != null ? cfg.Settings.VpnIp : null);
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        if (seq != vpnProbeSeq) return; // устарел
                        vpn = s;
                        vpnProbing = false;
                        Invalidate();
                    });
                }
                catch { if (seq == vpnProbeSeq) vpnProbing = false; }
            });
        }

        // Переключает VPN найденным способом (клиент AmneziaVPN / туннельная
        // служба / адаптер). Снимок цели берётся из последнего зонда, но
        // направление переключения Toggle определяет по фактическому состоянию.
        // После операции сразу делается свежий зонд, и только с его результатом
        // снимается блокировка — на пилюле не остаётся старого состояния.
        void ToggleVpn(VpnControlTarget target)
        {
            if (target == null || target.Kind == 0 || vpnBusy) return;
            vpnBusy = true;
            vpnProbeSeq++;      // все зонды, начатые до переключения, устарели
            vpnProbing = false; // освобождаем флаг: старый зонд уже не применится
            Invalidate();
            Task.Run(delegate
            {
                string err = null;
                try { err = VpnControl.Toggle(target); }
                catch (Exception ex) { err = ex.Message; }
                VpnStatus fresh = null;
                try { fresh = VpnProbe.Probe(cfg != null ? cfg.Settings.VpnIp : null); }
                catch { }
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        vpnProbeSeq++;
                        vpnProbing = false;
                        if (fresh != null) vpn = fresh;
                        vpnBusy = false;
                        if (err != null)
                        {
                            MessageBox.Show(this, "Не удалось переключить VPN:\n" + err,
                                "ServicePulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                        Invalidate();
                    });
                }
                catch { vpnBusy = false; }
            });
        }

        // Ручной IP сервера VPN из services.json — используется и мини-панелью.
        internal string VpnIpSetting
        {
            get { return cfg != null ? cfg.Settings.VpnIp : null; }
        }

        // Дата окончания подписки VPN (vpn_until) — для индикатора дней в мини-панели.
        internal string VpnUntilSetting
        {
            get { return cfg != null ? cfg.Settings.VpnUntil : null; }
        }

        // Текущий статус Zapret для мини-панели (потокобезопасная копия).
        internal ZapretStatus ZapretSnapshot
        {
            get { return zapret != null ? zapret.Snapshot() : new ZapretStatus(); }
        }

        // Кнопки включения/отключения на карточках мини-панели (появляются при наведении).
        internal void ToggleVpnMini()
        {
            VpnControlTarget ctl = vpn != null ? vpn.Control : null;
            if (ctl == null || ctl.Kind == 0) return;
            ToggleVpn(ctl);
        }

        internal void ToggleZapretMini()
        {
            ToggleZapret();
        }

        internal bool VpnBusyMini { get { return vpnBusy; } }

        // ------------------------------------------------------------------
        // Zapret: обход блокировок YouTube и Discord
        // ------------------------------------------------------------------

        // Сохранение настроек zapret всегда выполняется в UI-потоке, чтобы не конфликтовать
        // с другими правками services.json (тема, список сервисов и т.п.).
        void PersistZapretSettings(bool enabled, string strategy)
        {
            if (IsDisposed) return;
            try
            {
                if (InvokeRequired)
                {
                    if (!IsHandleCreated) return;
                    Invoke((Action)delegate { PersistZapretSettings(enabled, strategy); });
                    return;
                }
            }
            catch { return; }
            try
            {
                Config fresh = Config.Load();
                fresh.Settings.Zapret = enabled;
                if (strategy != null) fresh.Settings.ZapretStrategy = strategy;
                Config.Save(fresh);
                if (cfg != null)
                {
                    cfg.Settings.Zapret = fresh.Settings.Zapret;
                    cfg.Settings.ZapretStrategy = fresh.Settings.ZapretStrategy;
                }
            }
            catch { }
        }

        string ZapretMenuText()
        {
            ZapretStatus z = zapret != null ? zapret.Snapshot() : null;
            if (z == null) return "Zapret: включить";
            if (z.Busy) return "Zapret: отменить подбор";
            if (z.State == ZapretStates.Active) return "Zapret: выключить (" + z.Strategy + ")";
            if (z.State == ZapretStates.Failed) return "Zapret: повторить подбор";
            return "Zapret: включить";
        }

        void ZapretMenuAction()
        {
            ZapretStatus z = zapret.Snapshot();
            if (z.Busy || z.State == ZapretStates.Active) zapret.Stop();
            else zapret.Start(cfg != null ? cfg.Settings.ZapretStrategy : "");
        }

        void ToggleZapret()
        {
            ZapretStatus z = zapret.Snapshot();
            if (z.Busy || z.State == ZapretStates.Active) { zapret.Stop(); return; }
            zapret.Start(cfg != null ? cfg.Settings.ZapretStrategy : "");
        }

        void RetestZapret()
        {
            ZapretStatus z = zapret.Snapshot();
            if (z.Busy || z.State == ZapretStates.Off) return;
            string pref = z.State == ZapretStates.Active ? z.Strategy
                        : (cfg != null ? cfg.Settings.ZapretStrategy : "");
            zapret.Start(pref);
        }

        // Менеджер вызывает событие из фонового потока — переключаемся в UI-поток.
        void OnZapretChanged()
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                if (InvokeRequired) { BeginInvoke((Action)OnZapretChanged); return; }
            }
            catch { return; }

            ZapretStatus z = zapret != null ? zapret.Snapshot() : null;
            string sig = z != null ? z.State : ZapretStates.Off;
            bool refresh = false;
            if (sig != lastZapretMenuState)
            {
                string prev = lastZapretMenuState;
                // Доступность сервисов меняется при включении/остановке zapret — обновляем список.
                if (sig == ZapretStates.Active ||
                    (prev == ZapretStates.Active && (sig == ZapretStates.Off || sig == ZapretStates.Failed)))
                    refresh = true;
                lastZapretMenuState = sig;
                BuildMenu();
                RebuildTrayMenu();
            }
            UpdateTrayStatus();
            Invalidate();
            if (mini != null) mini.RefreshZapretStatus();
            if (refresh)
            {
                if (running) zapretRefreshPending = true;
                else StartCheck();
            }
        }

        void RebuildTrayMenu()
        {
            if (notify == null) return;
            ContextMenuStrip oldTray = notify.ContextMenuStrip as ContextMenuStrip;
            trayMenu = CreateTrayMenu();
            notify.ContextMenuStrip = trayMenu;
            DisposeLater(oldTray);
        }

        void StartCheck()
        {
            if (running) return;

            // Перечитываем services.json перед каждой проверкой — правки применяются без перезапуска.
            try
            {
                Config fresh = Config.Load();
                cfg = fresh;
                targets = cfg.Targets.ToArray();
                bool nl = IsLightTheme(cfg.Settings.Theme);
                if (nl != light) { light = nl; ApplyTheme(); }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    "Ошибка в services.json:\n" + ex.Message + "\n\nБудет использована предыдущая конфигурация.",
                    "ServicePulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            if (expandedId != null && !targets.Any(delegate(Target t) { return t.Id == expandedId; })) ClearExpanded();

            results.Clear();
            running = true;
            done = 0;
            finishedAt = null;
            scroll = 0;
            spinAngle = 0;
            animTimer.Start();
            UpdateTrayStatus();
            Invalidate();

            List<Target> list = new List<Target>(targets);
            Settings settings = cfg.Settings;
            Task.Factory.StartNew(delegate
            {
                Checker.RunAll(list, settings, delegate(CheckResult r)
                {
                    try
                    {
                        BeginInvoke((Action)delegate
                        {
                            results[r.Id] = r;
                            done++;
                            AddHistory(r);
                            Invalidate();
                        });
                    }
                    catch { }
                });
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        running = false;
                        finishedAt = DateTime.Now;
                        // animTimer не останавливаем: он же анимирует волну в блоке VPN.
                        CheckForNewProblems();
                        RestartAutoTimer();
                        UpdateTrayStatus();
                        Invalidate();
                        if (zapretRefreshPending)
                        {
                            // Пока шла проверка, zapret успел включиться/остановиться — перепроверяем.
                            zapretRefreshPending = false;
                            StartCheck();
                        }
                    });
                }
                catch { }
            });
        }

        void AddHistory(CheckResult r)
        {
            List<double> h;
            if (!history.TryGetValue(r.Id, out h)) { h = new List<double>(); history[r.Id] = h; }
            if (h.Count == 0)
            {
                // Первая проверка: столбики из этапов DNS / TCP / TLS / TTFB.
                if (r.DnsMs.HasValue) h.Add(Math.Max(1.0, r.DnsMs.Value));
                if (r.TcpMs.HasValue) h.Add(Math.Max(1.0, r.TcpMs.Value));
                if (r.TlsMs.HasValue) h.Add(Math.Max(1.0, r.TlsMs.Value));
                if (r.TtfbMs.HasValue) h.Add(Math.Max(1.0, r.TtfbMs.Value));
            }
            else
            {
                h.Add(r.TtfbMs.HasValue ? Math.Max(1.0, r.TtfbMs.Value) : 0.0);
            }
            while (h.Count > 12) h.RemoveAt(0);
        }

        List<Target> FilteredTargets()
        {
            var list = new List<Target>();
            foreach (Target t in targets)
            {
                CheckResult r;
                bool has = results.TryGetValue(t.Id, out r);
                if (filter == "ok" && !(has && r.Verdict == Verdicts.Ok)) continue;
                if (filter == "problems" && !(has && r.Verdict != Verdicts.Ok)) continue;
                list.Add(t);
            }
            return list;
        }

        List<CheckResult> OrderedResults()
        {
            var list = new List<CheckResult>();
            foreach (Target t in targets)
            {
                CheckResult r;
                if (results.TryGetValue(t.Id, out r)) list.Add(r);
            }
            return list;
        }

        // ------------------------------------------------------------------
        // Ввод
        // ------------------------------------------------------------------

        void OnMouseDown(object sender, MouseEventArgs e)
        {
            PointF p = new PointF(e.X / S, e.Y / S);
            if (e.Button == MouseButtons.Right)
            {
                // ПКМ по строке сервиса — меню сервиса, в остальных местах — общее меню.
                Target svc = RowAt(p);
                if (svc != null)
                {
                    ContextMenuStrip sm = BuildServiceMenu(svc);
                    sm.Closed += delegate { try { sm.Dispose(); } catch { } };
                    sm.Show(this, e.Location);
                }
                else
                {
                    menu.Show(this, e.Location);
                }
                return;
            }
            if (e.Button != MouseButtons.Left) return;

            // Клик по пилюле во время переключения VPN «проглатывается»: пилюля
            // сейчас не в clickables, и без этого клик провалился бы в карточку
            // и открыл страницу настроек.
            if (vpnBusy && !vpnPillRect.IsEmpty && vpnPillRect.Contains(p)) return;

            for (int i = clickables.Count - 1; i >= 0; i--)
            {
                if (clickables[i].Rect.Contains(p))
                {
                    Action action = clickables[i].Action;
                    if (action != null) action();
                    return;
                }
            }
            if (p.Y < VpnY - 2f)
            {
                ReleaseCapture();
                SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
            }
        }

        void OnMouseMove(object sender, MouseEventArgs e)
        {
            PointF p = new PointF(e.X / S, e.Y / S);
            if (Math.Abs(p.X - mouse.X) < 0.5f && Math.Abs(p.Y - mouse.Y) < 0.5f) return;
            mouse = p;

            bool overClickable = false;
            for (int i = clickables.Count - 1; i >= 0; i--)
                if (clickables[i].Rect.Contains(p)) { overClickable = true; break; }
            Cursor = overClickable ? Cursors.Hand : (p.Y < 44f ? Cursors.SizeAll : Cursors.Default);
            Invalidate();
        }

        void OnMouseWheel(object sender, MouseEventArgs e)
        {
            if (showSettings)
            {
                // Колесо над списком стратегий крутит его, иначе — контент вкладки.
                PointF wp = new PointF(e.X / S, e.Y / S);
                if (stratListRect.Contains(wp))
                {
                    stratScroll -= e.Delta * 0.45f;
                    float maxDrop = Math.Max(0, StratDropCount() * (StratItemH + StratItemGap) - stratListViewH);
                    if (stratScroll > maxDrop) stratScroll = maxDrop;
                    if (stratScroll < 0) stratScroll = 0;
                    Invalidate();
                    return;
                }
                setScroll -= e.Delta * 0.45f;
                float maxSet = Math.Max(0, setContentH - SetViewportH());
                if (setScroll > maxSet) setScroll = maxSet;
                if (setScroll < 0) setScroll = 0;
                Invalidate();
                return;
            }
            scroll -= e.Delta * 0.45f;
            RectangleF listRect = ListRect();
            float max = Math.Max(0, listContentH - listRect.Height);
            if (scroll > max) scroll = max;
            if (scroll < 0) scroll = 0;
            Invalidate();
        }

        void OnKeyDown(object sender, KeyEventArgs e)
        {
            ResetCaretBlink();
            if (e.KeyCode == Keys.F5) { StartCheck(); e.Handled = true; }
            else if (e.KeyCode == Keys.Escape && showSettings) { CloseSettings(); e.Handled = true; }
            else if (e.KeyCode == Keys.Escape && addServiceOpen) { CloseAddService(); e.Handled = true; }
            else if (e.KeyCode == Keys.Escape && expandedId != null) { ClearExpanded(); Invalidate(); e.Handled = true; }
        }

        // ------------------------------------------------------------------
        // Действия
        // ------------------------------------------------------------------

        void TogglePin()
        {
            SetPinOnTop(!pinOnTop);
        }

        void SetPinOnTop(bool on)
        {
            pinOnTop = on;
            TopMost = pinOnTop;
            Invalidate();
        }

        void MinimizeWindow()
        {
            // «−» сворачивает окно в компактную мини-панель в правом нижнем углу.
            HideToTray(true);
        }

        // Переключает тёмную/светлую тему и сохраняет выбор в services.json.
        void ToggleTheme()
        {
            try
            {
                Config fresh = Config.Load();
                string next = light ? "dark" : "light";
                fresh.Settings.Theme = next;
                Config.Save(fresh);
                cfg.Settings.Theme = next;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось сохранить тему в services.json:\n" + ex.Message,
                    "ServicePulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            light = !light;
            // Применяем после закрытия меню, из которого могли переключить тему.
            try { BeginInvoke((Action)ApplyTheme); }
            catch { ApplyTheme(); }
        }

        // Применяет текущую тему: фон, DWM-атрибуты, меню и иконку трея.
        void ApplyTheme()
        {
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
            RebuildTrayMenu();
            UpdateTrayStatus();
            ApplyInputTheme();
            if (mini != null) mini.ApplyTheme(light);
            Invalidate();
        }

        void DisposeLater(Control c)
        {
            if (c == null) return;
            try { BeginInvoke((Action)delegate { try { c.Dispose(); } catch { } }); }
            catch { try { c.Dispose(); } catch { } }
        }

        // ------------------------------------------------------------------
        // Трей и фоновая работа
        // ------------------------------------------------------------------

        void BuildTray()
        {
            notify = new NotifyIcon();
            notify.Text = "ServicePulse";
            notify.Visible = true;
            try { notify.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            trayMenu = CreateTrayMenu();
            notify.ContextMenuStrip = trayMenu;

            notify.DoubleClick += delegate { RestoreFromTray(); };
            notify.BalloonTipClicked += delegate { RestoreFromTray(); };

            UpdateTrayStatus();
        }

        ContextMenuStrip CreateTrayMenu()
        {
            var tm = new ContextMenuStrip();
            tm.Renderer = new AppMenuRenderer(light);
            tm.BackColor = CMenuBg;
            tm.ForeColor = CText;
            tm.ShowImageMargin = true;
            tm.Font = MenuFont;
            tm.Items.Add(MenuEntry("Открыть", "\uE73F", true, delegate { RestoreFromTray(); }));
            tm.Items.Add(MenuEntry("Мини-панель", "\uE921", false, delegate { ToggleMiniPanel(); }));
            tm.Items.Add(MenuEntry("Проверить сейчас", "\uE72C", false, delegate { StartCheck(); }));
            tm.Items.Add(MenuEntry("Обновления…", "\uE898", false, delegate { OpenSettingsTab(3); }));
            tm.Items.Add(MenuEntry(ZapretMenuText(), "\uE774", false, delegate { ZapretMenuAction(); }));
            tm.Items.Add(MenuEntry(light ? "Тёмная тема" : "Светлая тема", light ? "\uE708" : "\uE706",
                false, delegate { ToggleTheme(); }));
            tm.Items.Add(new ToolStripSeparator());
            tm.Items.Add(MenuEntry("Выход", "\uE8BB", false, delegate { ExitApp(); }));
            return tm;
        }

        // Обновляет подсказку трея по текущим результатам. Иконка — статичная иконка приложения.
        void UpdateTrayStatus()
        {
            if (notify == null) return;
            int total = targets.Length;
            int ok = 0, blocked = 0, problems = 0;
            foreach (CheckResult r in results.Values)
            {
                if (r.Verdict == Verdicts.Ok) ok++;
                else if (r.Verdict == Verdicts.Slow) { ok++; problems++; }
                else { problems++; if (Verdicts.IsBlocked(r.Verdict) || r.Verdict == Verdicts.DnsFail) blocked++; }
            }

            string tip;
            if (running)
            {
                tip = "Проверка доступности: идёт проверка…";
            }
            else if (results.Count == 0)
            {
                tip = "ServicePulse";
            }
            else
            {
                tip = "Доступность сервисов: " + ok + " из " + total + (problems > 0 ? ", проблем: " + problems : "");
            }
            // Статус zapret добавляем в конец и сохраняем его при обрезке до 63 символов.
            string zTip = "";
            if (zapret != null)
            {
                ZapretStatus z = zapret.Snapshot();
                if (z.State == ZapretStates.Active) zTip = " · Zapret: активен";
                else if (z.Busy) zTip = " · Zapret: подбор…";
                else if (z.State == ZapretStates.Failed) zTip = " · Zapret: ошибка";
            }
            int maxBase = 63 - zTip.Length;
            if (maxBase < 0) maxBase = 0;
            if (tip.Length > maxBase) tip = tip.Substring(0, maxBase);
            tip += zTip;
            try
            {
                notify.Text = tip;
            }
            catch { }
        }

        void RestartAutoTimer()
        {
            if (autoTimer == null || exiting) return;
            int sec = cfg != null ? cfg.Settings.IntervalSec : 600;
            if (sec < MinAutoIntervalSec) sec = MinAutoIntervalSec;
            autoTimer.Stop();
            autoTimer.Interval = sec * 1000;
            autoTimer.Start();
        }

        void HideToTray()
        {
            HideToTray(false);
        }

        void HideToTray(bool showMini)
        {
            if (notify == null || !notify.Visible || !Visible) return;
            Hide();
            ShowInTaskbar = false;
            if (showMini) ShowMiniPanel();
            if (!trayHintShown)
            {
                trayHintShown = true;
                try
                {
                    notify.ShowBalloonTip(5000, "ServicePulse",
                        "Приложение свёрнуто в трей и продолжает проверять сервисы в фоне. Выход — через меню иконки в трее.",
                        ToolTipIcon.Info);
                }
                catch { }
            }
        }

        void ShowMiniPanel()
        {
            if (exiting) return;
            if (mini == null) mini = new MiniPanel(this, light);
            mini.ShowPanel();
        }

        // Пункт «Мини-панель» в меню трея: свернуть в панель, скрыть панель или показать её снова.
        void ToggleMiniPanel()
        {
            if (exiting) return;
            if (Visible) { HideToTray(true); return; }
            if (mini != null && mini.Visible) { mini.Hide(); return; }
            ShowMiniPanel();
        }

        internal void RestoreFromTray()
        {
            if (exiting) return;
            if (mini != null && mini.Visible) mini.Hide();
            ShowInTaskbar = true;
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
            Invalidate();
            Update();
        }

        internal void ExitApp()
        {
            exiting = true;
            if (mini != null) { try { mini.Hide(); } catch { } }
            if (autoTimer != null) autoTimer.Stop();
            if (vpnTimer != null) vpnTimer.Stop();
            if (notify != null) notify.Visible = false;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Кнопка «×» и Alt+F4 сворачивают в трей; приложение завершается только через «Выход».
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray(true);
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            try
            {
                // Останавливаем winws2 (Job Object добьёт его и при аварийном завершении приложения).
                if (zapret != null) { try { zapret.Dispose(); } catch { } zapret = null; }
                if (autoTimer != null) autoTimer.Dispose();
                if (vpnTimer != null) vpnTimer.Dispose();
                if (animTimer != null) animTimer.Dispose();
                if (mini != null) { try { mini.Dispose(); } catch { } mini = null; }
                if (appIconBmp != null) { try { appIconBmp.Dispose(); } catch { } appIconBmp = null; }
                if (notify != null) { notify.Visible = false; notify.Dispose(); notify = null; }
            }
            catch { }
            base.OnFormClosed(e);
        }

        // Сравнивает завершённую проверку с предыдущей и предупреждает о сервисах, которые перестали работать.
        void CheckForNewProblems()
        {
            var broken = new List<CheckResult>();
            if (prevVerdicts.Count > 0)
            {
                foreach (CheckResult r in OrderedResults())
                {
                    string old;
                    if (!prevVerdicts.TryGetValue(r.Id, out old)) continue;
                    bool wasOk = old == Verdicts.Ok || old == Verdicts.Slow;
                    bool nowOk = r.Verdict == Verdicts.Ok || r.Verdict == Verdicts.Slow;
                    if (wasOk && !nowOk) broken.Add(r);
                }
            }

            prevVerdicts.Clear();
            foreach (CheckResult r in OrderedResults()) prevVerdicts[r.Id] = r.Verdict;

            if (broken.Count == 0 || notify == null) return;
            var sb = new StringBuilder();
            int shown = Math.Min(broken.Count, 4);
            for (int i = 0; i < shown; i++)
            {
                if (i > 0) sb.Append("\n");
                sb.Append(broken[i].Name).Append(" — ").Append(Verdicts.Short(broken[i].Verdict));
            }
            if (broken.Count > shown) sb.Append("\nи ещё ").Append(broken.Count - shown);
            string text = sb.ToString();
            if (text.Length > 240) text = text.Substring(0, 239) + "…";
            string title = broken.Count == 1 ? "Сервис перестал работать" : "Сервисы перестали работать: " + broken.Count;
            try
            {
                notify.ShowBalloonTip(8000, title, text, ToolTipIcon.Warning);
            }
            catch { }
        }

        void OpenConfig()
        {
            try
            {
                Config.EnsureUserConfig();
                Process.Start(new ProcessStartInfo(Config.UserConfigPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось открыть services.json:\n" + ex.Message,
                    "ServicePulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void AddService()
        {
            ToggleAddService();
        }

        // Удаляет сервис из services.json и перезапускает проверку.
        void RemoveService(string id)
        {
            try
            {
                Config fresh = Config.Load();
                if (fresh.Targets.Count <= 1)
                {
                    MessageBox.Show(this, "Нельзя удалить последний сервис — список не должен быть пустым.",
                        "ServicePulse", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                fresh.Targets.RemoveAll(delegate(Target t) { return t.Id == id; });
                Config.Save(fresh);
                cfg = fresh;
                results.Remove(id);
                history.Remove(id);
                prevVerdicts.Remove(id);
                if (expandedId == id) ClearExpanded();
                scrollToExpanded = false;
                StartCheck();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось удалить сервис:\n" + ex.Message,
                    "ServicePulse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // Уникальный id для новой цели: фирменный (для известных сервисов) или производный от домена.
        static string MakeUniqueId(Config fresh, string host)
        {
            var used = new HashSet<string>();
            foreach (Target t in fresh.Targets) used.Add(t.Id);

            string h = host.ToLowerInvariant();
            string brand = null;
            string[][] map = new string[][] {
                new string[] { "youtube.com", "youtube" }, new string[] { "youtu.be", "youtube" },
                new string[] { "ytimg.com", "ytimg" }, new string[] { "discord.com", "discord" },
                new string[] { "discord.gg", "discord" }, new string[] { "instagram.com", "instagram" },
                new string[] { "facebook.com", "facebook" }, new string[] { "fb.com", "facebook" },
                new string[] { "x.com", "x" }, new string[] { "twitter.com", "x" },
                new string[] { "linkedin.com", "linkedin" }, new string[] { "signal.org", "signal" },
                new string[] { "telegram.org", "telegram" }, new string[] { "t.me", "telegram" },
                new string[] { "whatsapp.com", "whatsapp" }, new string[] { "viber.com", "viber" },
                new string[] { "soundcloud.com", "soundcloud" }, new string[] { "twitch.tv", "twitch" },
                new string[] { "roblox.com", "roblox" }, new string[] { "proton.me", "proton" },
                new string[] { "protonmail.com", "proton" }, new string[] { "google.com", "google" }
            };
            foreach (string[] pair in map)
            {
                if (h == pair[0] || h.EndsWith("." + pair[0])) { brand = pair[1]; break; }
            }

            string b = brand;
            if (b == null)
            {
                if (h.StartsWith("www.")) h = h.Substring(4);
                var sb = new StringBuilder();
                foreach (char c in h)
                {
                    if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) sb.Append(c);
                    else if (sb.Length > 0 && sb[sb.Length - 1] != '-') sb.Append('-');
                }
                b = sb.ToString().Trim('-');
                if (b.Length == 0) b = "service";
            }
            string id = b;
            int n = 2;
            while (used.Contains(id)) { id = b + "-" + n; n++; }
            return id;
        }

        // ------------------------------------------------------------------
        // Обновления: фоновая проверка HEAD репозитория (auto) или по меню
        // (manual). Если коммит сборки устарел — предлагаем скачать свежий
        // exe из последнего релиза и перезапустить приложение.
        // ------------------------------------------------------------------

        void StartUpdateCheck(bool manual)
        {
            var t = new System.Threading.Thread((System.Threading.ThreadStart)delegate
            {
                if (!manual) System.Threading.Thread.Sleep(8000);
                UpdateCheck.Info info = null;
                try { info = UpdateCheck.Check(); } catch { }
                if (!IsHandleCreated) return;
                if (info == null)
                {
                    if (manual) BeginInvoke(new Action(delegate
                    {
                        MessageBox.Show(this, "Не удалось проверить обновления — нет связи с github.com.",
                            Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }));
                    return;
                }
                if (!UpdateCheck.IsNewer(info))
                {
                    if (manual) BeginInvoke(new Action(delegate
                    {
                        MessageBox.Show(this, "Установлена последняя версия" +
                            (BuildInfo.Version != "unknown" ? " (" + BuildInfo.Version + ")" : "") + ".",
                            Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }));
                    return;
                }
                BeginInvoke(new Action(delegate { PromptInstallUpdate(info); }));
            });
            t.IsBackground = true;
            t.Start();
        }

        void PromptInstallUpdate(UpdateCheck.Info info)
        {
            if (updatePromptShown || exiting) return;
            updatePromptShown = true;
            string ver = info.Tag ?? BuildInfo.Version;
            DialogResult r = MessageBox.Show(this,
                "Доступна новая версия" + (string.IsNullOrEmpty(ver) ? "" : " " + ver) +
                ".\n\nСкачать и установить обновление? Приложение будет перезапущено.",
                Program.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;
            DownloadAndApplyUpdate();
        }

        void DownloadAndApplyUpdate()
        {
            string dir = Path.GetDirectoryName(Application.ExecutablePath);
            string dest = Path.Combine(dir, "ServicePulse.update.exe");
            UseWaitCursor = true;
            var t = new System.Threading.Thread((System.Threading.ThreadStart)delegate
            {
                bool ok = false;
                string err = null;
                try { ok = UpdateCheck.DownloadUpdate(dest); }
                catch (Exception ex) { err = ex.Message; }
                if (!IsHandleCreated) return;
                BeginInvoke(new Action(delegate
                {
                    UseWaitCursor = false;
                    if (!ok)
                    {
                        MessageBox.Show(this, "Не удалось скачать обновление" +
                            (err != null ? ":\n" + err : "."),
                            Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    MessageBox.Show(this, "Обновление скачано. Приложение будет перезапущено.",
                        Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    try { UpdateCheck.ApplyUpdate(dest); }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "Не удалось запустить обновление:\n" + ex.Message,
                            Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    ExitApp();
                }));
            });
            t.IsBackground = true;
            t.Start();
        }

        void BuildMenu()
        {
            ContextMenuStrip old = menu;
            menu = new ContextMenuStrip();
            menu.Renderer = new AppMenuRenderer(light);
            menu.BackColor = CMenuBg;
            menu.ForeColor = CText;
            menu.ShowImageMargin = true;
            menu.Font = MenuFont;

            AddMenuItem("Проверить снова   (F5)", "\uE72C", false, delegate { StartCheck(); });
            AddMenuItem("Обновления…", "\uE898", false, delegate { OpenSettingsTab(3); });
            AddMenuItem(ZapretMenuText(), "\uE774", false, delegate { ZapretMenuAction(); });
            menu.Items.Add(new ToolStripSeparator());
            AddMenuItem("Настройки", "\uE713", false, delegate { ToggleSettings(); });
            AddMenuItem("Открыть services.json", "\uE8E5", false, delegate { OpenConfig(); });
            AddMenuItem("Добавить сервис…", "\uE710", false, delegate { AddService(); });
            AddMenuItem("Сохранить результаты в JSON…", "\uE8A5", false, delegate { ExportJson(); });
            AddMenuItem("Сохранить результаты в CSV…", "\uE8FD", false, delegate { ExportCsv(); });
            menu.Items.Add(new ToolStripSeparator());
            AddMenuItem(light ? "Тёмная тема" : "Светлая тема", light ? "\uE708" : "\uE706",
                false, delegate { ToggleTheme(); });
            AddMenuItem("Поверх всех окон", "\uE718", false, delegate { TogglePin(); });
            AddMenuItem("Свернуть в мини-панель", "\uE921", false, delegate { MinimizeWindow(); });
            AddMenuItem("Выход", "\uE8BB", false, delegate { ExitApp(); });

            DisposeLater(old);
        }

        void AddMenuItem(string text, string glyph, bool bold, EventHandler onClick)
        {
            menu.Items.Add(MenuEntry(text, glyph, bold, onClick));
        }

        // Пункт меню с иконкой-глифом MDL2 (24×24, без масштабирования).
        ToolStripMenuItem MenuEntry(string text, string glyph, bool bold, EventHandler onClick)
        {
            var item = new ToolStripMenuItem(text);
            item.ForeColor = CText;
            if (bold) item.Font = MenuBoldFont;
            if (glyph != null)
            {
                item.Image = MenuGlyph(glyph, CText);
                item.ImageScaling = ToolStripItemImageScaling.None;
            }
            if (onClick != null) item.Click += onClick;
            return item;
        }

        // Рисует глиф Segoe MDL2 Assets в bitmap 24×24 (кэш по символу и цвету).
        public static Image MenuGlyph(string ch, Color color)
        {
            string key = ch + "|" + color.ToArgb().ToString(CultureInfo.InvariantCulture);
            Image img;
            if (!menuGlyphs.TryGetValue(key, out img))
            {
                var bmp = new Bitmap(24, 24);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAlias;
                    g.Clear(Color.Transparent);
                    bool drawn = false;
                    try
                    {
                        // Центрируем глиф по его видимым границам в квадрате 24×24.
                        using (var fam = new FontFamily("Segoe MDL2 Assets"))
                        using (var path = new GraphicsPath())
                        {
                            path.AddString(ch, fam, (int)FontStyle.Regular, 14f, new PointF(0f, 0f), StringFormat.GenericTypographic);
                            RectangleF b = path.GetBounds();
                            if (b.Width > 0.01f && b.Height > 0.01f)
                            {
                                using (var m = new Matrix())
                                {
                                    m.Translate(12f - (b.X + b.Width / 2f), 12f - (b.Y + b.Height / 2f));
                                    path.Transform(m);
                                }
                                using (var br = new SolidBrush(color)) g.FillPath(br, path);
                                drawn = true;
                            }
                        }
                    }
                    catch { }
                    if (!drawn)
                    {
                        Font f;
                        try { f = new Font("Segoe MDL2 Assets", 14f, FontStyle.Regular, GraphicsUnit.Pixel); }
                        catch { f = new Font("Segoe UI Symbol", 14f, FontStyle.Regular, GraphicsUnit.Pixel); }
                        using (f)
                        using (var b = new SolidBrush(color))
                        using (var sf = new StringFormat(StringFormat.GenericTypographic))
                        {
                            sf.Alignment = StringAlignment.Center;
                            sf.LineAlignment = StringAlignment.Center;
                            g.DrawString(ch, f, b, new RectangleF(0, 0, 24, 24), sf);
                        }
                    }
                }
                img = bmp;
                menuGlyphs[key] = img;
            }
            return img;
        }

        // Сервис под курсором в области списка (учитывает прокрутку, фильтр и раскрытые строки).
        Target RowAt(PointF p)
        {
            if (!listViewport.Contains(p) || rowLayout.Count == 0) return null;
            float y = p.Y - listViewport.Y + scroll;
            for (int i = 0; i < rowLayout.Count; i++)
            {
                ListRowLayout rl = rowLayout[i];
                if (y >= rl.Top && y <= rl.Top + rl.Height) return rl.Target;
            }
            return null;
        }

        // Контекстное меню сервиса: статус, подробности, сайт и удаление.
        ContextMenuStrip BuildServiceMenu(Target t)
        {
            var sm = new ContextMenuStrip();
            sm.Renderer = new AppMenuRenderer(light);
            sm.BackColor = CMenuBg;
            sm.ForeColor = CText;
            sm.ShowImageMargin = true;
            sm.Font = MenuFont;

            // Шапка-«подпись»: название, адрес и текущий статус (неактивные пункты).
            var head = new ToolStripMenuItem(t.Name) { Enabled = false, Font = MenuBoldFont };
            sm.Items.Add(head);
            CheckResult r;
            string sub = t.Host;
            if (results.TryGetValue(t.Id, out r) && r != null)
            {
                sub += "  ·  " + Verdicts.Short(r.Verdict);
                if (r.TtfbMs.HasValue)
                    sub += "  ·  " + ((int)Math.Round(r.TtfbMs.Value)).ToString(CultureInfo.InvariantCulture) + " мс";
            }
            sm.Items.Add(new ToolStripMenuItem(sub) { Enabled = false });
            sm.Items.Add(new ToolStripSeparator());

            sm.Items.Add(MenuEntry("Открыть сайт", "\uE8A7", false, delegate { OpenServiceSite(t); }));
            sm.Items.Add(new ToolStripSeparator());

            string sid = t.Id, sname = t.Name;
            var del = MenuEntry("Удалить сервис", "\uE74D", false, delegate { AskRemoveService(sid, sname); });
            del.ForeColor = CRed;
            del.Image = MenuGlyph("\uE74D", CRed);
            sm.Items.Add(del);
            return sm;
        }

        void OpenServiceSite(Target t)
        {
            try
            {
                string url = "https://" + t.Host +
                    (t.Port != 443 ? ":" + t.Port.ToString(CultureInfo.InvariantCulture) : "");
                if (!string.IsNullOrEmpty(t.Path) && t.Path != "/") url += t.Path;
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch { }
        }

        // Подтверждение удаления сервиса — общее для экрана подробностей и меню сервиса.
        void AskRemoveService(string id, string name)
        {
            if (MessageBox.Show(this, "Удалить сервис «" + name + "» из services.json?",
                    "ServicePulse", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                RemoveService(id);
        }

        public class AppColorTable : ProfessionalColorTable
        {
            readonly bool light;
            public AppColorTable(bool light) { this.light = light; }

            Color Bg { get { return light ? Color.White : Color.FromArgb(14, 26, 44); } }
            Color Line { get { return light ? Color.FromArgb(220, 230, 243) : Color.FromArgb(34, 50, 77); } }
            Color Hover { get { return light ? Color.FromArgb(238, 244, 252) : Color.FromArgb(23, 40, 65); } }

            public override Color MenuItemSelected { get { return Hover; } }
            public override Color MenuItemBorder { get { return Hover; } }
            public override Color MenuBorder { get { return Line; } }
            public override Color ToolStripDropDownBackground { get { return Bg; } }
            public override Color ImageMarginGradientBegin { get { return Bg; } }
            public override Color ImageMarginGradientMiddle { get { return Bg; } }
            public override Color ImageMarginGradientEnd { get { return Bg; } }
            public override Color SeparatorDark { get { return Line; } }
            public override Color SeparatorLight { get { return Line; } }
        }

        public class AppMenuRenderer : ToolStripProfessionalRenderer
        {
            public AppMenuRenderer(bool light) : base(new AppColorTable(light)) { RoundedEdges = false; }
        }

        void ExportJson()
        {
            if (results.Count == 0) { MessageBox.Show(this, "Сначала выполните проверку.", "Экспорт"); return; }
            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = "Сохранить результаты в JSON";
                dlg.Filter = "JSON (*.json)|*.json|Все файлы (*.*)|*.*";
                dlg.FileName = "check-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".json";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try { File.WriteAllText(dlg.FileName, BuildJson(), new UTF8Encoding(false)); }
                catch (Exception ex) { MessageBox.Show(this, "Не удалось сохранить:\n" + ex.Message, "Экспорт"); }
            }
        }

        void ExportCsv()
        {
            if (results.Count == 0) { MessageBox.Show(this, "Сначала выполните проверку.", "Экспорт"); return; }
            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = "Сохранить результаты в CSV";
                dlg.Filter = "CSV (*.csv)|*.csv|Все файлы (*.*)|*.*";
                dlg.FileName = "check-" + DateTime.Now.ToString("yyyyMMdd") + ".csv";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    bool isNew = !File.Exists(dlg.FileName) || new FileInfo(dlg.FileName).Length == 0;
                    // UTF-8 с BOM и ';' — чтобы файл корректно открывался в русском Excel.
                    using (var sw = new StreamWriter(dlg.FileName, true, new UTF8Encoding(true)))
                    {
                        if (isNew)
                            sw.WriteLine("timestamp;id;name;host;verdict;detail;dns_ms;tcp_ms;tls_ms;http_status;ttfb_ms;speed_mbps;error");
                        string ts = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                        foreach (CheckResult r in OrderedResults())
                        {
                            sw.WriteLine(string.Join(";", new string[] {
                                ts, Csv(r.Id), Csv(r.Name), Csv(r.Host), r.Verdict, Csv(r.Detail),
                                NumCsv(r.DnsMs), NumCsv(r.TcpMs), NumCsv(r.TlsMs),
                                r.HttpStatus.HasValue ? r.HttpStatus.Value.ToString() : "",
                                NumCsv(r.TtfbMs), NumCsv(r.SpeedMbps), Csv(r.Error)
                            }));
                        }
                    }
                }
                catch (Exception ex) { MessageBox.Show(this, "Не удалось сохранить:\n" + ex.Message, "Экспорт"); }
            }
        }

        string BuildJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"timestamp\": \"")
              .Append(DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture))
              .Append("\",\n  \"results\": [\n");
            List<CheckResult> list = OrderedResults();
            for (int i = 0; i < list.Count; i++)
            {
                CheckResult r = list[i];
                sb.Append("    {");
                sb.Append("\"id\": \"").Append(JsonEsc(r.Id)).Append("\", ");
                sb.Append("\"name\": \"").Append(JsonEsc(r.Name)).Append("\", ");
                sb.Append("\"host\": \"").Append(JsonEsc(r.Host)).Append("\", ");
                sb.Append("\"verdict\": \"").Append(JsonEsc(r.Verdict)).Append("\", ");
                sb.Append("\"detail\": \"").Append(JsonEsc(r.Detail)).Append("\", ");
                sb.Append("\"dns_ms\": ").Append(NumJson(r.DnsMs)).Append(", ");
                sb.Append("\"tcp_ms\": ").Append(NumJson(r.TcpMs)).Append(", ");
                sb.Append("\"tls_ms\": ").Append(NumJson(r.TlsMs)).Append(", ");
                sb.Append("\"http_status\": ").Append(r.HttpStatus.HasValue ? r.HttpStatus.Value.ToString() : "null").Append(", ");
                sb.Append("\"ttfb_ms\": ").Append(NumJson(r.TtfbMs)).Append(", ");
                sb.Append("\"speed_mbps\": ").Append(NumJson(r.SpeedMbps)).Append(", ");
                sb.Append("\"cert_issuer\": ").Append(StrOrNull(r.CertIssuer)).Append(", ");
                sb.Append("\"final_url\": ").Append(StrOrNull(r.FinalUrl)).Append(", ");
                sb.Append("\"ips\": [");
                for (int k = 0; k < r.Ips.Count; k++)
                {
                    if (k > 0) sb.Append(", ");
                    sb.Append("\"").Append(JsonEsc(r.Ips[k])).Append("\"");
                }
                sb.Append("], ");
                sb.Append("\"error\": \"").Append(JsonEsc(r.Error)).Append("\"");
                sb.Append(i < list.Count - 1 ? "},\n" : "}\n");
            }
            sb.Append("  ]\n}\n");
            return sb.ToString();
        }

        static string NumJson(double? v)
        {
            return v.HasValue ? v.Value.ToString("0.##", CultureInfo.InvariantCulture) : "null";
        }

        static string NumCsv(double? v)
        {
            return v.HasValue ? v.Value.ToString("0.##", CultureInfo.InvariantCulture) : "";
        }

        static string StrOrNull(string s)
        {
            return s == null ? "null" : "\"" + JsonEsc(s) + "\"";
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

        static string Csv(string s)
        {
            if (s == null) return "";
            if (s.IndexOfAny(new char[] { ';', '"', '\n', '\r' }) < 0) return s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
    }
}
