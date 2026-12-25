using System;
using System.Drawing;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace PowerTray
{
    public static class TrayIcon
    {
        const string FontName = "Segoe UI";

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);

        // 從圖示高度的 90% 開始縮，直到文字寬度放得進圖示
        public static float FitFontPx(Graphics g, string text, int sizePx)
        {
            float px = sizePx * 0.9f;
            while (px > 4 && Measure(g, text, px).Width > sizePx) px -= 0.5f;
            return px;
        }

        public static SizeF Measure(Graphics g, string text, float px)
        {
            using (Font f = new Font(FontName, px, FontStyle.Bold, GraphicsUnit.Pixel))
                return g.MeasureString(text, f, PointF.Empty, StringFormat.GenericTypographic);
        }

        public static IntPtr Render(string text, Color color, int sizePx)
        {
            using (Bitmap bmp = new Bitmap(sizePx, sizePx))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAlias; // 透明底不能用 ClearType，會有彩色毛邊
                float px = FitFontPx(g, text, sizePx);
                using (Font f = new Font(FontName, px, FontStyle.Bold, GraphicsUnit.Pixel))
                using (SolidBrush b = new SolidBrush(color))
                using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(text, f, b, new RectangleF(0, 0, sizePx, sizePx), sf);
                }
                return bmp.GetHicon();
            }
        }
    }
}
