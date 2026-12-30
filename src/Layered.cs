using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ServiceChecker
{
    // Окно с попиксельной прозрачностью: WS_EX_LAYERED + UpdateLayeredWindow.
    // Кадр рисуется в 32-битный bitmap с предумноженной альфой (Format32bppPArgb),
    // поэтому скруглённые углы окна и карточек получают настоящий альфа-канал
    // (плавное сглаживание), а не бинарную маску оконной области с «лесенкой».
    static class Layered
    {
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int CX, CY; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION
        {
            public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
        }
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObj);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);

        public const int WS_EX_LAYERED = 0x80000;
        const int ULW_ALPHA = 2;
        const byte AC_SRC_OVER = 0, AC_SRC_ALPHA = 1;

        public static Bitmap NewSurface(int w, int h)
        {
            return new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        }

        // Отправляет готовый кадр в окно (позиция берётся из текущего положения окна,
        // поэтому перетаскивание и перенос окна не требуют отдельной логики).
        // constAlpha — общая непрозрачность кадра (255 = непрозрачный); нужна
        // мини-панели, которая полупрозрачна в обычном состоянии.
        public static bool Present(IntPtr hwnd, Bitmap bmp, byte constAlpha = 255)
        {
            if (hwnd == IntPtr.Zero || bmp == null) return false;
            RECT r;
            if (!GetWindowRect(hwnd, out r)) return false;
            int w = bmp.Width, h = bmp.Height;

            IntPtr hdcScreen = GetDC(IntPtr.Zero);
            if (hdcScreen == IntPtr.Zero) return false;
            IntPtr hdcMem = CreateCompatibleDC(hdcScreen);
            if (hdcMem == IntPtr.Zero) { ReleaseDC(IntPtr.Zero, hdcScreen); return false; }
            IntPtr hBmp = bmp.GetHbitmap(Color.FromArgb(0));
            if (hBmp == IntPtr.Zero)
            {
                DeleteDC(hdcMem);
                ReleaseDC(IntPtr.Zero, hdcScreen);
                return false;
            }
            IntPtr hOld = SelectObject(hdcMem, hBmp);

            POINT dst; dst.X = r.Left; dst.Y = r.Top;
            SIZE sz; sz.CX = w; sz.CY = h;
            POINT src; src.X = 0; src.Y = 0;
            BLENDFUNCTION bf;
            bf.BlendOp = AC_SRC_OVER;
            bf.BlendFlags = 0;
            bf.SourceConstantAlpha = constAlpha;
            bf.AlphaFormat = AC_SRC_ALPHA;
            bool ok = UpdateLayeredWindow(hwnd, hdcScreen, ref dst, ref sz, hdcMem, ref src, 0, ref bf, ULW_ALPHA);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                try { System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sc_dbg.log"), "Present FAIL hwnd=" + hwnd + " err=" + err + " dst=" + dst.X + "," + dst.Y + " size=" + w + "x" + h + " dc=" + hdcScreen + " mem=" + hdcMem + " bmp=" + hBmp + "\r\n"); }
                catch { }
            }

            SelectObject(hdcMem, hOld);
            DeleteObject(hBmp);
            DeleteDC(hdcMem);
            ReleaseDC(IntPtr.Zero, hdcScreen);
            return ok;
        }
    }
}
