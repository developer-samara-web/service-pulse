using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace ServiceChecker
{
    partial class MainForm
    {
        // ------------------------------------------------------------------
        // Шрифты и примитивы
        // ------------------------------------------------------------------

        Font F(float px, bool semibold = false, bool bold = false)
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

        SizeF Measure(Graphics g, string s, Font f)
        {
            using (var sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.FormatFlags = StringFormatFlags.NoWrap;
                return g.MeasureString(s, f, 4096, sf);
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

        // Радиус скругления кнопок пропорционален их размеру (30% меньшей стороны,
        // но не больше UiRadius): небольшие квадратные кнопки получают мягкое
        // скругление, а не превращаются в круги.
        public static float BtnRadius(float w, float h)
        {
            float r = Math.Min(w, h) * 0.3f;
            return r > UiRadius ? UiRadius : r;
        }

        public static float BtnRadius(RectangleF r)
        {
            return BtnRadius(r.Width, r.Height);
        }

        // Глиф Segoe MDL2 Assets, отцентрированный по видимым границам глифа
        // (а не по метрикам строки шрифта), поэтому иконка всегда ровно в центре кнопки.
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

        Color VerdictColor(string v)
        {
            if (v == Verdicts.Ok) return CGreen;
            if (v == Verdicts.Slow) return CAmber;
            if (v == Verdicts.Mitm) return CPurple;
            if (Verdicts.IsBlocked(v)) return CRed;
            return CAmber;
        }

        // ------------------------------------------------------------------
        // Отрисовка окна
        // ------------------------------------------------------------------

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // Фон рисуем целиком в RenderLayered: кадр уходит в окно одним UpdateLayeredWindow.
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            RenderLayered();
        }

        // Рисует весь кадр в 32-битный bitmap с альфа-каналом и отправляет его в окно.
        // Скруглённые углы окна (радиус 14 px) получают плавное сглаживание за счёт
        // попиксельной прозрачности. Дочерние поля ввода (TextBox/Label) на слоистом
        // окне системой не отрисовываются, поэтому их содержимое рисуется здесь же
        // (DrawInputText), а сами поля остаются невидимыми приемниками ввода.
        IntPtr dbgLastHwnd;

        void RenderLayered()
        {
            if (!IsHandleCreated || !Visible)
            {
                if (IsHandleCreated && Handle != dbgLastHwnd) { dbgLastHwnd = Handle; Dbg("Render skip(vis) hwnd=" + Handle + " vis=" + Visible); }
                return;
            }
            // В свёрнутом состоянии окно не перерисовываем: UpdateLayeredWindow
            // с координатами свёрнутого окна не должен трогать его размеры.
            if (WindowState != FormWindowState.Normal)
            {
                Dbg("Render skip(state) hwnd=" + Handle + " state=" + WindowState);
                return;
            }
            int w = ClientSize.Width, h = ClientSize.Height;
            if (w <= 0 || h <= 0) { Dbg("Render skip(size) " + w + "x" + h); return; }
            dbgRenders++;
            bool newHwnd = Handle != dbgLastHwnd;
            if (newHwnd) { dbgLastHwnd = Handle; Dbg("Render new hwnd=" + Handle + " size=" + w + "x" + h); }
            if (surface == null || surface.Width != w || surface.Height != h)
            {
                if (surface != null) { try { surface.Dispose(); } catch { } }
                surface = Layered.NewSurface(w, h);
            }
            using (Graphics g = Graphics.FromImage(surface))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                g.Clear(Color.Transparent);

                float rad = WindowCornerRadius * S;
                using (GraphicsPath shape = RoundRect(new RectangleF(0, 0, w, h), rad))
                {
                    using (var bg = new SolidBrush(CBg)) g.FillPath(bg, shape);
                    g.SetClip(shape, CombineMode.Intersect);
                    g.ScaleTransform(S, S);
                    clickables.Clear();

                    DrawTopBar(g);
                    DrawVpnCard(g);
                    DrawZapretCard(g);
                    DrawToolbar(g);
                    DrawWatchlist(g);
                }
            }
            bool ok = Layered.Present(Handle, surface);
            if (newHwnd) Dbg("Render present hwnd=" + Handle + " ok=" + ok);
        }

        RectangleF TopButtonRect(int i)
        {
            // 0 — тема, 1 — закрепить, 2 — свернуть, 3 — закрыть; отступы как у карточек (14).
            return new RectangleF(W - 14 - (4 - i) * 28, 14, 28, 28);
        }

        void DrawTopBar(Graphics g)
        {
            bool allOk = !running && results.Count > 0 && results.Values.All(delegate(CheckResult r) { return r.Verdict == Verdicts.Ok; });
            Color dot = results.Count == 0 ? CMuted : (allOk ? CGreen : CRed);
            if (running) dot = CAccent;
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, 14f, 25f, 6f, 6f);
            DrawStr(g, Program.AppName, F(11, true), CSub,
                    new RectangleF(26, 8, 240, 40));

            for (int i = 0; i < 4; i++)
            {
                RectangleF r = TopButtonRect(i);
                float br = BtnRadius(r);
                bool hover = r.Contains(mouse);
                bool pinned = (i == 1 && pinOnTop);
                if (pinned) FillRound(g, r, br, CInset);
                else if (hover) FillRound(g, r, br, i == 3 ? Color.FromArgb(229, 72, 77) : (light ? CAccent : CInset));

                // В тёмной теме — солнце (перейти на светлую), в светлой — луна (перейти на тёмную).
                string glyph = i == 0 ? (light ? "\uE708" : "\uE706")
                             : (i == 1 ? "\uE718" : (i == 2 ? "\uE921" : "\uE8BB"));
                Color gc = (i == 3 && hover) ? Color.White
                         : (pinned ? CGreen
                         : (hover ? (light && i != 3 ? Color.White : CText) : CSub));
                DrawGlyph(g, glyph, 11f, gc, r);

                int idx = i;
                clickables.Add(new Clickable
                {
                    Rect = r,
                    Action = delegate
                    {
                        if (idx == 0) ToggleTheme();
                        else if (idx == 1) TogglePin();
                        else if (idx == 2) MinimizeWindow();
                        else HideToTray();
                    }
                });
            }
        }

        // Кнопки «обновить» и «настройки» — в отдельной строке под блоками VPN и Zapret,
        // вне карточек; правый край совпадает с правым краем блоков.
        RectangleF RefreshRect()
        {
            RectangleF gr = GearRect();
            return new RectangleF(gr.X - 8 - 32, gr.Y, 32, 32);
        }

        RectangleF GearRect()
        {
            return new RectangleF(CardX + CardW - 32, ToolbarY, 32, 32);
        }

        RectangleF VpnCardRect()
        {
            return new RectangleF(CardX, VpnY, CardW, VpnH);
        }

        // Общая геометрия блоков VPN и Zapret: они одинаковые по размеру и вёрстке.
        // Слева — цветная плитка с иконкой 36×36, правее две строки: заголовок с
        // чипом состояния и строка деталей; справа — кнопки 32×32 по центру высоты.
        const float CardIconX = 12f, CardIconY = 14f, CardIconSize = 36f;
        const float CardTextX = 60f, CardLine1Y = 12f, CardLine2Y = 35f;
        const float CardBtnH = 32f, CardBtnW = 32f, CardBtnRight = 12f, CardBtnGap = 6f;

        // Обводка-«тень» по внутреннему краю блока: прямоугольник сдвинут на 0,5 px
        // внутрь, поэтому линия ложится ровно в один пиксель (без размытого
        // двухпиксельного ореола), а в светлой теме она ещё и полупрозрачная.
        void DrawCardBg(Graphics g, RectangleF card)
        {
            FillRound(g, card, UiRadius, CCard);
            StrokeCardBorder(g, card);
        }

        void StrokeCardBorder(Graphics g, RectangleF card)
        {
            RectangleF edge = new RectangleF(card.X + 0.5f, card.Y + 0.5f, card.Width - 1f, card.Height - 1f);
            StrokeRound(g, edge, UiRadius - 0.5f,
                light ? CCardBorder : Color.FromArgb(255, 34, 38, 47), 1f);
        }

        // Правая квадратная кнопка блока (карандаш у VPN, перепроверка у Zapret).
        RectangleF CardIconBtnRect(RectangleF card)
        {
            return new RectangleF(card.Right - CardBtnRight - CardBtnW, card.Y + (card.Height - CardBtnH) / 2f, CardBtnW, CardBtnH);
        }

        // Цветная скруглённая плитка с глифом слева в блоке; оттенок зависит от статуса.
        void DrawCardIconTile(Graphics g, RectangleF card, string glyph, Color col, Color tint)
        {
            RectangleF tile = new RectangleF(card.X + CardIconX, card.Y + CardIconY, CardIconSize, CardIconSize);
            FillRound(g, tile, BtnRadius(tile), Color.FromArgb(light ? 28 : 44, tint));
            DrawGlyph(g, glyph, 16f, col, tile);
        }

        // Чип состояния рядом с заголовком блока: полупрозрачная плашка в цвет статуса.
        void DrawStateChip(Graphics g, float x, float y, string text, Color col)
        {
            Font fc = F(10.5f, true);
            float tw = Measure(g, text, fc).Width;
            RectangleF r = new RectangleF(x, y, tw + 18f, 20f);
            FillRound(g, r, 10f, Color.FromArgb(light ? 30 : 40, col));
            DrawStr(g, text, fc, col, new RectangleF(r.X, r.Y - 0.5f, r.Width, r.Height),
                    StringAlignment.Center, StringAlignment.Center);
        }

        // Рисует фрагмент строки слева направо; если фрагмент не помещается до maxRight,
        // обрезает его многоточием, а следующие фрагменты уже не рисуются.
        float DrawSeg(Graphics g, string text, Font f, Color c, float x, float y, float maxRight)
        {
            if (text == null || text.Length == 0 || x >= maxRight - 4f) return x;
            float w = Measure(g, text, f).Width;
            float avail = maxRight - x;
            if (avail < 14f) return x;
            DrawStr(g, text, f, c, new RectangleF(x, y, Math.Min(w + 4f, avail), 16f));
            return x + w;
        }

        // Дней до окончания подписки VPN (vpn_until в services.json); null — не задано.
        int? VpnDaysLeft()
        {
            string s = cfg != null ? cfg.Settings.VpnUntil : null;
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

        static Color LerpColor(Color a, Color b, float t)
        {
            if (t < 0) t = 0; if (t > 1) t = 1;
            return Color.FromArgb(
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        // ------------------------------------------------------------------
        // Блок «VPN»: статус, IP и отклик сервера, остаток дней подписки.
        // Оформлен так же, как блок Zapret (те же размеры, отступы, шрифты);
        // справа — пилюля «Включить/Отключить» (если найден способ управления:
        // туннельная служба AmneziaWG/WireGuard или сам адаптер) и кнопка с
        // карандашом — клик по блоку открывает ввод IP.
        // ------------------------------------------------------------------

        void DrawVpnCard(Graphics g)
        {
            RectangleF card = VpnCardRect();
            DrawCardBg(g, card);

            // Сколько дней осталось до даты из vpn_until.
            int? vpnDays = VpnDaysLeft();
            // Фон блока — волнистая заливка слева направо на долю от
            // 30-дневной шкалы; правая граница — анимированная вертикальная волна.
            // Заливка полупрозрачная, поэтому после неё обводку рисуем заново —
            // иначе она «съедается» заливкой по краям и в углах.
            DrawVpnWaveFill(g, card, vpnDays);

            clickables.Add(new Clickable { Rect = card, Action = delegate { OpenSettings(); } });
            vpnPillRect = RectangleF.Empty;

            // Скелетон до первой пробы статуса VPN.
            if (vpn.At == DateTime.MinValue)
            {
                float sx = card.X + CardTextX;
                float l1 = card.Y + CardLine1Y, l2 = card.Y + CardLine2Y;
                SkelBlock(g, new RectangleF(sx, l1, 52, 15), 7f);
                SkelBlock(g, new RectangleF(sx + 62, l1 + 1, 60, 17), 8f);
                SkelBlock(g, new RectangleF(sx, l2 - 1, 130, 10), 5f);
                SkelBlock(g, new RectangleF(sx + 142, l2 - 1, 72, 10), 5f);
                return;
            }

            bool vpnOn = vpn.VpnOn;
            string stText = vpnBusy ? "переключение" : (vpnOn ? "включён" : "выключен");
            Color stCol = vpnOn ? CGreen : CSub;
            string daysText = "";
            Color daysCol = CSub;
            if (vpnDays.HasValue)
            {
                int d = vpnDays.Value;
                if (d < 0) daysText = "срок истёк";
                else if (d == 0) daysText = "сегодня";
                else daysText = d.ToString(CultureInfo.InvariantCulture) + " дн.";
                daysCol = d <= 3 ? CRed : (d <= 7 ? CAmber : CSub);
            }

            // Слева — плитка со щитом в цвет статуса, правее заголовок и чип состояния.
            DrawCardIconTile(g, card, "\uEA18", vpnOn ? CGreen : CSub, vpnOn ? CGreen : CSub);

            float textX = card.X + CardTextX;
            float line1Y = card.Y + CardLine1Y;
            float line2Y = card.Y + CardLine2Y;

            // Строка 1: «VPN» + чип «включён/выключен» — как «Zapret» + чип в соседнем блоке.
            Font ft = F(13, true);
            float titleW = Measure(g, "VPN", ft).Width;
            DrawStr(g, "VPN", ft, CText, new RectangleF(textX, line1Y, titleW + 4, 20));
            DrawStateChip(g, textX + titleW + 8f, line1Y, stText, stCol);

            RectangleF editBtn = CardIconBtnRect(card);

            // Пилюля «Включить/Отключить» слева от карандаша — только если найден
            // способ управления VPN (служба AmneziaWG/WireGuard или адаптер).
            VpnControlTarget ctl = vpn.Control;
            if (ctl != null && ctl.Kind != 0)
            {
                bool ctlOn = ctl.On;
                string pillText = vpnBusy ? "…" : (ctlOn ? "Отключить" : "Включить");
                float pillW = Math.Max(70f, Measure(g, pillText, F(11.5f, true)).Width + 26f);
                float btnY = card.Y + (card.Height - CardBtnH) / 2f;
                RectangleF pill = new RectangleF(editBtn.X - CardBtnGap - pillW, btnY, pillW, CardBtnH);
                vpnPillRect = pill;

                bool pillHover = !vpnBusy && pill.Contains(mouse);
                float pillR = BtnRadius(pill);
                if (ctlOn && !vpnBusy)
                {
                    // «Отключить» — красная пилюля: серый CInset в светлой теме
                    // сливался с фоном карточки.
                    Color offBg = light ? Color.FromArgb(229, 57, 53) : Color.FromArgb(255, 96, 92);
                    Color offBgHover = light ? Color.FromArgb(198, 44, 40) : Color.FromArgb(255, 70, 66);
                    FillRound(g, pill, pillR, pillHover ? offBgHover : offBg);
                    DrawStr(g, pillText, F(11.5f, true), Color.White, pill, StringAlignment.Center, StringAlignment.Center);
                }
                else if (vpnBusy)
                {
                    FillRound(g, pill, pillR, CInset);
                    DrawStr(g, pillText, F(11.5f, true), CInsetText, pill, StringAlignment.Center, StringAlignment.Center);
                }
                else
                {
                    Color bg = pillHover
                        ? (light ? LerpColor(CAccent, Color.Black, 0.10f) : LerpColor(CAccent, Color.White, 0.14f))
                        : CAccent;
                    FillRound(g, pill, pillR, bg);
                    DrawStr(g, pillText, F(11.5f, true), Color.White, pill, StringAlignment.Center, StringAlignment.Center);
                }
                if (!vpnBusy)
                {
                    VpnControlTarget snap = ctl;
                    clickables.Add(new Clickable { Rect = pill, Action = delegate { ToggleVpn(snap); } });
                }
            }

            // Строка 2: IP сервера и остаток дней подписки.
            {
                Font fd = F(11);
                float maxRight = (vpnPillRect.IsEmpty ? editBtn.X : vpnPillRect.X) - 8f;
                float cx = textX;
                string ipText = vpn.Ip != null ? vpn.Ip : "IP не определён";
                cx = DrawSeg(g, ipText, fd, vpn.Ip != null ? CSub : CMuted, cx, line2Y, maxRight);
                if (daysText.Length > 0)
                    cx = DrawSeg(g, "  ·  " + daysText, fd, daysCol, cx, line2Y, maxRight);

                // Кнопка с «карандашом» справа — открывает страницу настроек VPN.
                bool eh = editBtn.Contains(mouse);
                FillRound(g, editBtn, BtnRadius(editBtn), eh ? (light ? CAccent : CInsetHover) : CInset);
                DrawGlyph(g, "\uE70F", 12.5f, eh ? (light ? Color.White : CText) : CSub, editBtn);
                clickables.Add(new Clickable { Rect = editBtn, Action = delegate { OpenSettings(); } });
            }
        }

        // Фоновая заливка блока VPN по остатку дней подписки: заполняет блок
        // слева направо на долю от 30-дневной шкалы; цвет зелёный → красный,
        // а правая граница — вертикальная синусоида, дрейфующая во времени.
        void DrawVpnWaveFill(Graphics g, RectangleF card, int? days)
        {
            if (!days.HasValue) return;
            int d = days.Value;
            float frac = d <= 0 ? 0.05f : (d >= 30 ? 1f : d / 30f);
            Color col = LerpColor(CGreen, CRed, 1f - frac);
            float baseX = card.X + card.Width * frac;
            const float amp = 3.5f, k = 0.16f, step = 3f;
            float top = card.Y + 1f, bottom = card.Bottom - 1f;

            // Точки волнистой правой границы (сверху вниз).
            var wavePts = new List<PointF>();
            for (float y = top; y <= bottom; y += step)
                wavePts.Add(new PointF(WaveBoundaryX(baseX, y, amp, k), y));
            if (wavePts.Count < 2) return;

            using (var fillPath = new GraphicsPath())
            {
                // Заливка: левый край → верх до волны → волна вниз → низ к левому краю.
                fillPath.StartFigure();
                fillPath.AddLine(card.X + 1f, top, wavePts[0].X, wavePts[0].Y);
                fillPath.AddLines(wavePts.ToArray());
                PointF last = wavePts[wavePts.Count - 1];
                fillPath.AddLine(last.X, last.Y, card.X + 1f, bottom);
                fillPath.CloseFigure();

                // Заливка обрезается с отступом 1.5 px от краёв карточки, чтобы
                // не заходить под обводку — иначе полупрозрачная заливка
                // «съедает» рамку по краям и в углах.
                RectangleF inner = new RectangleF(card.X + 1.5f, card.Y + 1.5f,
                    card.Width - 3f, card.Height - 3f);
                using (GraphicsPath clip = RoundRect(inner, Math.Max(2f, UiRadius - 1.5f)))
                {
                    GraphicsState st = g.Save();
                    g.SetClip(clip, CombineMode.Intersect);
                    // В светлой теме — сплошная заливка в той же альфе, что у
                    // цветной плитки иконки (28): зелёная волна сливается с
                    // фоном плитки, а градиент не даёт полос на нижнем крае.
                    if (light)
                    {
                        using (var sb = new SolidBrush(Color.FromArgb(28, col)))
                            g.FillPath(sb, fillPath);
                    }
                    else
                    {
                        using (var br = new LinearGradientBrush(inner,
                            Color.FromArgb(24, col), Color.FromArgb(64, col), LinearGradientMode.Vertical))
                            g.FillPath(br, fillPath);
                    }
                    g.Restore(st);
                }
            }
        }

        float WaveBoundaryX(float baseX, float y, float amp, float k)
        {
            return baseX + amp * (float)Math.Sin(wavePhase * 0.8f + y * k);
        }

        // ------------------------------------------------------------------
        // Строка под блоками (вне карточек): пилюли-фильтры слева,
        // кнопки обновления и настроек справа.
        // ------------------------------------------------------------------

        void DrawToolbar(Graphics g)
        {
            int total = targets.Length;
            int okCount = 0, problems = 0;
            foreach (CheckResult r in results.Values)
            {
                if (r.Verdict == Verdicts.Ok) okCount++;
                else problems++;
            }

            // Пилюли-фильтры: Все / Доступны / Проблемы (с числом сервисов).
            string[] keys = { "all", "ok", "problems" };
            string[] labels = { "Все " + total, "Доступны " + okCount, "Проблемы " + problems };
            float pillsRight = RefreshRect().X - 8f;
            float px = CardX;
            float py = ToolbarY + (ToolbarH - 28f) / 2f;
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                bool active = filter == key;
                float w = Measure(g, labels[i], F(11.5f, true)).Width + 24f;
                if (px + w > pillsRight) w = Math.Max(40f, pillsRight - px);
                RectangleF pr = new RectangleF(px, py, w, 28f);
                bool hov = pr.Contains(mouse);
                float prR = BtnRadius(pr);
                if (active) FillRound(g, pr, prR, CPillActiveBg);
                else FillRound(g, pr, prR, hov ? (light ? CAccent : CInsetHover) : CInset);
                DrawStr(g, labels[i], F(11.5f, true),
                    active ? CPillActiveText : (hov && light ? Color.White : CSub),
                    pr, StringAlignment.Center, StringAlignment.Center);
                clickables.Add(new Clickable
                {
                    Rect = pr,
                    Action = delegate
                    {
                        if (filter != key) { filter = key; scroll = 0; Invalidate(); }
                    }
                });
                px += w + 7f;
            }

            // Кнопка обновления: перепроверяет и VPN, и сервисы.
            RectangleF rb = RefreshRect();
            bool rh = rb.Contains(mouse);
            FillRound(g, rb, BtnRadius(rb), rh && !running ? (light ? CAccent : CInsetHover) : CInset);
            float rc = rb.Width / 2f;
            GraphicsState saved = g.Save();
            g.TranslateTransform(rb.X + rc, rb.Y + rc);
            if (running) g.RotateTransform(spinAngle);
            Color ric = running ? (light ? CAccent : Color.White)
                      : (rh ? (light ? Color.White : CInsetTextHover) : (light ? CInsetText : CText));
            DrawGlyph(g, "\uE72C", 13f, ric, new RectangleF(-rc, -rc, rb.Width, rb.Height));
            g.Restore(saved);
            if (!running) clickables.Add(new Clickable
            {
                Rect = rb,
                Action = delegate { ProbeVpnAsync(); StartCheck(); }
            });

            // Шестерёнка — страница настроек внутри окна.
            RectangleF gr = GearRect();
            bool gh = gr.Contains(mouse);
            FillRound(g, gr, BtnRadius(gr), gh ? (light ? CAccent : CInsetHover) : CInset);
            DrawGlyph(g, "\uE713", 13f, gh ? (light ? Color.White : CText) : CSub, gr);
            clickables.Add(new Clickable
            {
                Rect = gr,
                Action = delegate { ToggleSettings(); }
            });
        }

        // ------------------------------------------------------------------
        // Блок «Zapret»: статус обхода, прогресс подбора и кнопки управления.
        // Такой же по размеру и вёрстке, как блок VPN.
        // ------------------------------------------------------------------

        void DrawZapretCard(Graphics g)
        {
            RectangleF card = new RectangleF(CardX, ZapretY, CardW, ZapretH);
            DrawCardBg(g, card);

            ZapretStatus z = zapret != null ? zapret.Snapshot() : new ZapretStatus();
            bool busy = z.Busy;
            bool active = z.State == ZapretStates.Active;
            bool failed = z.State == ZapretStates.Failed;

            Color stateCol = active ? CGreen : (failed ? CRed : (busy ? CAccent : CSub));
            // Слева — плитка с молнией в цвет статуса.
            DrawCardIconTile(g, card, "\uE945", stateCol, stateCol);

            // Кнопки справа: [Включить / Отмена / Стоп / Повторить] [перепроверить]
            float btnY = card.Y + (card.Height - CardBtnH) / 2f;
            RectangleF retest = CardIconBtnRect(card);
            string pillText = busy ? "Отмена" : (active ? "Стоп" : (failed ? "Повторить" : "Включить"));
            float pillW = Math.Max(70f, Measure(g, pillText, F(11.5f, true)).Width + 26f);
            RectangleF pill = new RectangleF(retest.X - CardBtnGap - pillW, btnY, pillW, CardBtnH);

            float textX = card.X + CardTextX;
            float textW = Math.Max(60f, pill.X - 8f - textX);

            string stateLabel;
            if (active) stateLabel = "активен";
            else if (z.State == ZapretStates.Preparing) stateLabel = "подготовка";
            else if (z.State == ZapretStates.Testing) stateLabel = "подбор " + z.Step + " из " + z.Total;
            else if (failed) stateLabel = "не найден";
            else stateLabel = "выключен";

            float line1Y = card.Y + CardLine1Y;
            float line2Y = card.Y + CardLine2Y;

            // Строка 1: «Zapret» + чип статуса.
            Font ft = F(13, true);
            float titleW = Measure(g, "Zapret", ft).Width;
            DrawStr(g, "Zapret", ft, CText, new RectangleF(textX, line1Y, Math.Min(textW, titleW + 4), 20));
            DrawStateChip(g, textX + titleW + 8f, line1Y, stateLabel, stateCol);

            // Строка 2: стратегия и число IP / сообщение о подготовке или ошибке.
            string detail;
            if (active || z.State == ZapretStates.Testing)
            {
                string name = z.State == ZapretStates.Testing ? z.Strategy : (z.Strategy.Length > 0 ? z.Strategy : "winws2");
                detail = name + " · " + z.IpCount + " IP";
            }
            else if (z.State == ZapretStates.Preparing)
            {
                detail = z.Message.Length > 0 ? z.Message : "Подготовка zapret…";
            }
            else if (failed)
            {
                detail = z.Message.Length > 0 ? z.Message : "нет рабочей стратегии";
            }
            else
            {
                detail = "Обход блокировок";
            }
            DrawStr(g, detail, F(11), CSub, new RectangleF(textX, line2Y, textW, 16));

            // Кнопка перепроверки: доступна, когда стратегия уже активна или подбор не удался.
            bool canRetest = active || failed;
            bool retestHover = canRetest && retest.Contains(mouse);
            if (canRetest) FillRound(g, retest, BtnRadius(retest), retestHover ? (light ? CAccent : CInsetHover) : CInset);
            Color retestFg = !canRetest ? CMuted
                           : (retestHover ? (light ? Color.White : CInsetTextHover) : (light ? CInsetText : CText));
            DrawGlyph(g, "\uE72C", 13f, retestFg, retest);
            if (canRetest)
                clickables.Add(new Clickable { Rect = retest, Action = delegate { RetestZapret(); } });

            // Основная кнопка: включить / отменить подбор / остановить / повторить.
            bool pillHover = pill.Contains(mouse);
            float pillR = BtnRadius(pill);
            if (busy || active)
            {
                FillRound(g, pill, pillR, pillHover ? (light ? CAccent : CInsetHover) : CInset);
                Color fg = pillHover ? (light ? Color.White : CInsetTextHover) : CInsetText;
                DrawStr(g, pillText, F(11.5f, true), fg, pill, StringAlignment.Center, StringAlignment.Center);
            }
            else
            {
                Color bg = pillHover
                    ? (light ? LerpColor(CAccent, Color.Black, 0.10f) : LerpColor(CAccent, Color.White, 0.14f))
                    : CAccent;
                FillRound(g, pill, pillR, bg);
                DrawStr(g, pillText, F(11.5f, true), Color.White, pill, StringAlignment.Center, StringAlignment.Center);
            }
            clickables.Add(new Clickable { Rect = pill, Action = delegate { ToggleZapret(); } });
        }

        // ------------------------------------------------------------------
        // Карточка «Мои сервисы»
        // ------------------------------------------------------------------

        RectangleF WatchlistCardRect()
        {
            return new RectangleF(CardX, ListY, CardW, H - ListY - ListBottomMargin);
        }

        // Область прокручиваемого списка внутри карточки «Мои сервисы».
        // Отступы содержимого от краёв карточки одинаковые: 20 px слева, справа,
        // сверху (заголовок) и снизу; фон строки при наведении — на 10 px внутрь.
        RectangleF ListRect()
        {
            RectangleF card = WatchlistCardRect();
            float top = card.Y + ListHeaderH;
            return new RectangleF(card.X + 10, top, card.Width - 20, card.Bottom - ListBottomPad - top);
        }

        // ------------------------------------------------------------------
        // Общие элементы страниц «Новый сервис» и «Настройки»: они занимают
        // всю карточку «Мои сервисы» вместо списка, с такими же отступами
        // контента 20 px, как у списка сервисов.
        // ------------------------------------------------------------------

        const float FormFieldH = 44f; // высота инпутов на страницах форм
        const float FormBtnH = 44f;   // высота кнопок форм

        // Кнопка-иконка в шапке карточки (добавить / назад / закрыть), 28×28.
        RectangleF FormHeaderButtonRect(RectangleF card)
        {
            return new RectangleF(card.Right - 20 - 28, card.Y + 12, 28, 28);
        }

        void DrawFormHeaderButton(Graphics g, RectangleF r, string glyph, float glyphPx, Action action)
        {
            bool hover = r.Contains(mouse);
            FillRound(g, r, BtnRadius(r), hover ? (light ? CAccent : CInsetHover) : CInset);
            DrawGlyph(g, glyph, glyphPx, hover ? (light ? Color.White : CText) : CSub, r);
            clickables.Add(new Clickable { Rect = r, Action = action });
        }

        void DrawFormInputBg(Graphics g, RectangleF fr, bool focused, bool error)
        {
            FillRound(g, fr, 12f, CInset);
            Color bc = error ? CRed
                    : (focused ? CAccent
                    : (light ? Color.FromArgb(214, 226, 240) : Color.FromArgb(48, 53, 64)));
            StrokeRound(g, fr, 12f, bc, focused || error ? 1.4f : 1f);
        }

        // Содержимое поля ввода: текст (или placeholder), выделение и каретка.
        // Штатные TextBox/Label остаются дочерними окнами и обрабатывают ввод
        // (клавиатура, выделение, буфер обмена), но на слоистом окне не видны,
        // поэтому их вид рисуется здесь по Text/SelectionStart/SelectionLength.
        const float InputPadX = 14f;

        bool CaretOn()
        {
            return unchecked((uint)(Environment.TickCount - caretBlinkStart)) < 550u;
        }

        void DrawInputCaret(Graphics g, float x, RectangleF fr)
        {
            using (var b = new SolidBrush(CText))
                g.FillRectangle(b, (float)Math.Round(x), fr.Y + 12f, 1.4f, fr.Height - 24f);
        }

        void DrawInputText(Graphics g, RectangleF fr, TextBox tb, string placeholder)
        {
            if (tb == null) return;
            string text = tb.Text ?? "";
            bool focused = tb.Focused;
            Font font = F(13f);
            float x = fr.X + InputPadX;
            float availW = fr.Width - InputPadX * 2f;
            if (availW <= 4f) return;

            GraphicsState st = g.Save();
            g.SetClip(new RectangleF(x, fr.Y + 2f, availW, fr.Height - 4f), CombineMode.Intersect);
            if (text.Length == 0)
            {
                DrawStr(g, placeholder, font, CPlaceholder, new RectangleF(x, fr.Y, availW, fr.Height));
                if (focused && CaretOn()) DrawInputCaret(g, x, fr);
            }
            else
            {
                int caret = tb.SelectionStart;
                int selLen = tb.SelectionLength;
                if (caret < 0) caret = 0;
                if (caret > text.Length) caret = text.Length;
                if (selLen < 0) selLen = 0;
                if (caret + selLen > text.Length) selLen = text.Length - caret;
                bool hasSel = focused && selLen > 0;

                float caretX = Measure(g, text.Substring(0, caret), font).Width;
                float selEndX = hasSel ? Measure(g, text.Substring(0, caret + selLen), font).Width : caretX;
                // Если текст не помещается в поле, он сдвигается вслед за кареткой (или выделением).
                float focusX = hasSel ? selEndX : caretX;
                float off = focusX > availW ? focusX - availW + 1f : 0f;

                if (hasSel)
                {
                    float x1 = x + caretX - off, x2 = x + selEndX - off;
                    if (x1 < x) x1 = x;
                    if (x2 > x + availW) x2 = x + availW;
                    if (x2 > x1)
                        using (var sb = new SolidBrush(Color.FromArgb(light ? 64 : 78, CAccent)))
                            g.FillRectangle(sb, x1, fr.Y + 9f, x2 - x1, fr.Height - 18f);
                }

                float fullW = Measure(g, text, font).Width;
                DrawStr(g, text, font, CText, new RectangleF(x - off, fr.Y, fullW + 4f, fr.Height));
                if (focused && !hasSel && CaretOn()) DrawInputCaret(g, x + caretX - off, fr);
            }
            g.Restore(st);
        }

        void DrawFormPrimaryButton(Graphics g, RectangleF btn, string text, Action action)
        {
            bool hover = btn.Contains(mouse);
            FillRound(g, btn, BtnRadius(btn), hover
                ? (light ? LerpColor(CAccent, Color.Black, 0.10f) : LerpColor(CAccent, Color.White, 0.14f))
                : CAccent);
            DrawStr(g, text, F(12, true), Color.White, btn, StringAlignment.Center, StringAlignment.Center);
            clickables.Add(new Clickable { Rect = btn, Action = action });
        }

        void DrawFormSecondaryButton(Graphics g, RectangleF btn, string text, Action action)
        {
            bool hover = btn.Contains(mouse);
            FillRound(g, btn, BtnRadius(btn), hover ? (light ? CAccent : CInsetHover) : CInset);
            DrawStr(g, text, F(12, true), hover ? (light ? Color.White : CInsetTextHover) : CSub,
                    btn, StringAlignment.Center, StringAlignment.Center);
            clickables.Add(new Clickable { Rect = btn, Action = action });
        }

        // ------------------------------------------------------------------
        // Страница «Новый сервис» — открывается кнопкой-плюсом в шапке
        // карточки и занимает область списка. Примеры заполнения показываются
        // как placeholder'ы внутри самих полей (Label поверх TextBox).
        // ------------------------------------------------------------------

        // Прямоугольники полей страницы «Новый сервис» (адрес — 0, название — 1,
        // путь — 2). Должно совпадать с MainForm.AddFieldRects.
        RectangleF[] AddFieldRectsLocal(RectangleF card)
        {
            const float pad = 20f, gap = 12f;
            float w = card.Width - pad * 2f;
            float halfW = (w - gap) / 2f;
            float x = card.X + pad;
            float y0 = card.Y + ListHeaderH;
            return new RectangleF[]
            {
                new RectangleF(x, y0 + 24, w, FormFieldH),
                new RectangleF(x, y0 + 104, halfW, FormFieldH),
                new RectangleF(x + halfW + gap, y0 + 104, halfW, FormFieldH),
            };
        }

        void DrawAddServicePage(Graphics g, RectangleF card)
        {
            const float pad = 20f;
            float w = card.Width - pad * 2f;
            float x = card.X + pad;
            float y0 = card.Y + ListHeaderH;

            // Заголовок и кнопка закрытия (иконка, как у кнопки настроек).
            DrawStr(g, "Новый сервис", F(17, true), CText,
                    new RectangleF(x, card.Y + 12, 260, 28));
            DrawFormHeaderButton(g, FormHeaderButtonRect(card), "\uE8BB", 11f,
                delegate { CloseAddService(); });

            // Поля: адрес во всю ширину, название и путь — в две колонки.
            RectangleF[] fs = AddFieldRectsLocal(card);
            float halfW = fs[1].Width;
            DrawStr(g, "Домен или адрес", F(11, true), CSub,
                    new RectangleF(x, y0 + 4, w, 14));
            DrawStr(g, "Название", F(11, true), CSub,
                    new RectangleF(fs[1].X, y0 + 84, halfW, 14));
            DrawStr(g, "Путь", F(11, true), CSub,
                    new RectangleF(fs[2].X, y0 + 84, halfW, 14));

            for (int i = 0; i < 3; i++)
            {
                RectangleF fr = fs[i];
                DrawFormInputBg(g, fr, addFocusField == i, addErrorField == i);
                TextBox box = i == 0 ? addHostEdit : (i == 1 ? addNameEdit : addPathEdit);
                string ph = i == 0 ? "example.com или https://example.com/page"
                          : (i == 1 ? "Например, Example" : "Например, /");
                DrawInputText(g, fr, box, ph);
                int fi = i;
                clickables.Add(new Clickable
                {
                    Rect = fr,
                    Action = delegate { FocusAddField(fi); }
                });
            }

            // Строка ошибки (примеры заполнения — в placeholder'ах полей).
            if (addErrorText.Length > 0)
                DrawStr(g, addErrorText, F(10.5f), CRed, new RectangleF(x, y0 + 150, w, 14));

            // Кнопки: во всю ширину, в колонку — сначала «Добавить», затем «Отмена»;
            // отступ от полей — как обычный зазор между элементами формы.
            DrawFormPrimaryButton(g, new RectangleF(x, y0 + 170, w, FormBtnH), "Добавить",
                delegate { SubmitAddService(); });
            DrawFormSecondaryButton(g, new RectangleF(x, y0 + 224, w, FormBtnH), "Отмена",
                delegate { CloseAddService(); });
        }

        // ------------------------------------------------------------------
        // Страница «Настройки» — открывается кнопкой-шестерёнкой в строке
        // фильтров и кнопкой-карандашом в блоке VPN. Параметры VPN для
        // отслеживания (vpn_ip, vpn_until) хранятся в services.json.
        // ------------------------------------------------------------------

        // Прямоугольники полей страницы настроек (ip — 0, дата подписки — 1).
        RectangleF[] SettingsFieldRects(RectangleF card)
        {
            const float pad = 20f;
            float w = card.Width - pad * 2f;
            float y0 = card.Y + ListHeaderH;
            return new RectangleF[]
            {
                new RectangleF(card.X + pad, y0 + 44, w, FormFieldH),
                new RectangleF(card.X + pad, y0 + 124, w, FormFieldH),
            };
        }

        void DrawSettingsPage(Graphics g, RectangleF card)
        {
            const float pad = 20f;
            float w = card.Width - pad * 2f;
            float x = card.X + pad;
            float y0 = card.Y + ListHeaderH;

            // Заголовок и кнопка «Назад» (просто иконка).
            DrawStr(g, "Настройки", F(17, true), CText,
                    new RectangleF(x, card.Y + 12, 260, 28));
            DrawFormHeaderButton(g, FormHeaderButtonRect(card), "\uE72B", 12f,
                delegate { CloseSettings(); });

            // Раздел VPN.
            DrawStr(g, "VPN", F(11, true), CMuted, new RectangleF(x, y0 + 2, w, 14));

            RectangleF[] fs = SettingsFieldRects(card);
            // Подписи полей.
            DrawStr(g, "IP сервера (необязательно)", F(11, true), CSub,
                    new RectangleF(fs[0].X, y0 + 24, w, 14));
            DrawStr(g, "Подписка до (ГГГГ-ММ-ДД)", F(11, true), CSub,
                    new RectangleF(fs[1].X, y0 + 104, w, 14));

            for (int i = 0; i < 2; i++)
            {
                RectangleF fr = fs[i];
                DrawFormInputBg(g, fr, setFocusField == i, setErrorField == i);
                DrawInputText(g, fr, i == 0 ? setIpEdit : setUntilEdit,
                    i == 0 ? "Например, 1.2.3.4" : "Например, 2027-01-15");
                int fi = i;
                clickables.Add(new Clickable
                {
                    Rect = fr,
                    Action = delegate { FocusSettingsField(fi); }
                });
            }

            // Пояснение к пустым полям (две строки, чтобы не обрезалось).
            DrawStr(g, "Пустой IP — определять по VPN-адаптеру.", F(10.5f), CMuted,
                    new RectangleF(x, y0 + 180, w, 15));
            DrawStr(g, "Пустая дата — без индикатора дней.", F(10.5f), CMuted,
                    new RectangleF(x, y0 + 195, w, 15));

            // Ошибка или подтверждение сохранения.
            string msg = setErrorText.Length > 0 ? setErrorText : setSavedHint;
            if (msg.Length > 0)
            {
                Color mc = setErrorText.Length > 0 ? CRed : CGreen;
                DrawStr(g, msg, F(10.5f), mc, new RectangleF(x, y0 + 216, w, 16));
            }

            // Кнопка «Сохранить» — как кнопка «Добавить» в форме нового сервиса.
            DrawFormPrimaryButton(g, new RectangleF(x, y0 + 240, w, FormBtnH), "Сохранить",
                delegate { SaveSettings(); });
        }

        // Раскрытая строка: панель с плитками метрик, IP, сертификатом и пояснением.
        const float ExpPanelGap = 4f, ExpPad = 10f, ExpTileH = 42f, ExpTileGap = 6f;

        string ExplainText(CheckResult r)
        {
            string explain = r == null
                ? (running ? "Идёт проверка…" : "Сервис ещё не проверялся.")
                : (string.IsNullOrEmpty(r.Detail) ? "Сетевой доступ есть, отклонений не обнаружено." : r.Detail);
            if (r != null && !string.IsNullOrEmpty(r.Error) && explain.IndexOf(r.Error, StringComparison.Ordinal) < 0)
                explain += "  (" + r.Error + ")";
            return explain;
        }

        float DetailPanelHeight(Graphics g, CheckResult r, float panelW)
        {
            float tw = panelW - ExpPad * 2f;
            float th;
            using (var sf = new StringFormat())
            {
                sf.Trimming = StringTrimming.EllipsisWord;
                th = g.MeasureString(ExplainText(r), F(11), new SizeF(tw, 2000f), sf).Height;
            }
            if (th < 15f) th = 15f;
            // отступ сверху + 2 ряда плиток + зазор + IP + сертификат + текст + отступ снизу
            return ExpPad + ExpTileH * 2f + ExpTileGap + 8f + 17f + 21f + th + ExpPad;
        }

        void DrawRowDetails(Graphics g, RectangleF row, CheckResult r)
        {
            float panelW = row.Width - 20f;
            float panelH = DetailPanelHeight(g, r, panelW);
            RectangleF panel = new RectangleF(row.X + 10f, row.Y + RowH + ExpPanelGap, panelW, panelH);
            FillRound(g, panel, UiRadius - 2f, CCard);
            RectangleF panelEdge = new RectangleF(panel.X + 0.5f, panel.Y + 0.5f, panel.Width - 1f, panel.Height - 1f);
            StrokeRound(g, panelEdge, UiRadius - 2.5f, light ? CCardBorder : Color.FromArgb(255, 34, 38, 47), 1f);

            // Плитки метрик 3 × 2.
            float tw = (panelW - ExpPad * 2f - ExpTileGap * 2f) / 3f;
            string[] caps = { "DNS", "TCP", "TLS", "HTTP", "TTFB", "СКОРОСТЬ" };
            string[] vals = new string[6];
            vals[0] = r != null ? Ms(r.DnsMs) : "—";
            vals[1] = r != null ? Ms(r.TcpMs) : "—";
            vals[2] = r != null ? Ms(r.TlsMs) : "—";
            vals[3] = r != null && r.HttpStatus.HasValue ? r.HttpStatus.Value.ToString(CultureInfo.InvariantCulture) : "—";
            vals[4] = r != null ? Ms(r.TtfbMs) : "—";
            vals[5] = r != null && r.SpeedMbps.HasValue ? r.SpeedMbps.Value.ToString("0.0", CultureInfo.InvariantCulture) + " Мбит/с" : "—";

            float ty0 = panel.Y + ExpPad;
            for (int i = 0; i < 6; i++)
            {
                int col = i % 3, rowI = i / 3;
                RectangleF tile = new RectangleF(panel.X + ExpPad + col * (tw + ExpTileGap), ty0 + rowI * (ExpTileH + ExpTileGap), tw, ExpTileH);
                FillRound(g, tile, 8f, CInset);
                DrawStr(g, caps[i], F(9.5f, true), CMuted, new RectangleF(tile.X + 9, tile.Y + 5, tw - 18, 13));
                DrawStr(g, vals[i], F(12.5f, true), CText, new RectangleF(tile.X + 9, tile.Y + 19, tw - 18, 19));
            }

            float y = ty0 + ExpTileH * 2f + ExpTileGap + 8f;
            float textX = panel.X + ExpPad;
            float textW = panelW - ExpPad * 2f;
            string ips = (r != null && r.Ips.Count > 0) ? string.Join(", ", r.Ips.ToArray()) : "—";
            DrawStr(g, "IP:  " + ips, F(10.5f), CSub, new RectangleF(textX, y, textW, 16));
            y += 17f;
            DrawStr(g, "Сертификат:  " + ((r != null && !string.IsNullOrEmpty(r.CertIssuer)) ? r.CertIssuer : "—"),
                    F(10.5f), CSub, new RectangleF(textX, y, textW, 16));
            y += 21f;

            using (var b = new SolidBrush(CBodyText))
            using (var sf = new StringFormat())
            {
                sf.Trimming = StringTrimming.EllipsisWord;
                g.DrawString(ExplainText(r), F(11), b, new RectangleF(textX, y, textW, Math.Max(15f, panel.Bottom - ExpPad - y)), sf);
            }
        }

        void DrawWatchlist(Graphics g)
        {
            RectangleF card = WatchlistCardRect();
            FillRound(g, card, UiRadius, CCard);
            RectangleF cardEdge = new RectangleF(card.X + 0.5f, card.Y + 0.5f, card.Width - 1f, card.Height - 1f);
            StrokeRound(g, cardEdge, UiRadius - 0.5f,
                light ? CCardBorder : Color.FromArgb(255, 34, 38, 47), 1f);

            // Страницы настроек и нового сервиса занимают карточку вместо списка;
            // состояние списка сбрасываем, чтобы клики/прокрутка не задевали строки.
            if (showSettings || addServiceOpen)
            {
                listViewport = RectangleF.Empty;
                rowLayout.Clear();
                listContentH = 0f;
                if (showSettings) DrawSettingsPage(g, card); else DrawAddServicePage(g, card);
                return;
            }

            List<Target> list = FilteredTargets();

            // Шапка карточки: заголовок по контентной кромке (20 px, как текст
            // строк списка), кнопка «добавить» — иконка у правого края (20 px),
            // в том же стиле, что и кнопка настроек в строке фильтров.
            DrawStr(g, "Мои сервисы", F(17, true), CText, new RectangleF(card.X + 20, card.Y + 12, 260, 28));
            DrawFormHeaderButton(g, FormHeaderButtonRect(card), "\uE710", 12f,
                delegate { AddService(); });

            RectangleF listRect = ListRect();
            listViewport = listRect;
            float rowW = listRect.Width;

            // Разметка строк: обычная высота RowH, раскрытая — RowH + панель подробностей.
            rowLayout.Clear();
            float panelW = rowW - 20f;
            float cy = 0f;
            for (int i = 0; i < list.Count; i++)
            {
                Target t = list[i];
                float h = RowH;
                if (expandedId == t.Id)
                {
                    CheckResult er;
                    results.TryGetValue(t.Id, out er);
                    h = RowH + ExpPanelGap + DetailPanelHeight(g, er, panelW) + ExpPanelGap;
                }
                rowLayout.Add(new ListRowLayout { Target = t, Top = cy, Height = h });
                cy += h + RowGap;
            }
            listContentH = Math.Max(0f, cy - RowGap);
            float contentH = listContentH;
            float maxScroll = Math.Max(0f, contentH - listRect.Height);
            if (scroll > maxScroll) scroll = maxScroll;
            if (scroll < 0) scroll = 0;

            // Сразу после раскрытия строки прокручиваем её в видимую область целиком.
            if (scrollToExpanded)
            {
                scrollToExpanded = false;
                for (int i = 0; i < rowLayout.Count; i++)
                {
                    ListRowLayout rl = rowLayout[i];
                    if (rl.Target.Id != expandedId) continue;
                    if (rl.Top + rl.Height - scroll > listRect.Height) scroll = rl.Top + rl.Height - listRect.Height;
                    if (rl.Top - scroll < 0) scroll = rl.Top;
                    if (scroll < 0) scroll = 0;
                    if (scroll > maxScroll) scroll = maxScroll;
                    break;
                }
            }

            if (list.Count == 0)
            {
                string msg = filter == "ok" ? "Пока нет доступных сервисов" :
                             (filter == "problems" ? "Проблем не найдено — всё работает" : "Список сервисов пуст");
                DrawStr(g, msg, F(12), CMuted, listRect, StringAlignment.Center, StringAlignment.Center);
            }

            GraphicsState clip = g.Save();
            g.SetClip(listRect);
            for (int i = 0; i < rowLayout.Count; i++)
            {
                ListRowLayout rl = rowLayout[i];
                float top = listRect.Y + rl.Top - scroll;
                if (top > listRect.Bottom || top + rl.Height < listRect.Y) continue;
                DrawRow(g, new RectangleF(listRect.X, top, rowW, rl.Height), rl.Target);
            }
            g.Restore(clip);

            // Тонкий скроллбар в правом поле карточки.
            if (maxScroll > 0.5f)
            {
                float trackX = card.Right - 11f;
                float thumbH = Math.Max(34f, listRect.Height * listRect.Height / contentH);
                float thumbY = listRect.Y + (scroll / maxScroll) * (listRect.Height - thumbH);
                FillRound(g, new RectangleF(trackX, listRect.Y, 4f, listRect.Height), 2f, CScrollTrack);
                FillRound(g, new RectangleF(trackX, thumbY, 4f, thumbH), 2f, CScrollThumb);
            }
        }

        // Скелетон-плашка с бегущим бликом: серая подложка + светлая полоса,
        // движущаяся слева направо (фаза — общая волна окна).
        void SkelBlock(Graphics g, RectangleF r, float radius)
        {
            if (r.Width < 4f || r.Height < 4f) return;
            FillRound(g, r, radius, CInset);
            float t = (wavePhase * 0.5f) % 1f;
            float bandW = 22f;
            float hx = r.X - bandW + t * (r.Width + bandW * 2f);
            GraphicsState st = g.Save();
            using (GraphicsPath clip = RoundRect(r, radius))
            {
                g.SetClip(clip, CombineMode.Intersect);
                using (var b = new SolidBrush(Color.FromArgb(light ? 70 : 55, 255, 255, 255)))
                    g.FillRectangle(b, hx, r.Y - 1f, bandW, r.Height + 2f);
            }
            g.Restore(st);
        }

        void DrawRow(Graphics g, RectangleF row, Target t)
        {
            CheckResult r;
            results.TryGetValue(t.Id, out r);
            bool expanded = expandedId == t.Id;
            bool hover = listViewport.Contains(mouse) && row.Contains(mouse);
            if (expanded || hover) FillRound(g, row, UiRadius, CCardHover);

            // Скелетон: пока первая проверка не дала результата по сервису.
            bool skel = r == null && running;

            // Основная строка 50 px: иконка 34×34 (поля по 8 px сверху и снизу),
            // название и домен, мини-график, значение и статус.
            if (skel) SkelBlock(g, new RectangleF(row.X + 10, row.Y + 8, 34, 34), 9f);
            else DrawBrandIcon(g, t.Id, new RectangleF(row.X + 10, row.Y + (RowH - 34) / 2f, 34, 34));

            float rightEdge = row.Right - 10f;
            RectangleF rightCol = new RectangleF(rightEdge - 104, row.Y + 7, 104, 36);
            RectangleF barsArea = new RectangleF(rightCol.X - 12 - 44, row.Y + (RowH - 24) / 2f, 44, 24);
            float textX = row.X + 56;
            float textW = Math.Max(20f, barsArea.X - 8 - textX);

            string valueText = "—";
            Color valueColor = CMuted;
            string status;
            Color statusColor;
            string arrow = "";

            if (r == null)
            {
                if (running) { valueText = "…"; status = "проверка"; statusColor = CSub; }
                else { valueText = "—"; status = "ожидание"; statusColor = CMuted; }
            }
            else
            {
                valueColor = CText;
                valueText = r.TtfbMs.HasValue ? ((int)Math.Round(r.TtfbMs.Value)).ToString(CultureInfo.InvariantCulture) + " мс" : "—";
                switch (r.Verdict)
                {
                    case Verdicts.Ok: arrow = "↗"; status = "доступен"; statusColor = CGreen; break;
                    case Verdicts.Slow: arrow = "→"; status = "замедлен"; statusColor = CAmber; break;
                    case Verdicts.Mitm: arrow = "↘"; status = "подмена TLS"; statusColor = CPurple; break;
                    default:
                        status = Verdicts.Short(r.Verdict);
                        statusColor = Verdicts.IsBlocked(r.Verdict) ? CRed : CAmber;
                        arrow = Verdicts.IsBlocked(r.Verdict) ? "↘" : "→";
                        break;
                }
            }

            if (skel)
            {
                SkelBlock(g, new RectangleF(textX, row.Y + 10, textW * 0.5f, 12), 6f);
                SkelBlock(g, new RectangleF(textX, row.Y + 29, textW * 0.32f, 9), 5f);
            }
            else
            {
                DrawStr(g, t.Name, F(13.5f, true), CText, new RectangleF(textX, row.Y + 8, textW, 18));
                DrawStr(g, t.Host, F(10.5f), CMuted, new RectangleF(textX, row.Y + 26, textW, 15));
            }

            DrawMiniBars(g, barsArea, t, r);

            // Кнопка удаления появляется при наведении справа, вместо значения и статуса.
            RectangleF delBtn = new RectangleF(rightEdge - 30, row.Y + 10, 30, 30);
            bool overDel = hover && delBtn.Contains(mouse);

            // Клик по строке — развернуть или свернуть подробности (регистрируем раньше
            // кнопки удаления, т.к. кликабельные области проверяются в обратном порядке).
            if (!overDel)
            {
                RectangleF hit = RectangleF.Intersect(row, listViewport);
                string tid = t.Id;
                clickables.Add(new Clickable
                {
                    Rect = hit,
                    Action = delegate
                    {
                        if (expandedId == tid) expandedId = null;
                        else { expandedId = tid; scrollToExpanded = true; }
                        Invalidate();
                    }
                });
            }

            if (hover)
            {
                bool dh = overDel;
                FillRound(g, delBtn, BtnRadius(delBtn), dh ? CRed : Color.FromArgb(light ? 34 : 46, CRed));
                DrawGlyph(g, "\uE74D", 13f, dh ? Color.White : CRed, delBtn);
                string sid = t.Id, sname = t.Name;
                clickables.Add(new Clickable { Rect = delBtn, Action = delegate { AskRemoveService(sid, sname); } });
            }
            else if (skel)
            {
                SkelBlock(g, new RectangleF(rightCol.X, rightCol.Y, rightCol.Width * 0.55f, 13), 6f);
                SkelBlock(g, new RectangleF(rightCol.X, rightCol.Y + 19, rightCol.Width * 0.75f, 10), 5f);
            }
            else
            {
                DrawStr(g, valueText, F(13, true), valueColor, new RectangleF(rightCol.X, rightCol.Y, rightCol.Width, 18), StringAlignment.Far, StringAlignment.Center);
                string statusLine = arrow.Length > 0 ? arrow + " " + status : status;
                DrawStr(g, statusLine, F(10.5f, true), statusColor, new RectangleF(rightCol.X, rightCol.Y + 17, rightCol.Width, 16), StringAlignment.Far, StringAlignment.Center);
            }

            // Раскрытая строка: под основной строкой выдвигается панель с подробностями.
            if (expanded) DrawRowDetails(g, row, r);
        }

        void DrawMiniBars(Graphics g, RectangleF area, Target t, CheckResult r)
        {
            const int slots = 12;
            const float bw = 2.2f, gap = 1.4f;
            float x0 = area.Right - (slots * bw + (slots - 1) * gap);

            List<double> vals;
            bool has = history.TryGetValue(t.Id, out vals) && vals != null && vals.Count > 0;
            if (!has)
            {
                Color pc = r != null ? CMiniProblem : CMiniPlaceholder;
                for (int i = 0; i < slots; i++)
                {
                    const float h = 3.5f;
                    FillRound(g, new RectangleF(x0 + i * (bw + gap), area.Bottom - h, bw, h), 1.2f, pc);
                }
                return;
            }

            double max = 1;
            foreach (double v in vals) if (v > max) max = v;

            Color color;
            if (r == null) color = CMiniPending;
            else if (r.Verdict == Verdicts.Ok) color = CMiniOk;
            else if (r.Verdict == Verdicts.Slow) color = CAmber;
            else if (Verdicts.IsBlocked(r.Verdict)) color = CRed;
            else color = CAmber;

            int offset = slots - vals.Count;
            for (int i = 0; i < vals.Count; i++)
            {
                float h = (float)(vals[i] / max * area.Height);
                if (h < 3f) h = 3f;
                FillRound(g, new RectangleF(x0 + (offset + i) * (bw + gap), area.Bottom - h, bw, h), 1.2f, color);
            }
        }
    }
}
