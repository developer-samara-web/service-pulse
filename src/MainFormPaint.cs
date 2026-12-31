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

        // Точная рамка ровно в 1 px: закрашенное кольцо между внешним контуром
        // и контуром, вжатым на 1 px внутрь (FillMode.Alternate). В отличие от
        // перьевой обводки не «расползается» за края и не даёт полупиксельного
        // ореола — линия всегда занимает один пиксель по краю фигуры.
        void StrokeRoundRing(Graphics g, RectangleF r, float radius, Color c)
        {
            if (r.Width < 3f || r.Height < 3f) return;
            RectangleF inner = new RectangleF(r.X + 1f, r.Y + 1f, r.Width - 2f, r.Height - 2f);
            using (var outer = RoundRect(r, radius))
            using (var hole = RoundRect(inner, Math.Max(0.5f, radius - 1f)))
            using (var path = new GraphicsPath())
            {
                path.AddPath(outer, false);
                path.AddPath(hole, false);
                using (var b = new SolidBrush(c)) g.FillPath(b, path);
            }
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
            // Фон и всё содержимое рисуются целиком в OnPaint (без мерцания).
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (!Visible || WindowState != FormWindowState.Normal) return;
            int w = ClientSize.Width, h = ClientSize.Height;
            if (w <= 0 || h <= 0) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Default;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            // Глубокий тёмно-синий фон с лёгким вертикальным градиентом.
            using (var bg = new LinearGradientBrush(new RectangleF(0, 0, w, h), CBgTop, CBgBottom, LinearGradientMode.Vertical))
                g.FillRectangle(bg, 0, 0, w, h);

            g.ScaleTransform(S, S);
            clickables.Clear();

            DrawTopBar(g);
            DrawVpnCard(g);
            DrawZapretCard(g);
            DrawSeparator(g);
            DrawToolbar(g);
            DrawWatchlist(g);
        }

        // Разделительные линии между блоками VPN/Zapret, строкой фильтров
        // и списком сервисов — волосяные (0.7 логического px), во всю ширину
        // контента (CardX..CardX+CardW).
        void DrawSeparator(Graphics g)
        {
            foreach (int sy in new[] { SepY, Sep2Y })
                FillRound(g, new RectangleF(CardX, sy, CardW, 0.7f), 0.35f, CCardBorder);
        }

        RectangleF TopButtonRect(int i)
        {
            // 0 — свернуть, 1 — закрыть; отступы как у карточек (14).
            // Тема, закрепление и обновления переехали на страницу настроек.
            return new RectangleF(W - 14 - (2 - i) * 28, 14, 28, 28);
        }

        void DrawTopBar(Graphics g)
        {
            EnsureAppIcon();
            if (appIconBmp != null)
                g.DrawImage(appIconBmp, 14f, 18f, 18, 18);
            DrawStr(g, Program.AppName, F(15, true), CText,
                    new RectangleF(38, 10, 240, 34));

            for (int i = 0; i < 2; i++)
            {
                RectangleF r = TopButtonRect(i);
                float br = BtnRadius(r);
                bool hover = r.Contains(mouse);
                if (hover) FillRound(g, r, br, i == 1 ? Color.FromArgb(229, 72, 77) : CRowHover);

                string glyph = i == 0 ? "\uE921" : "\uE8BB";
                Color gc = (i == 1 && hover) ? Color.White : (hover ? CText : CSub);
                DrawGlyph(g, glyph, 11f, gc, r);

                int idx = i;
                clickables.Add(new Clickable
                {
                    Rect = r,
                    Action = delegate
                    {
                        if (idx == 0) MinimizeWindow();
                        else HideToTray(true);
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
            StrokeRound(g, edge, UiRadius - 0.5f, CCardBorder, 1f);
        }

        // Правая квадратная кнопка блока (карандаш у VPN, перепроверка у Zapret).
        RectangleF CardIconBtnRect(RectangleF card)
        {
            return new RectangleF(card.Right - CardBtnRight - CardBtnW, card.Y + (card.Height - CardBtnH) / 2f, CardBtnW, CardBtnH);
        }

        // Тёмная скруглённая плитка с глифом слева в блоке (как плашка флага
        // в списке серверов референса): лёгкий оттенок и обводка в цвет статуса.
        void DrawCardIconTile(Graphics g, RectangleF card, string glyph, Color col, Color tint)
        {
            RectangleF tile = new RectangleF(card.X + CardIconX, card.Y + CardIconY, CardIconSize, CardIconSize);
            float r = 9f;
            FillRound(g, tile, r, Color.FromArgb(light ? 24 : 34, tint));
            StrokeRound(g, new RectangleF(tile.X + 0.5f, tile.Y + 0.5f, tile.Width - 1f, tile.Height - 1f),
                r - 0.5f, Color.FromArgb(light ? 46 : 60, tint), 1f);
            DrawGlyph(g, glyph, 16f, col, tile);
        }

        // Чип состояния рядом с заголовком блока: полупрозрачная плашка в цвет статуса.
        void DrawStateChip(Graphics g, float x, float y, string text, Color col)
        {
            Font fc = F(10f, true);
            float tw = Measure(g, text, fc).Width;
            RectangleF r = new RectangleF(x, y + 1f, tw + 16f, 18f);
            FillRound(g, r, 9f, Color.FromArgb(light ? 30 : 36, col));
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
                (int)Math.Round(a.A + (b.A - a.A) * t),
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
            FillRound(g, card, UiRadius, CCard);

            // Сколько дней осталось до даты из vpn_until.
            int? vpnDays = VpnDaysLeft();
            bool vpnOn = vpn.At != DateTime.MinValue && vpn.VpnOn;

            // Фон блока появляется только после первой пробы — до неё на его
            // месте скелетон, и прогресс подписки не должен «просвечивать» заранее.
            if (vpn.At != DateTime.MinValue)
                DrawVpnBackground(g, card, vpnDays, vpnOn);
            StrokeCardBorder(g, card);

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

            string stText = vpnBusy ? "переключение" : (vpnOn ? "включён" : "выключен");
            Color stCol = (vpnOn || vpnBusy) ? CAccent : CSub;
            string daysText = "";
            Color daysCol = CSub;
            if (vpnDays.HasValue)
            {
                int d = vpnDays.Value;
                if (d < 0) daysText = "срок истёк";
                else if (d == 0) daysText = "до конца сегодня";
                else daysText = "до конца " + d.ToString(CultureInfo.InvariantCulture) + " дн.";
                // В блоке VPN нет красного: срочные дни — акцентный синий.
                daysCol = d <= 7 ? CAccentText : CSub;
            }

            // Слева — плитка со щитом в цвет статуса и анимированной орбитой,
            // правее заголовок и чип состояния.
            DrawVpnIconTile(g, card, vpnOn, vpnBusy);

            float textX = card.X + CardTextX;
            float line1Y = card.Y + CardLine1Y;
            float line2Y = card.Y + CardLine2Y;

            // Строка 1: «VPN» + чип «включён/выключен» — как «Zapret» + чип в соседнем блоке.
            Font ft = F(13.5f, true);
            float titleW = Measure(g, "VPN", ft).Width;
            DrawStr(g, "VPN", ft, CText, new RectangleF(textX, line1Y, titleW + 4, 20));
            DrawStateChip(g, textX + titleW + 8f, line1Y, stText, stCol);

            RectangleF editBtn = CardIconBtnRect(card);

            // Пилюля «Включить/Отключить» слева от карандаша — только если найден
            // способ управления VPN (служба AmneziaWG/WireGuard или адаптер).
            // Оформление как у кнопок «Connect»/«Signout» в референсе: контурная
            // пилюля с цветным текстом, заливка — при наведении.
            VpnControlTarget ctl = vpn.Control;
            if (ctl != null && ctl.Kind != 0)
            {
                bool ctlOn = ctl.On;
                string pillText = vpnBusy ? "…" : (ctlOn ? "Отключить" : "Включить");
                float pillW = Math.Max(78f, Measure(g, pillText, F(11.5f, true)).Width + 28f);
                float btnY = card.Y + (card.Height - CardBtnH) / 2f;
                RectangleF pill = new RectangleF(editBtn.X - CardBtnGap - pillW, btnY, pillW, CardBtnH);
                vpnPillRect = pill;

                bool pillHover = !vpnBusy && pill.Contains(mouse);
                if (ctlOn && !vpnBusy) DrawAccentGhostPill(g, pill, pillText, pillHover);
                else if (vpnBusy) DrawNeutralPill(g, pill, pillText, false);
                else DrawAccentPill(g, pill, pillText, pillHover);
                if (!vpnBusy)
                {
                    VpnControlTarget snap = ctl;
                    clickables.Add(new Clickable { Rect = pill, Action = delegate { ToggleVpn(snap); } });
                }
            }

            // Строка 2: только остаток дней подписки (IP убран — не нужен).
            {
                Font fd = F(11);
                float maxRight = (vpnPillRect.IsEmpty ? editBtn.X : vpnPillRect.X) - 8f;
                if (daysText.Length > 0)
                    DrawSeg(g, daysText, fd, daysCol, textX, line2Y, maxRight);

                // Кнопка с «карандашом» справа — открывает страницу настроек VPN.
                bool eh = editBtn.Contains(mouse);
                if (eh) FillRound(g, editBtn, BtnRadius(editBtn), CInsetHover);
                DrawGlyph(g, "\uE70F", 12.5f, eh ? CText : CSub, editBtn);
                clickables.Add(new Clickable { Rect = editBtn, Action = delegate { OpenSettings(); } });
            }
        }

        // Плитка VPN с анимированной орбитой вокруг щита (только когда VPN
        // включён). Орбита целиком лежит внутри карточки, поэтому её не нужно
        // обрезать — на скруглённых углах нет пиксельных артефактов.
        void DrawVpnIconTile(Graphics g, RectangleF card, bool on, bool busy)
        {
            RectangleF tile = new RectangleF(card.X + CardIconX, card.Y + CardIconY, CardIconSize, CardIconSize);
            Color col = (on || busy) ? CAccent : CSub;
            float r = 9f;
            FillRound(g, tile, r, Color.FromArgb(light ? 24 : 34, col));
            StrokeRound(g, new RectangleF(tile.X + 0.5f, tile.Y + 0.5f, tile.Width - 1f, tile.Height - 1f),
                r - 0.5f, Color.FromArgb(light ? 46 : 60, col), 1f);
            DrawGlyph(g, "\uEA18", 16f, col, tile);
        }

        // Анимированный фон блока VPN: мягкий блик, пробегающий по карточке,
        // и синяя волнистая заливка остатка дней подписки. Все фигуры строятся
        // как точные скруглённые пути карточки (без SetClip), поэтому на углах
        // нет пиксельных артефактов.
        void DrawVpnBackground(Graphics g, RectangleF card, int? days, bool vpnOn)
        {
            float phase = wavePhase * 0.8f; // целый цикл за период wavePhase
            DrawVpnSheen(g, card, phase);
            if (!days.HasValue) return;

            int d = days.Value;
            float frac = d <= 0 ? 0.05f : (d >= 30 ? 1f : d / 30f);
            if (frac > 1f) frac = 1f;
            float baseX = card.X + card.Width * frac;
            float boost = vpnOn ? 1f : 0.72f;

            // Задняя волна чуть впереди основной — даёт глубину и плавность.
            float backX = Math.Min(card.Right - 2f, baseX + 8f);
            using (GraphicsPath back = BuildVpnWavePath(card, backX, phase + 1.15f, 3.4f, 0.15f, 4f))
            using (var bb = new SolidBrush(Color.FromArgb((int)((light ? 14 : 20) * boost), 74, 150, 255)))
                g.FillPath(bb, back);

            // Основная заливка: синий градиент от полупрозрачного слева
            // к более насыщенному у волнистого края.
            Color left = Color.FromArgb((int)((light ? 20 : 28) * boost), 47, 128, 237);
            Color right = Color.FromArgb((int)((light ? 58 : 88) * boost), 74, 150, 255);
            if (frac >= 0.999f)
            {
                using (GraphicsPath full = RoundRect(card, UiRadius))
                using (var br = new LinearGradientBrush(card, left, right, LinearGradientMode.Horizontal))
                    g.FillPath(br, full);
            }
            else
            {
                using (GraphicsPath fill = BuildVpnWavePath(card, baseX, phase, 3.2f, 0.15f, 3f))
                using (var br = new LinearGradientBrush(card, left, right, LinearGradientMode.Horizontal))
                    g.FillPath(br, fill);
            }

            // Светящаяся кромка волны: три полупрозрачных штриха разной ширины.
            if (frac < 0.999f)
            {
                using (var edge = new GraphicsPath())
                {
                    var pts = new List<PointF>();
                    for (float y = card.Y + 2f; y <= card.Bottom - 2f; y += 2.5f)
                        pts.Add(new PointF(ClampVpnWaveX(card, VpnWaveX(baseX, y, phase, 3.2f, 0.15f)), y));
                    if (pts.Count >= 2)
                    {
                        edge.AddLines(pts.ToArray());
                        DrawVpnEdge(g, edge, Color.FromArgb((int)((light ? 18 : 26) * boost), 74, 150, 255), 7f);
                        DrawVpnEdge(g, edge, Color.FromArgb((int)((light ? 36 : 50) * boost), 112, 176, 255), 3.4f);
                        DrawVpnEdge(g, edge, Color.FromArgb((int)((light ? 125 : 175) * boost), 145, 198, 255), 1.4f);
                    }
                }
            }

            // Частицы поднимаются вдоль кромки волны; на концах пути они
            // растворяются, поэтому цикл замкнут без рывка.
            if (frac < 0.999f)
            {
                float t0 = phase / 6.2831853f;
                for (int i = 0; i < 3; i++)
                {
                    float t = t0 + i / 3f;
                    t -= (float)Math.Floor(t);
                    float y = card.Bottom - 6f - t * (card.Height - 12f);
                    float x = ClampVpnWaveX(card, VpnWaveX(baseX, y, phase, 3.2f, 0.15f));
                    float fade = (float)Math.Sin(t * Math.PI);
                    if (fade <= 0.02f) continue;
                    float rad = 1.1f + 1.0f * fade;
                    using (var sb = new SolidBrush(Color.FromArgb((int)(fade * (light ? 90 : 130) * boost), 170, 212, 255)))
                        g.FillEllipse(sb, x - rad, y - rad, rad * 2f, rad * 2f);
                }
            }
        }

        // Мягкий синий блик, плавно проходящий слева направо поверх карточки.
        // Заливается точным скруглённым путём карточки — без обрезки по Region.
        void DrawVpnSheen(Graphics g, RectangleF card, float phase)
        {
            float c = (phase / 6.2831853f) * 0.75f;
            c -= (float)Math.Floor(c);
            float center = -0.35f + c * 1.7f;
            int maxA = light ? 24 : 42;
            var pos = new float[9];
            var cols = new Color[9];
            for (int i = 0; i < 9; i++)
            {
                float p = i / 8f;
                pos[i] = p;
                float dist = Math.Abs(p - center);
                float f = 1f - dist / 0.30f;
                if (f < 0f) f = 0f;
                int a = (int)Math.Round(maxA * f * f);
                cols[i] = Color.FromArgb(a, light ? 47 : 95, light ? 128 : 170, light ? 237 : 255);
            }
            var blend = new ColorBlend(9);
            blend.Positions = pos;
            blend.Colors = cols;
            using (GraphicsPath full = RoundRect(card, UiRadius))
            using (var br = new LinearGradientBrush(card, cols[0], cols[0], LinearGradientMode.Horizontal))
            {
                br.InterpolationColors = blend;
                g.FillPath(br, full);
            }
        }

        static float VpnWaveX(float baseX, float y, float phase, float amp, float k)
        {
            return baseX + amp * (float)Math.Sin(phase + y * k)
                 + amp * 0.35f * (float)Math.Sin(-phase + y * k * 0.6f + 0.8f);
        }

        float ClampVpnWaveX(RectangleF card, float x)
        {
            float minX = card.X + UiRadius + 0.5f;
            float maxX = card.Right - 1.5f;
            return x < minX ? minX : (x > maxX ? maxX : x);
        }

        // Точный контур заливки: дуга левого верхнего угла → верх → волна
        // сверху вниз → низ → дуга левого нижнего угла. Никакого клипа.
        GraphicsPath BuildVpnWavePath(RectangleF card, float baseX, float phase, float amp, float k, float step)
        {
            var pts = new List<PointF>();
            for (float y = card.Y; y < card.Bottom; y += step)
                pts.Add(new PointF(ClampVpnWaveX(card, VpnWaveX(baseX, y, phase, amp, k)), y));
            pts.Add(new PointF(ClampVpnWaveX(card, VpnWaveX(baseX, card.Bottom, phase, amp, k)), card.Bottom));

            float d = UiRadius * 2f;
            var p = new GraphicsPath();
            p.AddArc(card.X, card.Y, d, d, 180, 90);
            p.AddLine(card.X + UiRadius, card.Y, pts[0].X, pts[0].Y);
            p.AddLines(pts.ToArray());
            p.AddLine(pts[pts.Count - 1].X, card.Bottom, card.X + UiRadius, card.Bottom);
            p.AddArc(card.X, card.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        void DrawVpnEdge(Graphics g, GraphicsPath path, Color c, float width)
        {
            using (var pen = new Pen(c, width))
            {
                pen.LineJoin = LineJoin.Round;
                pen.StartCap = LineCap.Flat;
                pen.EndCap = LineCap.Flat;
                g.DrawPath(pen, path);
            }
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

            float pillsRight = (showSettings ? GearRect().X : RefreshRect().X) - 8f;
            float px = CardX;
            float py = ToolbarY + (ToolbarH - 28f) / 2f;
            if (showSettings)
            {
                // В настройках вместо фильтров — табы страницы.
                string[] tabNames = { "Общие", "VPN", "Zapret", "Обновления" };
                for (int i = 0; i < tabNames.Length; i++)
                {
                    string tn = tabNames[i];
                    bool active = settingsTab == i;
                    float w = Measure(g, tn, F(11.5f, true)).Width + 22f;
                    if (px + w > pillsRight) w = Math.Max(40f, pillsRight - px);
                    RectangleF tr = new RectangleF(px, py, w, 28f);
                    bool hov = tr.Contains(mouse);
                    float trR = BtnRadius(tr);
                    if (active) FillRound(g, tr, trR, CPillActiveBg);
                    else
                    {
                        FillRound(g, tr, trR, hov ? CRowHover : CRow);
                        StrokeRound(g, new RectangleF(tr.X + 0.5f, tr.Y + 0.5f, tr.Width - 1f, tr.Height - 1f),
                            Math.Max(2f, trR - 0.5f), hov ? CAccent : CRowBorder, 1f);
                    }
                    DrawStr(g, tn, F(11.5f, true),
                        active ? CPillActiveText : (hov ? CText : CSub),
                        tr, StringAlignment.Center, StringAlignment.Center);
                    int ti = i;
                    clickables.Add(new Clickable
                    {
                        Rect = tr,
                        Action = delegate { SetSettingsTab(ti); }
                    });
                    px += w + 7f;
                }
            }
            else
            {
                // Пилюли-фильтры: Все / Доступны / Проблемы (с числом сервисов).
                string[] keys = { "all", "ok", "problems" };
                string[] labels = { "Все " + total, "Доступны " + okCount, "Проблемы " + problems };
                for (int i = 0; i < keys.Length; i++)
                {
                    string key = keys[i];
                    bool active = filter == key;
                    float w = Measure(g, labels[i], F(11.5f, true)).Width + 22f;
                    if (px + w > pillsRight) w = Math.Max(40f, pillsRight - px);
                    RectangleF pr = new RectangleF(px, py, w, 28f);
                    bool hov = pr.Contains(mouse);
                    float prR = BtnRadius(pr);
                    if (active) FillRound(g, pr, prR, CPillActiveBg);
                    else
                    {
                        FillRound(g, pr, prR, hov ? CRowHover : CRow);
                        StrokeRound(g, new RectangleF(pr.X + 0.5f, pr.Y + 0.5f, pr.Width - 1f, pr.Height - 1f),
                            Math.Max(2f, prR - 0.5f), hov ? CAccent : CRowBorder, 1f);
                    }
                    DrawStr(g, labels[i], F(11.5f, true),
                        active ? CPillActiveText : (hov ? CText : CSub),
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
            }

            // Кнопка обновления: перепроверяет и VPN, и сервисы (в настройках скрыта).
            if (!showSettings)
            {
                RectangleF rb = RefreshRect();
                bool rh = rb.Contains(mouse);
                FillRound(g, rb, BtnRadius(rb), rh && !running ? CRowHover : CRow);
                StrokeRound(g, new RectangleF(rb.X + 0.5f, rb.Y + 0.5f, rb.Width - 1f, rb.Height - 1f),
                    Math.Max(2f, BtnRadius(rb) - 0.5f), rh && !running ? CAccent : CRowBorder, 1f);
                float rc = rb.Width / 2f;
                GraphicsState saved = g.Save();
                g.TranslateTransform(rb.X + rc, rb.Y + rc);
                if (running) g.RotateTransform(spinAngle);
                Color ric = running ? CAccent : (rh ? CText : CSub);
                DrawGlyph(g, "\uE72C", 13f, ric, new RectangleF(-rc, -rc, rb.Width, rb.Height));
                g.Restore(saved);
                if (!running) clickables.Add(new Clickable
                {
                    Rect = rb,
                    Action = delegate { ProbeVpnAsync(); StartCheck(); }
                });
            }

            // Шестерёнка — страница настроек; в настройках становится «назад».
            RectangleF gr = GearRect();
            bool gh = gr.Contains(mouse);
            FillRound(g, gr, BtnRadius(gr), gh ? CRowHover : CRow);
            StrokeRound(g, new RectangleF(gr.X + 0.5f, gr.Y + 0.5f, gr.Width - 1f, gr.Height - 1f),
                Math.Max(2f, BtnRadius(gr) - 0.5f), gh ? CAccent : CRowBorder, 1f);
            DrawGlyph(g, showSettings ? "\uE72B" : "\uE713", showSettings ? 10f : 13f,
                gh ? CText : CSub, gr);
            clickables.Add(new Clickable
            {
                Rect = gr,
                Action = delegate { if (showSettings) CloseSettings(); else ToggleSettings(); }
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

            // Кнопки справа: [Включить / Отмена / Отключить / Повторить] [перепроверить]
            float btnY = card.Y + (card.Height - CardBtnH) / 2f;
            RectangleF retest = CardIconBtnRect(card);
            string pillText = busy ? "Отмена" : (active ? "Отключить" : (failed ? "Повторить" : "Включить"));
            float pillW = Math.Max(78f, Measure(g, pillText, F(11.5f, true)).Width + 28f);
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
            Font ft = F(13.5f, true);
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
                // Активная стратегия, а если обход выключен — последняя
                // сохранённая (cfg.Settings.ZapretStrategy).
                string last = z.Strategy.Length > 0 ? z.Strategy
                    : (cfg != null ? cfg.Settings.ZapretStrategy ?? "" : "");
                detail = last.Length > 0 ? last : "Обход блокировок";
            }
            DrawStr(g, detail, F(11), CSub, new RectangleF(textX, line2Y, textW, 16));

            // Кнопка перепроверки: доступна, когда стратегия уже активна или подбор не удался.
            bool canRetest = active || failed;
            bool retestHover = canRetest && retest.Contains(mouse);
            if (canRetest && retestHover) FillRound(g, retest, BtnRadius(retest), CInsetHover);
            Color retestFg = !canRetest ? CMuted : (retestHover ? CText : CSub);
            DrawGlyph(g, "\uE72C", 13f, retestFg, retest);
            if (canRetest)
                clickables.Add(new Clickable { Rect = retest, Action = delegate { RetestZapret(); } });

            // Основная кнопка: включить / отменить подбор / отключить / повторить.
            // Контурная пилюля как у VPN: синяя для действия, красная — «Отключить».
            bool pillHover = pill.Contains(mouse);
            if (busy) DrawNeutralPill(g, pill, pillText, pillHover);
            else if (active) DrawDangerPill(g, pill, pillText, pillHover);
            else DrawAccentPill(g, pill, pillText, pillHover);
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
        // Боковые поля 20 px совпадают с заголовком и кнопкой «добавить»,
        // чтобы строки стояли ровно по одной вертикали с шапкой карточки.
        RectangleF ListRect()
        {
            RectangleF card = WatchlistCardRect();
            float top = card.Y + ListHeaderH;
            return new RectangleF(card.X + 20, top, card.Width - 40, card.Bottom - ListBottomPad - top);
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
            return new RectangleF(card.Right - 20 - 28, card.Y + 11, 28, 28);
        }

        void DrawFormHeaderButton(Graphics g, RectangleF r, string glyph, float glyphPx, Action action)
        {
            bool hover = r.Contains(mouse);
            float br = BtnRadius(r);
            FillRound(g, r, br, hover ? CRowHover : CRow);
            StrokeRound(g, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f),
                Math.Max(2f, br - 0.5f), hover ? CAccent : CRowBorder, 1f);
            DrawGlyph(g, glyph, glyphPx, hover ? CText : CSub, r);
            clickables.Add(new Clickable { Rect = r, Action = action });
        }

        void DrawFormInputBg(Graphics g, RectangleF fr, bool focused, bool error)
        {
            FillRound(g, fr, 10f, CFieldBg);
            Color bc = error ? CRed : (focused ? CAccent : CFieldBorder);
            StrokeRound(g, fr, 10f, bc, focused || error ? 1.4f : 1f);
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
            // Поля ввода — обычные дочерние TextBox/Label поверх неклиентской
            // отрисовки: их рисует сама Windows (настоящий ClearType, каретка,
            // выделение и placeholder), поэтому дублировать текст здесь не нужно.
            return;
#pragma warning disable 0162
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
            FillRound(g, btn, BtnRadius(btn), hover ? CAccentHover : CAccent);
            DrawStr(g, text, F(12, true), Color.White, btn, StringAlignment.Center, StringAlignment.Center);
            clickables.Add(new Clickable { Rect = btn, Action = action });
        }

        void DrawFormSecondaryButton(Graphics g, RectangleF btn, string text, Action action)
        {
            bool hover = btn.Contains(mouse);
            FillRound(g, btn, BtnRadius(btn), hover ? CRowHover : CRow);
            StrokeRound(g, new RectangleF(btn.X + 0.5f, btn.Y + 0.5f, btn.Width - 1f, btn.Height - 1f),
                Math.Max(2f, BtnRadius(btn) - 0.5f), hover ? CAccent : CRowBorder, 1f);
            DrawStr(g, text, F(12, true), hover ? CText : CSub,
                    btn, StringAlignment.Center, StringAlignment.Center);
            clickables.Add(new Clickable { Rect = btn, Action = action });
        }

        // Пилюли-действия в стиле референса: тёмная подложка, цветная обводка
        // и текст в цвет обводки; при наведении заливаются цветом, текст белый.
        void DrawAccentPill(Graphics g, RectangleF pill, string text, bool hover)
        {
            float r = BtnRadius(pill);
            if (hover) FillRound(g, pill, r, CAccent);
            RectangleF edge = new RectangleF(pill.X + 0.75f, pill.Y + 0.75f, pill.Width - 1.5f, pill.Height - 1.5f);
            StrokeRound(g, edge, Math.Max(2f, r - 0.75f), CAccent, 1.5f);
            DrawStr(g, text, F(11.5f, true), hover ? Color.White : CAccentText, pill,
                    StringAlignment.Center, StringAlignment.Center);
        }

        void DrawDangerPill(Graphics g, RectangleF pill, string text, bool hover)
        {
            float r = BtnRadius(pill);
            if (hover) FillRound(g, pill, r, CRed);
            RectangleF edge = new RectangleF(pill.X + 0.75f, pill.Y + 0.75f, pill.Width - 1.5f, pill.Height - 1.5f);
            StrokeRound(g, edge, Math.Max(2f, r - 0.75f), CRed, 1.5f);
            DrawStr(g, text, F(11.5f, true), hover ? Color.White : CRed, pill,
                    StringAlignment.Center, StringAlignment.Center);
        }

        // Контурная синяя пилюля для VPN в состоянии «включён»: без красного,
        // в цвет кнопок; при наведении заливается акцентом.
        void DrawAccentGhostPill(Graphics g, RectangleF pill, string text, bool hover)
        {
            float r = BtnRadius(pill);
            FillRound(g, pill, r, hover ? CAccentHover : Color.FromArgb(light ? 18 : 28, CAccent));
            RectangleF edge = new RectangleF(pill.X + 0.75f, pill.Y + 0.75f, pill.Width - 1.5f, pill.Height - 1.5f);
            StrokeRound(g, edge, Math.Max(2f, r - 0.75f), hover ? CAccentHover : CAccent, 1.5f);
            DrawStr(g, text, F(11.5f, true), hover ? Color.White : CAccentText, pill,
                    StringAlignment.Center, StringAlignment.Center);
        }

        void DrawNeutralPill(Graphics g, RectangleF pill, string text, bool hover)
        {
            float r = BtnRadius(pill);
            FillRound(g, pill, r, hover ? CInsetHover : CInset);
            RectangleF edge = new RectangleF(pill.X + 0.5f, pill.Y + 0.5f, pill.Width - 1f, pill.Height - 1f);
            StrokeRound(g, edge, Math.Max(2f, r - 0.5f), hover ? CAccent : CRowBorder, 1f);
            DrawStr(g, text, F(11.5f, true), hover ? CText : CSub, pill,
                    StringAlignment.Center, StringAlignment.Center);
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
                    new RectangleF(x, card.Y + 11, 260, 28));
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

        // Лениво загружает иконку в bitmap 128×128: встроенный logo.png
        // (ресурс app-logo.png, собирается build.py), иначе — из exe.
        void EnsureAppIcon()
        {
            if (appIconBmp != null) return;
            try
            {
                using (System.IO.Stream s = System.Reflection.Assembly.GetExecutingAssembly()
                        .GetManifestResourceStream("app-logo.png"))
                {
                    if (s != null)
                    {
                        using (Bitmap src = new Bitmap(s))
                            appIconBmp = ResizeBitmap(src, 128);
                        return;
                    }
                }
            }
            catch { }
            try
            {
                using (Icon ic = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
                using (Bitmap src = ic.ToBitmap())
                    appIconBmp = ResizeBitmap(src, 128);
            }
            catch { appIconBmp = new Bitmap(64, 64); }
        }

        static Bitmap ResizeBitmap(Bitmap src, int size)
        {
            var bmp = new Bitmap(size, size);
            using (Graphics ig = Graphics.FromImage(bmp))
            {
                ig.InterpolationMode = InterpolationMode.HighQualityBicubic;
                ig.PixelOffsetMode = PixelOffsetMode.HighQuality;
                ig.DrawImage(src, 0, 0, size, size);
            }
            return bmp;
        }

        // Верх контентной области страницы настроек: шапка карточки на
        // страницах настроек не рисуется (кнопка «назад» — в строке фильтров),
        // поэтому контент начинается сразу под верхней кромкой карточки
        // с тем же отступом 15 px, что и по бокам.
        float SetContentTop(RectangleF card)
        {
            return card.Y + 15f;
        }

        // Высота видимой области контента настроек (под табами, над нижним отступом).
        float setContentH;
        float SetViewportH()
        {
            RectangleF card = WatchlistCardRect();
            return card.Bottom - 12f - SetContentTop(card);
        }

        // Высота календаря на вкладке «VPN»: ячейки тянутся на всю ширину
        // контента, высота строки — 0.58 от ширины ячейки (плоские ячейки,
        // чтобы календарь не наезжал на кнопку «Сохранить»).
        float CalendarCellW(float w) { return (w - 12f) / 7f; }
        float CalendarHeight(float w) { return 12f + 26f + 14f + 6f * CalendarCellW(w) * 0.58f; }

        // Прогресс анимации свитчей (0 — выкл, 1 — вкл); ключ — id строки.
        readonly Dictionary<string, float> switchAnim = new Dictionary<string, float>();

        // Свитч в стиле референса: скруглённая «капсула» 44×24, ползунок
        // плавно ездит слева направо; трек и обводка перекрашиваются
        // по ходу анимации (t — интерполированная позиция 0..1).
        void DrawRefSwitch(Graphics g, RectangleF r, float t)
        {
            if (t < 0f) t = 0f; if (t > 1f) t = 1f;
            float trackR = r.Height / 2f;
            Color trackOff = light ? Color.FromArgb(212, 223, 236) : Color.FromArgb(242, 246, 252);
            Color trackOffEdge = light ? Color.FromArgb(188, 202, 220) : Color.White;
            Color trackOnEdge = light ? Color.FromArgb(150, 47, 128, 237) : Color.FromArgb(180, 110, 176, 255);

            // Мягкое акцентное свечение под треком — заметно при включении.
            if (t > 0.01f)
                FillRound(g, new RectangleF(r.X - 3f, r.Y - 2f, r.Width + 6f, r.Height + 4f),
                    trackR + 3f, Color.FromArgb((int)(44 * t), CAccent));

            // Трек: выкл — плоский нейтральный, вкл — вертикальный градиент
            // от затемнённого акцента сверху к основному снизу.
            Color gradTop = LerpColor(trackOff, LerpColor(CAccent, Color.Black, 0.28f), t);
            Color gradBot = LerpColor(trackOff, CAccent, t);
            using (GraphicsPath tp = RoundRect(r, trackR))
            using (var lb = new LinearGradientBrush(r, gradTop, gradBot, LinearGradientMode.Vertical))
                g.FillPath(lb, tp);

            // Глянец: полупрозрачная светлая полоса у верхней кромки трека,
            // проявляется вместе с включением.
            if (t > 0.01f)
            {
                FillRound(g, new RectangleF(r.X + 3f, r.Y + 1.5f, r.Width - 6f, r.Height * 0.38f),
                    Math.Max(2f, trackR - 2.5f), Color.FromArgb((int)(64 * t), 255, 255, 255));
            }

            // Обводка трека: нейтральная → акцентная по ходу анимации.
            StrokeRound(g, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f),
                Math.Max(2f, trackR - 0.5f), LerpColor(trackOffEdge, trackOnEdge, t), 1f);

            float knobD = r.Height - 4f;
            float knobX0 = r.X + 2f;
            float knobX1 = r.Right - 2f - knobD;
            float knobX = knobX0 + (knobX1 - knobX0) * t;
            float knobY = r.Y + 2f;
            RectangleF knob = new RectangleF(knobX, knobY, knobD, knobD);

            // Тень ползунка — мягкая, чуть смещена вниз.
            using (var sb = new SolidBrush(Color.FromArgb(55, 10, 20, 40)))
                g.FillEllipse(sb, knobX + 0.5f, knobY + 1.5f, knobD, knobD);

            Color knobOff = light ? Color.White : Color.FromArgb(212, 224, 238);
            Color knobOn = light ? Color.White : CBg;
            using (var kb = new SolidBrush(LerpColor(knobOff, knobOn, t)))
                g.FillEllipse(kb, knob);

            // Кольцо ползунка и галочка «включено» внутри него.
            Color ringOff = light ? Color.FromArgb(170, 188, 206) : Color.FromArgb(150, 180, 200, 220);
            Color ringOn = light ? Color.FromArgb(150, 47, 128, 237) : Color.FromArgb(180, 110, 176, 255);
            using (var kp = new Pen(LerpColor(ringOff, ringOn, t), 1f))
                g.DrawEllipse(kp, knob);
            if (t > 0.35f)
                DrawGlyph(g, "\uE73E", knobD * 0.52f,
                    Color.FromArgb((int)(255 * Math.Min(1f, (t - 0.35f) / 0.4f)), CAccent),
                    new RectangleF(knob.X + knobD * 0.18f, knob.Y + knobD * 0.18f,
                        knobD * 0.64f, knobD * 0.64f));
        }

        // Строка-переключатель настроек: подпись + описание слева, switch справа.
        // Анимация ползунка ~200 мс с плавным разгоном/торможением (smoothstep);
        // кадры даёт общий animTimer (Invalidate каждые 45 мс).
        void DrawToggleRow(Graphics g, RectangleF r, string key, string title, string sub, bool on, Action action)
        {
            bool hov = r.Contains(mouse);
            FillRound(g, r, 10f, hov ? CRowHover : CRow);
            StrokeRound(g, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f),
                9.5f, hov ? CAccent : CRowBorder, 1f);
            DrawStr(g, title, F(12.5f, true), CText,
                    new RectangleF(r.X + 16, r.Y + 7, r.Width - 92, 18));
            if (!string.IsNullOrEmpty(sub))
                DrawStr(g, sub, F(10), CMuted,
                        new RectangleF(r.X + 16, r.Y + 26, r.Width - 92, 14));
            RectangleF sw = new RectangleF(r.Right - 16 - 44, r.Y + (r.Height - 24f) / 2f, 44, 24f);

            float target = on ? 1f : 0f;
            float cur;
            if (!switchAnim.TryGetValue(key, out cur)) cur = target;
            if (cur != target)
            {
                const float step = 0.22f; // ~5 кадров по 45 мс
                cur = cur < target ? Math.Min(target, cur + step) : Math.Max(target, cur - step);
                switchAnim[key] = cur;
            }
            float tt = cur * cur * (3f - 2f * cur); // smoothstep
            DrawRefSwitch(g, sw, tt);
            clickables.Add(new Clickable { Rect = r, Action = action });
        }

        void DrawSettingsPage(Graphics g, RectangleF card)
        {
            const float pad = 15f;
            float w = card.Width - pad * 2f;
            float x = card.X + pad;

            // Заголовок не рисуется: кнопка «назад» и табы — в строке
            // фильтров (DrawToolbar), контент начинается сразу под шапкой.
            float ct = SetContentTop(card);
            if (settingsTab == 0) DrawGeneralTab(g, card, x, w, ct);
            else if (settingsTab == 1) DrawVpnTab(g, card, x, w, ct);
            else if (settingsTab == 2) DrawZapretTab(g, card, x, w, ct);
            else DrawUpdatesTab(g, card, x, w, ct);
        }

        // Вкладка «Общие»: тема, автозапуск, поверх всех окон.
        void DrawGeneralTab(Graphics g, RectangleF card, float x, float w, float ct)
        {
            const float rowH = 48f, gap = 8f;

            // Тема: включённый свитч — светлая тема.
            DrawToggleRow(g, new RectangleF(x, ct, w, rowH), "theme",
                "Тема", light ? "Светлая" : "Тёмная", light,
                delegate { SetThemeMode(!light); });

            DrawToggleRow(g, new RectangleF(x, ct + (rowH + gap), w, rowH), "autostart",
                "Автозапуск", "Запускать при входе в Windows", autostartOn,
                delegate { ToggleAutostart(); });

            DrawToggleRow(g, new RectangleF(x, ct + (rowH + gap) * 2f, w, rowH), "pin",
                "Поверх всех окон", "Показывать поверх других окон", pinOnTop,
                delegate { TogglePin(); });
        }

        // Вкладка «VPN»: календарь выбора даты подписки — всегда открыт,
        // на всю ширину контента и во всю высоту, оставшуюся между верхом
        // контента и кнопкой «Сохранить» (подписей нет, дата хранится в
        // untilText). Отступы календаря до кнопки и до верха симметричны.
        void DrawVpnTab(Graphics g, RectangleF card, float x, float w, float ct)
        {
            float viewH = SetViewportH();
            float btnTop = card.Bottom - 15f - FormBtnH;

            // Контент в клипе области просмотра со сдвигом setScroll.
            // Клип заканчивается у низа вьюпорта — скроллящийся контент
            // не должен уходить под кнопку «Сохранить».
            GraphicsState st = g.Save();
            RectangleF view = new RectangleF(x - 8f, ct - 6f, w + 16f, viewH + 6f);
            g.SetClip(view);
            g.TranslateTransform(0f, -setScroll);

            // Сообщение об ошибке/сохранении — в строке над календарём;
            // без него календарь начинается сразу под верхней кромкой
            // контента (отступ до карточки — общие 15 px).
            string msg = setErrorText.Length > 0 ? setErrorText : setSavedHint;
            float calTop = ct + (msg.Length > 0 ? 18f : 0f);
            if (msg.Length > 0)
            {
                Color mc = setErrorText.Length > 0 ? CRed : CGreen;
                DrawStr(g, msg, F(10.5f), mc, new RectangleF(x, ct, w, 15));
            }

            // Снизу — симметричные 15 px до кнопки «Сохранить».
            float calH = Math.Max(160f, btnTop - 15f - calTop);
            RectangleF calPanel = new RectangleF(x, calTop, w, calH);
            DrawCalendarPanel(g, calPanel);

            setContentH = calPanel.Bottom - ct + 15f;
            float maxSet = Math.Max(0, setContentH - viewH);
            if (setScroll > maxSet) setScroll = maxSet;
            if (setScroll < 0) setScroll = 0;
            g.Restore(st);

            // Тонкий скроллбар справа, если контент не влезает.
            if (maxSet > 0.5f)
            {
                float trackX = card.Right - 14f;
                float thumbH = Math.Max(30f, viewH * viewH / setContentH);
                float thumbY = ct + (setScroll / maxSet) * (viewH - thumbH);
                FillRound(g, new RectangleF(trackX, ct, 4f, viewH), 2f, CScrollTrack);
                FillRound(g, new RectangleF(trackX, thumbY, 4f, thumbH), 2f, CScrollThumb);
            }

            // «Сохранить» — у нижнего края видимой области, отступ как по бокам (20).
            DrawFormPrimaryButton(g,
                new RectangleF(x, btnTop, w, FormBtnH),
                "Сохранить", delegate { SaveSettings(); });
        }

        // Вкладка «Zapret»: встроенный список стратегий (со скроллом при
        // переполнении), автоподбор, предупреждение про VPN и «Сохранить».
        void DrawZapretTab(Graphics g, RectangleF card, float x, float w, float ct)
        {
            setContentH = SetViewportH(); // скроллится только внутренний список
            float btnTop = card.Bottom - 15f - FormBtnH;

            // Список стратегий — строки во всю ширину контента, как список
            // сервисов на главной: без общей подложки, с hover-заливкой.
            // От верхней кромки контента до предупреждения и кнопки,
            // визуального скроллбара нет — прокрутка колесом мыши.
            float listTop = ct;
            float warnY = btnTop - 12f - 30f;
            float listBottom = warnY - 8f;
            int n = StratDropCount();
            float contentH = n * (StratItemH + StratItemGap) - StratItemGap;
            float listViewH = Math.Max(60f, listBottom - listTop);
            RectangleF listRegion = new RectangleF(x, listTop, w, listViewH);
            stratListViewH = listViewH;
            stratListRect = listRegion;

            // Эффективный выбор: отложенный в списке либо сохранённый.
            string cur = stratPending ?? (cfg.Settings.ZapretStrategy ?? "");
            Dictionary<string, bool> sres = zapret != null ? zapret.StrategyResults() : null;
            if (sres == null || sres.Count == 0) sres = cfg.Settings.ZapretResults;
            float maxScroll = Math.Max(0f, contentH - listViewH);
            if (stratScroll > maxScroll) stratScroll = maxScroll;
            if (stratScroll < 0) stratScroll = 0;

            int stratCount = ZapretStrategies.All.Length;

            // Строки внутри клипа области списка; «Автоподбор» — последним,
            // отделён разделителем.
            GraphicsState st = g.Save();
            g.SetClip(listRegion);
            float iy = listTop - stratScroll;
            for (int i = 0; i < n; i++)
            {
                bool isAuto = i == stratCount;
                string name = isAuto ? "" : ZapretStrategies.All[i].Name;
                string label = isAuto ? "Автоподбор" : name;
                float ry = iy + i * (StratItemH + StratItemGap);
                RectangleF ir = new RectangleF(x, ry, w, StratItemH);
                if (ir.Bottom < listTop || ir.Y > listBottom) continue;

                if (isAuto)
                {
                    float sy = ir.Y - StratItemGap / 2f;
                    using (var dp = new Pen(CRowBorder, 1f))
                        g.DrawLine(dp, x, sy, x + w, sy);
                }

                // Кликабельная и hover-область обрезаются по видимому
                // региону списка.
                RectangleF hit = RectangleF.Intersect(ir, listRegion);
                bool hov = hit.Contains(mouse);
                bool sel = isAuto ? cur.Length == 0 : name == cur;
                // Подложка строки: у всех полупрозрачная, как у строк
                // сервисов; hover — плотнее, выбранная — акцентная.
                FillRound(g, ir, 10f, CRow);
                if (sel) FillRound(g, ir, 10f, Color.FromArgb(light ? 30 : 44, CAccent));
                else if (hov) FillRound(g, ir, 10f, CRowHover);
                DrawStr(g, label, F(12.5f, sel), sel ? CAccent : CText,
                        new RectangleF(ir.X + 14, ir.Y, ir.Width - 100, ir.Height),
                        StringAlignment.Near, StringAlignment.Center);
                // Статус стратегии справа: точка + «работает»/«не работает».
                // Правая кромка текста — Right-48, чтобы не заходить под
                // галочку выбора и скроллбар.
                if (!isAuto && sres != null)
                {
                    bool okRes;
                    if (sres.TryGetValue(name, out okRes))
                    {
                        Color sc = okRes ? CGreen : CRed;
                        string stxt = okRes ? "работает" : "не работает";
                        float tw = Measure(g, stxt, F(10.5f)).Width;
                        float dotX = ir.Right - 48f - tw - 14f;
                        float dotY = ir.Y + ir.Height / 2f - 3f;
                        using (var db = new SolidBrush(sc))
                            g.FillEllipse(db, dotX, dotY, 6f, 6f);
                        DrawStr(g, stxt, F(10.5f), CSub,
                                new RectangleF(dotX + 10, ir.Y, tw + 4, ir.Height),
                                StringAlignment.Near, StringAlignment.Center);
                    }
                }
                if (sel)
                    DrawGlyph(g, "\uE73E", 13f, CAccent,
                            new RectangleF(ir.Right - 40, ir.Y, 20, ir.Height));
                string sn = name;
                clickables.Add(new Clickable { Rect = hit, Action = delegate { SelectStrategy(sn); } });
            }
            g.Restore(st);

            // Предупреждение: с включённым VPN автоподбор работает некорректно.
            DrawStr(g, "При включённом VPN автоподбор может работать", F(10.5f), CAmber,
                    new RectangleF(x, warnY, w, 15), StringAlignment.Center, StringAlignment.Center);
            DrawStr(g, "некорректно — сначала отключите VPN.", F(10.5f), CAmber,
                    new RectangleF(x, warnY + 15, w, 15), StringAlignment.Center, StringAlignment.Center);

            // «Сохранить» — у нижнего края видимой области, отступ как по бокам (20).
            DrawFormPrimaryButton(g,
                new RectangleF(x, btnTop, w, FormBtnH),
                "Сохранить", SaveZapretTab);
        }

        // ------------------------------------------------------------------
        // Список стратегий zapret — встроен во вкладку «Обходы», скроллится
        // колесом мыши над панелью (stratListRect) и рисует свой скроллбар.
        // ------------------------------------------------------------------

        const float StratItemH = 42f, StratItemGap = 4f;

        int StratDropCount() { return ZapretStrategies.All.Length + 1; } // + «Автоподбор»

        // Календарь даты подписки — всегда открыт на вкладке «VPN», занимает
        // переданный прямоугольник (на всю ширину контента). Рисуется внутри
        // прокручиваемого контента, поэтому кликабельные области и hover
        // считаются со сдвигом setScroll (координаты вьюпорта).
        void DrawCalendarPanel(Graphics g, RectangleF panel)
        {
            const float pad = 6f, headH = 26f, dowH = 14f;
            float cw = (panel.Width - pad * 2f) / 7f;
            PointF mc = new PointF(mouse.X, mouse.Y + setScroll); // мышь в координатах контента

            FillRound(g, panel, 10f, CCardInset);
            StrokeRound(g, panel, 10f, CRowBorder, 1f);

            string[] months = { "Январь", "Февраль", "Март", "Апрель", "Май", "Июнь",
                "Июль", "Август", "Сентябрь", "Октябрь", "Ноябрь", "Декабрь" };
            string[] dows = { "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс" };

            // Шапка: ‹ Месяц Год ›.
            float hy = panel.Y + pad;
            RectangleF prevR = new RectangleF(panel.X + pad, hy, 26, headH - 4);
            RectangleF nextR = new RectangleF(panel.Right - pad - 26, hy, 26, headH - 4);
            DrawStr(g, "‹", F(15, true), CSub, prevR, StringAlignment.Center, StringAlignment.Center);
            DrawStr(g, "›", F(15, true), CSub, nextR, StringAlignment.Center, StringAlignment.Center);
            DrawStr(g, months[calMonth.Month - 1] + " " + calMonth.Year, F(12, true), CText,
                    new RectangleF(prevR.Right + 4, hy, nextR.X - prevR.Right - 8, headH - 4),
                    StringAlignment.Center, StringAlignment.Center);
            clickables.Add(new Clickable
            {
                Rect = new RectangleF(prevR.X, prevR.Y - setScroll, prevR.Width, prevR.Height),
                Action = delegate { calMonth = calMonth.AddMonths(-1); Invalidate(); }
            });
            clickables.Add(new Clickable
            {
                Rect = new RectangleF(nextR.X, nextR.Y - setScroll, nextR.Width, nextR.Height),
                Action = delegate { calMonth = calMonth.AddMonths(1); Invalidate(); }
            });

            // Дни недели.
            float gy = hy + headH;
            for (int i = 0; i < 7; i++)
                DrawStr(g, dows[i], F(10, true), CMuted,
                        new RectangleF(panel.X + pad + i * cw, gy, cw, dowH),
                        StringAlignment.Center, StringAlignment.Center);

            // Дни месяца.
            DateTime sel;
            bool hasSel = DateTime.TryParse((untilText ?? "").Trim(), out sel);
            DateTime first = new DateTime(calMonth.Year, calMonth.Month, 1);
            int offset = ((int)first.DayOfWeek + 6) % 7; // Пн = 0
            int days = DateTime.DaysInMonth(calMonth.Year, calMonth.Month);
            float dy = gy + dowH;
            // Ячейки тянутся по высоте: сетка занимает всю панель до нижнего
            // поля, пропорция ширины/высоты не фиксирована.
            int rows = (offset + days + 6) / 7;
            float ch = Math.Max(24f, (panel.Bottom - pad - dy) / rows);
            for (int d = 1; d <= days; d++)
            {
                int idx = offset + d - 1;
                int col = idx % 7, rowI = idx / 7;
                RectangleF cr = new RectangleF(panel.X + pad + col * cw + 1.5f,
                    dy + rowI * ch + 1.5f, cw - 3f, ch - 3f);
                DateTime day = new DateTime(calMonth.Year, calMonth.Month, d);
                bool isSel = hasSel && sel.Date == day;
                bool isToday = day == DateTime.Today;
                if (isSel)
                {
                    FillRound(g, cr, 8f, CAccent);
                    DrawStr(g, d.ToString(), F(11.5f, true), Color.White, cr,
                            StringAlignment.Center, StringAlignment.Center);
                }
                else
                {
                    bool hov = cr.Contains(mc);
                    if (hov) FillRound(g, cr, 8f, light ? CInsetHover : CMenuHover);
                    DrawStr(g, d.ToString(), F(11.5f, isToday), isToday ? CAccent : CText, cr,
                            StringAlignment.Center, StringAlignment.Center);
                }
                DateTime pick = day;
                clickables.Add(new Clickable
                {
                    Rect = new RectangleF(cr.X, cr.Y - setScroll, cr.Width, cr.Height),
                    Action = delegate { PickDate(pick); }
                });
            }
        }

        // Вкладка «Обновления»: иконка + название + версия, статус проверки
        // и большая кнопка «Обновить» (или «Проверить», если обновлений нет).
        void DrawUpdatesTab(Graphics g, RectangleF card, float x, float w, float ct)
        {
            // Иконка приложения 128×128 по центру.
            EnsureAppIcon();
            float ix = x + (w - 128f) / 2f;
            if (appIconBmp != null)
                g.DrawImage(appIconBmp, ix, ct + 8, 128, 128);

            DrawStr(g, Program.AppName, F(17, true), CText,
                    new RectangleF(x, ct + 144, w, 26), StringAlignment.Center, StringAlignment.Center);
            string ver = "Версия " + (BuildInfo.Version != "unknown" ? BuildInfo.Version : "dev");
            DrawStr(g, ver, F(11), CSub,
                    new RectangleF(x, ct + 168, w, 18), StringAlignment.Center, StringAlignment.Center);
            DrawStr(g, "Панель управления сетевыми сервисами:", F(10.5f), CMuted,
                    new RectangleF(x, ct + 188, w, 15), StringAlignment.Center, StringAlignment.Center);
            DrawStr(g, "проверка доступности, VPN и обход блокировок.", F(10.5f), CMuted,
                    new RectangleF(x, ct + 203, w, 15), StringAlignment.Center, StringAlignment.Center);

            // Статус проверки.
            float sy = ct + 232;
            string status;
            Color statusCol = CSub;
            if (updState == 1) status = "Проверка обновлений…";
            else if (updState == 2) { status = "Установлена последняя версия."; statusCol = CGreen; }
            else if (updState == 3) { status = "Доступна версия " + (updInfo != null && updInfo.Tag != null ? updInfo.Tag : "") + "."; statusCol = CAccent; }
            else if (updState == 4) { status = "Не удалось проверить — нет связи с github.com."; statusCol = CRed; }
            else status = "Проверка обновлений ещё не выполнялась.";
            if (updState == 1)
            {
                // Спиннер рядом с текстом.
                GraphicsState st = g.Save();
                float rcx = x + (w - Measure(g, status, F(12)).Width) / 2f - 16f;
                g.TranslateTransform(rcx + 7f, sy + 8f);
                g.RotateTransform(spinAngle);
                DrawGlyph(g, "\uE72C", 12f, CAccent, new RectangleF(-7f, -7f, 14f, 14f));
                g.Restore(st);
            }
            DrawStr(g, status, F(12), statusCol,
                    new RectangleF(x, sy, w, 20), StringAlignment.Center, StringAlignment.Center);

            // Кнопка у нижнего края, отступ как по бокам (15) — как на VPN/Zapret.
            if (updState == 3)
            {
                float bw = Math.Min(240f, w);
                DrawFormPrimaryButton(g,
                    new RectangleF(x + (w - bw) / 2f, card.Bottom - 15f - 46f, bw, 46f),
                    "Обновить", delegate { DownloadAndApplyUpdate(); });
            }
            else if (updState != 1 && updState != 2)
            {
                float bw = Math.Min(200f, w);
                DrawFormSecondaryButton(g,
                    new RectangleF(x + (w - bw) / 2f, card.Bottom - 15f - FormBtnH, bw, FormBtnH),
                    "Проверить", delegate { StartUpdateTabCheck(); });
            }
        }

        // Раскрытая строка: только плитки метрик без общей подложки —
        // они занимают всю ширину строки и симметрично распределены
        // по 3 колонки × 2 ряда.
        const float ExpPanelGap = 6f, ExpPad = 0f, ExpTileH = 58f, ExpTileGap = 8f;

        float DetailPanelHeight()
        {
            return ExpPad * 2f + ExpTileH * 2f + ExpTileGap;
        }

        void FillMsMetric(double? ms, string[] vals, float[] fracs, bool[] has, Color[] cols, int idx)
        {
            if (!ms.HasValue)
            {
                vals[idx] = "—";
                cols[idx] = CMuted;
                return;
            }
            double v = ms.Value;
            vals[idx] = ((int)Math.Round(v)).ToString(CultureInfo.InvariantCulture) + " мс";
            float f = 1f - (float)(v / 600.0);
            if (f < 0.08f) f = 0.08f;
            if (f > 1f) f = 1f;
            fracs[idx] = f;
            has[idx] = true;
            cols[idx] = CAccent;
        }

        void DrawMetricTile(Graphics g, RectangleF tile, int idx, string cap, string val,
            float frac, bool hasValue, Color accent)
        {
            FillRound(g, tile, 10f, CRow);
            // Ровно 1 px: контур на полупиксельной сетке, без «толстой» обводки.
            StrokeRound(g, new RectangleF(tile.X + 0.5f, tile.Y + 0.5f,
                tile.Width - 1f, tile.Height - 1f), 9.5f, CRowBorder, 1f);

            // Верхняя строка: пульсирующая точка + подпись метрики.
            float cx = tile.X + 14f, cy = tile.Y + 13f;
            if (hasValue)
            {
                float phase = (wavePhase * 0.8f + idx * 0.85f) % 6.2831853f;
                float pulse = (float)Math.Sin(phase) * 0.5f + 0.5f;
                float haloR = 3.4f + pulse * 2.2f;
                int haloA = (int)((1f - pulse) * (light ? 70 : 95));
                if (haloA > 0)
                    using (var hb = new SolidBrush(Color.FromArgb(haloA, accent)))
                        g.FillEllipse(hb, cx - haloR, cy - haloR, haloR * 2f, haloR * 2f);
            }
            using (var db = new SolidBrush(hasValue ? accent : Color.FromArgb(light ? 115 : 150, CMuted)))
                g.FillEllipse(db, cx - 2.2f, cy - 2.2f, 4.4f, 4.4f);
            DrawStr(g, cap, F(9.5f, true), CMuted,
                new RectangleF(tile.X + 22f, tile.Y + 5f, tile.Width - 32f, 14f));

            // Значение по центру плитки, крупным шрифтом.
            DrawStr(g, val, F(14f, true), hasValue ? CText : CMuted,
                new RectangleF(tile.X + 10f, tile.Y + 21f, tile.Width - 20f, 24f));

            // Тонкая шкала-индикатор у нижнего края; по заполненной части бежит блик.
            float gx = tile.X + 10f, gw = tile.Width - 20f, gy = tile.Bottom - 11f;
            Color track = light ? Color.FromArgb(226, 235, 247) : Color.FromArgb(24, 42, 68);
            FillRound(g, new RectangleF(gx, gy, gw, 3f), 1.5f, track);
            if (!hasValue) return;
            float fw = gw * frac;
            if (fw < 5f) fw = 5f;
            FillRound(g, new RectangleF(gx, gy, fw, 3f), 1.5f, accent);
            if (fw > 13f)
            {
                float t = wavePhase * 0.8f / 6.2831853f + idx * 0.17f;
                t -= (float)Math.Floor(t);
                float travel = fw - 11f;
                if (travel > 0f)
                {
                    float fade = (float)Math.Sin(t * Math.PI);
                    int a = (int)(fade * (light ? 105 : 125));
                    if (a > 0)
                        FillRound(g, new RectangleF(gx + t * travel, gy, 11f, 3f), 1.5f,
                            Color.FromArgb(a, 255, 255, 255));
                }
            }
        }

        // Плавность анимации раскрытия: smoothstep 0→1.
        static float EaseT(float t)
        {
            if (t < 0f) t = 0f; if (t > 1f) t = 1f;
            return t * t * (3f - 2f * t);
        }

        // Текущий прогресс раскрытия панели для строки id: 0 — закрыта,
        // 1 — открыта; во время анимации — промежуточное значение panelT.
        float PanelTFor(string id)
        {
            if (id != expandedId) return 0f;
            return panelAnimId == id ? panelT : 1f;
        }

        // Шеврон раскрытия: «›», повёрнутый на угол (0 — вправо, 90 — вниз).
        void DrawChevron(Graphics g, RectangleF r, float angleDeg, Color c)
        {
            GraphicsState st = g.Save();
            g.TranslateTransform(r.X + r.Width / 2f, r.Y + r.Height / 2f);
            g.RotateTransform(angleDeg);
            using (var sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                using (var b = new SolidBrush(c))
                    g.DrawString("›", F(12f, true), b, 0f, 0f, sf);
            }
            g.Restore(st);
        }

        void DrawRowDetails(Graphics g, RectangleF row, CheckResult r, float t)
        {
            if (t <= 0f) return;
            float panelH = DetailPanelHeight();
            RectangleF panel = new RectangleF(row.X, row.Y + RowH + ExpPanelGap, row.Width, panelH);
            // Панель «проявляется» сверху вниз: клип по видимой части +
            // контент слегка сдвинут вниз и встаёт на место.
            GraphicsState clipSt = g.Save();
            g.SetClip(new RectangleF(panel.X, panel.Y, panel.Width, panel.Height * t), CombineMode.Intersect);
            float dy = (1f - t) * 10f;

            string[] caps = { "DNS", "TCP", "TLS", "HTTP", "TTFB", "СКОРОСТЬ" };
            string[] vals = { "—", "—", "—", "—", "—", "—" };
            float[] fracs = new float[6];
            bool[] has = new bool[6];
            Color[] cols = new Color[6];
            for (int i = 0; i < 6; i++) cols[i] = CMuted;
            if (r != null)
            {
                FillMsMetric(r.DnsMs, vals, fracs, has, cols, 0);
                FillMsMetric(r.TcpMs, vals, fracs, has, cols, 1);
                FillMsMetric(r.TlsMs, vals, fracs, has, cols, 2);
                if (r.HttpStatus.HasValue)
                {
                    int code = r.HttpStatus.Value;
                    vals[3] = code.ToString(CultureInfo.InvariantCulture);
                    has[3] = true;
                    if (code >= 500) { cols[3] = CRed; fracs[3] = 0.22f; }
                    else if (code >= 400) { cols[3] = CAmber; fracs[3] = 0.48f; }
                    else if (code >= 300) { cols[3] = CAccent; fracs[3] = 0.76f; }
                    else { cols[3] = CAccent; fracs[3] = 1f; }
                }
                FillMsMetric(r.TtfbMs, vals, fracs, has, cols, 4);
                if (r.SpeedMbps.HasValue)
                {
                    double mb = r.SpeedMbps.Value;
                    vals[5] = mb.ToString("0.0", CultureInfo.InvariantCulture) + " Мбит/с";
                    has[5] = true;
                    double min = cfg != null ? cfg.Settings.MinSpeed : 2.0;
                    double scale = Math.Max(20.0, min * 5.0);
                    float f = (float)(mb / scale);
                    if (f < 0.06f) f = 0.06f;
                    if (f > 1f) f = 1f;
                    fracs[5] = f;
                    cols[5] = mb < min ? CAmber : CAccent;
                }
            }

            float tw = (panel.Width - ExpPad * 2f - ExpTileGap * 2f) / 3f;
            float ty0 = panel.Y + ExpPad + dy;
            for (int i = 0; i < 6; i++)
            {
                int col = i % 3, rowI = i / 3;
                RectangleF tile = new RectangleF(panel.X + ExpPad + col * (tw + ExpTileGap),
                    ty0 + rowI * (ExpTileH + ExpTileGap), tw, ExpTileH);
                DrawMetricTile(g, tile, i, caps[i], vals[i], fracs[i], has[i], cols[i]);
            }
            g.Restore(clipSt);
        }

        void DrawWatchlist(Graphics g)
        {
            RectangleF card = WatchlistCardRect();
            FillRound(g, card, UiRadius, CCard);
            RectangleF cardEdge = new RectangleF(card.X + 0.5f, card.Y + 0.5f, card.Width - 1f, card.Height - 1f);
            StrokeRound(g, cardEdge, UiRadius - 0.5f, CCardBorder, 1f);

            // Страницы настроек и нового сервиса занимают карточку вместо списка;
            // состояние списка сбрасываем, чтобы клики/прокрутка не задевали строки.
            if (showSettings || addServiceOpen)
            {
                listViewport = RectangleF.Empty;
                rowLayout.Clear();
                listContentH = 0f;
                HideEditBoxes();
                if (showSettings) DrawSettingsPage(g, card); else DrawAddServicePage(g, card);
                return;
            }

            List<Target> list = FilteredTargets();

            // Шапка карточки: заголовок по контентной кромке (20 px, как текст
            // строк списка), кнопка «добавить» — иконка у правого края (20 px),
            // в том же стиле, что и кнопка настроек в строке фильтров.
            DrawStr(g, "Мои сервисы", F(17, true), CText, new RectangleF(card.X + 20, card.Y + 11, 260, 28));
            DrawFormHeaderButton(g, FormHeaderButtonRect(card), "\uE710", 12f,
                delegate { AddService(); });

            RectangleF listRect = ListRect();
            listViewport = listRect;
            float rowW = listRect.Width;

            // Разметка строк: обычная высота RowH, раскрытая — RowH + панель подробностей.
            rowLayout.Clear();
            float cy = 0f;
            for (int i = 0; i < list.Count; i++)
            {
                Target t = list[i];
                float h = RowH;
                if (editingId == t.Id)
                {
                    h = RowH + ExpPanelGap + EditPanelH;
                }
                else if (expandedId == t.Id)
                {
                    // Высота панели следует за анимацией — строки ниже
                    // плавно разъезжаются, а не прыгают.
                    float pt = EaseT(PanelTFor(t.Id));
                    if (pt > 0.001f) h = RowH + (ExpPanelGap + DetailPanelHeight()) * pt;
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
                    // Прокручиваем под целевую (полную) высоту, а не под текущий
                    // кадр анимации — иначе строка не доедет до низа списка.
                    float fullH = RowH + ExpPanelGap + DetailPanelHeight();
                    if (rl.Top + fullH - scroll > listRect.Height) scroll = rl.Top + fullH - listRect.Height;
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

            // Если строка с открытой формой редактирования ушла из видимой
            // области — прячем нативные поля (child-окна не обрезаются клипом).
            if (editingId != null)
            {
                bool editVisible = false;
                for (int i = 0; i < rowLayout.Count; i++)
                {
                    if (rowLayout[i].Target.Id != editingId) continue;
                    float etop = listRect.Y + rowLayout[i].Top - scroll;
                    RectangleF ep = EditPanelRect(new RectangleF(listRect.X, etop, rowW, EditPanelH));
                    editVisible = ep.Bottom > listRect.Y && ep.Y < listRect.Bottom;
                    break;
                }
                if (!editVisible) HideEditBoxes();
            }

            // Тонкий скроллбар по центру правого поля карточки (вне строк).
            if (maxScroll > 0.5f)
            {
                float trackX = listRect.Right + 8f;
                float thumbH = Math.Max(34f, listRect.Height * listRect.Height / contentH);
                float thumbY = listRect.Y + (scroll / maxScroll) * (listRect.Height - thumbH);
                FillRound(g, new RectangleF(trackX, listRect.Y, 4f, listRect.Height), 2f, CScrollTrack);
                FillRound(g, new RectangleF(trackX, thumbY, 4f, thumbH), 2f, CScrollThumb);
            }
        }

        // Скелетон-плашка с пульсирующей подложкой: серая база CInset,
        // поверх — белая вуаль, прозрачность которой «дышит» синусоидой
        // (фаза — общая волна окна). Никакого бегущего блика.
        void SkelBlock(Graphics g, RectangleF r, float radius)
        {
            if (r.Width < 4f || r.Height < 4f) return;
            FillRound(g, r, radius, CInset);
            float pulse = (float)Math.Sin(wavePhase * 0.8f) * 0.5f + 0.5f;
            int a = (int)(pulse * (light ? 55 : 42));
            if (a > 1) FillRound(g, r, radius, Color.FromArgb(a, 255, 255, 255));
        }

        void DrawRow(Graphics g, RectangleF row, Target t)
        {
            CheckResult r;
            results.TryGetValue(t.Id, out r);
            bool editing = editingId == t.Id;
            bool expanded = expandedId == t.Id && !editing;

            // Подложка строки без обводки; при наведении плотнее, у
            // раскрытой/редактируемой — акцентная. В светлой теме базовый
            // фон — еле заметный голубой (акцент с малой альфой), в тёмной —
            // полупрозрачный белый.
            RectangleF mainRow = new RectangleF(row.X, row.Y, row.Width, RowH);
            bool hover = listViewport.Contains(mouse) && mainRow.Contains(mouse);
            bool activeRow = expanded || editing;
            Color rowBg;
            if (activeRow) rowBg = Color.FromArgb(light ? 23 : 31, CAccent);
            else if (light) rowBg = Color.FromArgb(hover ? 46 : 22, CAccent);
            else rowBg = hover ? Color.FromArgb(31, 255, 255, 255)
                : Color.FromArgb(13, 255, 255, 255);
            FillRound(g, mainRow, 10f, rowBg);

            // Скелетон: пока первая проверка не дала результата по сервису.
            bool skel = r == null && running;

            // Строка 56 px: фавиконка домена 40×40 слева, название и домен
            // в две строки, мини-график истории, справа — пинг и статус,
            // у самого края — шеврон раскрытия.
            RectangleF iconR = new RectangleF(row.X + 10, row.Y + (RowH - 40) / 2f, 40, 40);
            if (skel) SkelBlock(g, iconR, 11f);
            else DrawBrandIcon(g, t.Id, iconR);

            float rightEdge = row.Right - 10f;
            // Колонка пинга/статуса у правого края; мини-график — левее неё.
            RectangleF rightCol = new RectangleF(rightEdge - 10 - 96, row.Y + 8f, 96, 40f);
            RectangleF barsArea = new RectangleF(rightCol.X - 10 - 44, row.Y + (RowH - 20) / 2f, 44, 20);
            float textX = row.X + 60;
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
                // Пинг — TTFB (полный отклик), запасной вариант — TCP-connect.
                double? ping = r.TtfbMs.HasValue ? r.TtfbMs : r.TcpMs;
                valueText = ping.HasValue
                    ? ((int)Math.Round(ping.Value)).ToString(CultureInfo.InvariantCulture) + " мс"
                    : "—";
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

            // Домен: host, с портом — только если он нестандартный.
            string hostLine = t.Host ?? "";
            if (t.Port != 443 && t.Port > 0)
                hostLine += ":" + t.Port.ToString(CultureInfo.InvariantCulture);

            if (skel)
            {
                SkelBlock(g, new RectangleF(textX, row.Y + 11, textW * 0.45f, 13), 6f);
                SkelBlock(g, new RectangleF(textX, row.Y + 31, textW * 0.3f, 10), 5f);
            }
            else
            {
                DrawStr(g, t.Name, F(13.5f, true), CText, new RectangleF(textX, row.Y + 9, textW, 19));
                DrawStr(g, hostLine, F(10.5f), CMuted, new RectangleF(textX, row.Y + 30, textW, 15));
            }

            DrawMiniBars(g, barsArea, t, r);

            // При наведении правая часть строки заменяется кнопками
            // редактирования и удаления у правого края — они занимают
            // место пинга/статуса, поэтому ничего не наезжает.
            RectangleF editBtn = new RectangleF(rightEdge - 64, row.Y + 13, 30, 30);
            RectangleF delBtn = new RectangleF(rightEdge - 30, row.Y + 13, 30, 30);
            bool overEdit = hover && editBtn.Contains(mouse);
            bool overDel = hover && delBtn.Contains(mouse);

            // Клик по строке — развернуть/свернуть подробности или закрыть форму
            // редактирования (регистрируем раньше кнопок, т.к. кликабельные
            // области проверяются в обратном порядке).
            if (!overEdit && !overDel)
            {
                RectangleF hit = RectangleF.Intersect(row, listViewport);
                string tid = t.Id;
                clickables.Add(new Clickable
                {
                    Rect = hit,
                    Action = delegate
                    {
                        if (editing) { editingId = null; HideEditBoxes(); Invalidate(); return; }
                        if (expandedId == tid)
                        {
                            if (panelAnimId == tid)
                            {
                                // Анимированная строка: меняем направление —
                                // раскрытая сворачивается, сворачивающаяся раскрывается.
                                panelClosing = !panelClosing;
                            }
                            else ClearExpanded();
                        }
                        else
                        {
                            // Другая строка была раскрыта — закрываем её мгновенно,
                            // новую открываем с анимацией.
                            if (expandedId != null) { panelAnimId = null; panelClosing = false; panelT = 1f; }
                            expandedId = tid;
                            panelAnimId = tid;
                            panelClosing = false;
                            panelT = 0f;
                            scrollToExpanded = true;
                        }
                        Invalidate();
                    }
                });
            }

            if (hover)
            {
                // Кнопка редактирования — нейтральная, акцентная.
                bool eh = overEdit;
                FillRound(g, editBtn, BtnRadius(editBtn), eh ? CInsetHover : CInset);
                DrawGlyph(g, "\uE70F", 12.5f, eh ? CText : CSub, editBtn);
                Target et = t; RectangleF er = row;
                clickables.Add(new Clickable
                {
                    Rect = editBtn,
                    Action = delegate
                    {
                        if (editingId == et.Id) CancelEditService();
                        else StartEditService(et, er);
                    }
                });

                bool dh = overDel;
                FillRound(g, delBtn, BtnRadius(delBtn), dh ? CRed : Color.FromArgb(light ? 26 : 36, CRed));
                DrawGlyph(g, "\uE74D", 13f, dh ? Color.White : CRed, delBtn);
                string sid = t.Id, sname = t.Name;
                clickables.Add(new Clickable { Rect = delBtn, Action = delegate { AskRemoveService(sid, sname); } });
            }
            else if (skel)
            {
                SkelBlock(g, new RectangleF(rightCol.X, rightCol.Y, rightCol.Width * 0.55f, 15), 6f);
                SkelBlock(g, new RectangleF(rightCol.X, rightCol.Y + 24, rightCol.Width * 0.7f, 10), 5f);
            }
            else
            {
                // Пинг — крупно сверху, статус сносок — снизу, оба по правому краю.
                DrawStr(g, valueText, F(14f, true), valueColor,
                    new RectangleF(rightCol.X, rightCol.Y, rightCol.Width, 20), StringAlignment.Far, StringAlignment.Center);
                string statusLine = arrow.Length > 0 ? arrow + " " + status : status;
                DrawStr(g, statusLine, F(10f, true), statusColor,
                    new RectangleF(rightCol.X, rightCol.Y + 24, rightCol.Width, 14), StringAlignment.Far, StringAlignment.Center);
            }

            // Прогресс раскрытия панели — для анимации высоты и содержимого
            // (при редактировании панель считается открытой).
            float openT = editing ? 1f : EaseT(PanelTFor(t.Id));

            // Раскрытая строка: панель редактирования или подробностей.
            if (editing) DrawEditPanel(g, row, t);
            else if (expanded) DrawRowDetails(g, row, r, openT);
        }

        // Панель формы редактирования сервиса: название и адрес (host[:port]).
        // Единый шаг сетки 12 px, поля и кнопки во всю ширину контента.
        const float EditPanelH = 228f;

        RectangleF EditPanelRect(RectangleF row)
        {
            return new RectangleF(row.X, row.Y + RowH + ExpPanelGap, row.Width, EditPanelH);
        }

        void DrawEditPanel(Graphics g, RectangleF row, Target t)
        {
            RectangleF panel = EditPanelRect(row);
            FillRound(g, panel, 12f, CInset);
            StrokeRoundRing(g, panel, 12f, CRowBorder);

            // Сетка с полем 16 px: метка 13 → поле 44 → метка 13 → поле 44
            // → кнопки 44; зазоры 7 / 13 / 14, нижнее поле 15.
            float fx = panel.X + 16f, fw = panel.Width - 32f;
            RectangleF f1 = new RectangleF(fx, panel.Y + 34f, fw, 44f);
            RectangleF f2 = new RectangleF(fx, panel.Y + 111f, fw, 44f);

            DrawStr(g, "Название", F(10.5f, true), CSub, new RectangleF(fx, panel.Y + 14, fw, 14));
            DrawStr(g, "Адрес (host или IP, можно с портом)", F(10.5f, true), CSub,
                    new RectangleF(fx, panel.Y + 91, fw, 14));

            foreach (RectangleF fr in new[] { f1, f2 })
                DrawFormInputBg(g, fr, false, false);
            DrawInputText(g, f1, editNameEdit, "Название");
            DrawInputText(g, f2, editHostEdit, "example.com или 1.2.3.4:8443");

            // Нативные поля следуют за прокруткой и прячутся вне видимой области.
            PositionEditBoxes(panel);
            bool vis = panel.Bottom > listViewport.Y && panel.Y < listViewport.Bottom;
            if (editNameEdit.Visible != vis)
            {
                editNameEdit.Visible = editHostEdit.Visible = vis;
                if (vis) { editNamePh.Visible = editNameEdit.Text.Length == 0; editHostPh.Visible = editHostEdit.Text.Length == 0; }
                else { editNamePh.Visible = editHostPh.Visible = false; }
            }

            // Кнопки рядом: «Отмена» слева, «Сохранить» справа, высота 44.
            float half = (fw - 12f) / 2f;
            RectangleF cancel = new RectangleF(fx, panel.Y + 169f, half, 44f);
            RectangleF save = new RectangleF(fx + half + 12f, panel.Y + 169f, half, 44f);
            DrawFormSecondaryButton(g, cancel, "Отмена", delegate { CancelEditService(); });
            DrawFormPrimaryButton(g, save, "Сохранить", delegate { SaveServiceEdit(); });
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
