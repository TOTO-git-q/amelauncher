using System;
using System.Drawing;
using System.Windows.Forms;

namespace AmeLauncher
{
    /// <summary>
    /// Click-through, non-activating Windose 20 monitor identification overlay (1.8 s).
    /// </summary>
    internal sealed class MonitorFlash : Form
    {
        private static MonitorFlash _active;
        private readonly Timer _timer;

        private MonitorFlash(MonitorInfoDto display)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = ColorTranslator.FromHtml("#f9e3ff");
            Opacity = 0.92;
            DoubleBuffered = true;

            int w = Math.Max(360, Math.Min(560, display.Width / 2));
            int h = 150;
            Bounds = new Rectangle(
                display.Left + (display.Width - w) / 2,
                display.Top + (display.Height - h) / 2,
                w, h);

            string title = $"屏幕 {display.Index}  ·  {display.Width}×{display.Height}" +
                (display.Hz > 0 ? $"  ·  {display.Hz}Hz" : "") +
                (display.Primary ? "  （主屏）" : "");
            string orient = display.Height > display.Width
                ? "竖屏 · Project Singularity 硬件直扫"
                : "横屏 · DirectFlip 低延迟呈现";

            Paint += (_, e) =>
            {
                using (var pen = new Pen(ColorTranslator.FromHtml("#4d23cf"), 6))
                    e.Graphics.DrawRectangle(pen, 3, 3, ClientSize.Width - 6, ClientSize.Height - 6);
                using (var headFont = new Font("Microsoft YaHei UI", 24f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var subFont = new Font("Microsoft YaHei UI", 16f, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var brush = new SolidBrush(ColorTranslator.FromHtml("#4d23cf")))
                using (var subBrush = new SolidBrush(ColorTranslator.FromHtml("#6f5aa8")))
                using (var sf = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center,
                    FormatFlags = StringFormatFlags.NoWrap,
                    Trimming = StringTrimming.EllipsisCharacter
                })
                {
                    e.Graphics.DrawString(title, headFont, brush, new RectangleF(12, 24, ClientSize.Width - 24, 42), sf);
                    e.Graphics.DrawString("舞萌将显示在这块屏幕上", subFont, brush, new RectangleF(12, 70, ClientSize.Width - 24, 30), sf);
                    e.Graphics.DrawString(orient, subFont, subBrush, new RectangleF(12, 102, ClientSize.Width - 24, 28), sf);
                }
            };

            _timer = new Timer { Interval = 1800 };
            _timer.Tick += (_, __) => Close();
            FormClosed += (_, __) =>
            {
                _timer.Stop();
                _timer.Dispose();
                if (ReferenceEquals(_active, this)) _active = null;
            };
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00000080 | 0x00000008 | 0x00000020 | 0x08000000;
                return cp;
            }
        }

        internal static void ShowOn(MonitorInfoDto display)
        {
            if (display == null) return;
            try
            {
                if (_active != null && !_active.IsDisposed) _active.Close();
                _active = new MonitorFlash(display);
                _active.Show();
                _active._timer.Start();
            }
            catch { }
        }
    }
}
