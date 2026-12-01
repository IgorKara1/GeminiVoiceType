using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace GeminiVoiceType
{
    public enum OverlayState
    {
        Hidden,
        Recording,
        Processing,
        Error
    }

    public class RecordingOverlayForm : Form
    {
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int MA_NOACTIVATE = 3;

        private OverlayState _state = OverlayState.Hidden;
        private float _audioLevel;
        private DateTime _recordStart;
        private string _modeBadge = "";
        private string _errorMessage = "";
        private readonly Timer _uiTimer;
        private readonly Timer _errorHideTimer;
        private bool _pulseOn;

        public event Action CancelClicked;

        public RecordingOverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            Size = new Size(270, 48);
            BackColor = Color.FromArgb(28, 30, 36);
            Opacity = 0.95;

            _uiTimer = new Timer();
            _uiTimer.Interval = 250;
            _uiTimer.Tick += delegate
            {
                _pulseOn = !_pulseOn;
                Invalidate();
            };

            _errorHideTimer = new Timer();
            _errorHideTimer.Interval = 4500;
            _errorHideTimer.Tick += delegate
            {
                _errorHideTimer.Stop();
                if (_state == OverlayState.Error)
                {
                    HideOverlay();
                }
            };

            MouseClick += OnOverlayMouseClick;
            ApplyRoundedRegion();
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE)
            {
                m.Result = new IntPtr(MA_NOACTIVATE);
                return;
            }
            base.WndProc(ref m);
        }

        private void ApplyRoundedRegion()
        {
            using (GraphicsPath path = CreateRoundedRectPath(new Rectangle(0, 0, Width, Height), 22))
            {
                Region = new Region(path);
            }
        }

        private void PositionBottomRight()
        {
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(area.Right - Width - 20, area.Bottom - Height - 20);
        }

        public void ShowRecording(string modeBadge)
        {
            _errorHideTimer.Stop();
            _state = OverlayState.Recording;
            _modeBadge = modeBadge ?? "";
            _recordStart = DateTime.UtcNow;
            _audioLevel = 0f;
            _pulseOn = true;
            PositionBottomRight();
            if (!Visible)
            {
                Show();
            }
            _uiTimer.Start();
            Invalidate();
        }

        public void ShowProcessing(string modeBadge)
        {
            _errorHideTimer.Stop();
            _state = OverlayState.Processing;
            _modeBadge = modeBadge ?? "";
            _audioLevel = 0f;
            PositionBottomRight();
            if (!Visible)
            {
                Show();
            }
            _uiTimer.Start();
            Invalidate();
        }

        public void ShowError(string message)
        {
            _uiTimer.Stop();
            _errorHideTimer.Stop();
            _state = OverlayState.Error;
            _errorMessage = string.IsNullOrWhiteSpace(message) ? "Ошибка" : message.Replace("\r", " ").Replace("\n", " ");
            PositionBottomRight();
            if (!Visible)
            {
                Show();
            }
            _errorHideTimer.Start();
            Invalidate();
        }

        public void HideOverlay()
        {
            _state = OverlayState.Hidden;
            _uiTimer.Stop();
            _errorHideTimer.Stop();
            if (Visible)
            {
                Hide();
            }
        }

        public void UpdateAudioLevel(float level)
        {
            if (_state != OverlayState.Recording) return;
            _audioLevel = level;
            Invalidate();
        }

        private void OnOverlayMouseClick(object sender, MouseEventArgs e)
        {
            if (_state == OverlayState.Error)
            {
                HideOverlay();
                return;
            }

            if (_state == OverlayState.Recording && e.X >= Width - 34)
            {
                Action handler = CancelClicked;
                if (handler != null)
                {
                    handler();
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Color borderColor = (_state == OverlayState.Error)
                ? Color.FromArgb(220, 38, 38)
                : Color.FromArgb(70, 76, 92);

            using (GraphicsPath borderPath = CreateRoundedRectPath(new Rectangle(1, 1, Width - 3, Height - 3), 20))
            using (Pen borderPen = new Pen(borderColor, 1.5f))
            {
                g.DrawPath(borderPen, borderPath);
            }

            if (_state == OverlayState.Recording)
            {
                Color dotColor = _pulseOn ? Color.FromArgb(239, 68, 68) : Color.FromArgb(185, 45, 45);
                using (SolidBrush dotBrush = new SolidBrush(dotColor))
                {
                    g.FillEllipse(dotBrush, 16, 17, 14, 14);
                }

                TimeSpan elapsed = DateTime.UtcNow - _recordStart;
                string prefix = string.IsNullOrEmpty(_modeBadge) ? "Говорите..." : ("[" + _modeBadge + "]");
                string label = string.Format("{0} {1}:{2:00}", prefix, (int)elapsed.TotalMinutes, elapsed.Seconds);

                using (Font font = new Font("Segoe UI", 9.5f, FontStyle.Bold))
                using (SolidBrush textBrush = new SolidBrush(Color.White))
                {
                    g.DrawString(label, font, textBrush, 38, 8);
                }

                int barX = 38;
                int barY = 30;
                int barW = 185;
                int barH = 6;
                using (SolidBrush bgBar = new SolidBrush(Color.FromArgb(55, 60, 72)))
                {
                    g.FillRectangle(bgBar, barX, barY, barW, barH);
                }

                int fillW = Math.Max(4, (int)(barW * Math.Min(1.0f, _audioLevel)));
                using (SolidBrush fgBar = new SolidBrush(Color.FromArgb(56, 189, 248)))
                {
                    g.FillRectangle(fgBar, barX, barY, fillW, barH);
                }

                using (Font closeFont = new Font("Segoe UI", 11f, FontStyle.Regular))
                using (SolidBrush closeBrush = new SolidBrush(Color.FromArgb(170, 176, 190)))
                {
                    g.DrawString("×", closeFont, closeBrush, Width - 28, 11);
                }
            }
            else if (_state == OverlayState.Processing)
            {
                Color dotColor = _pulseOn ? Color.FromArgb(250, 204, 21) : Color.FromArgb(202, 138, 4);
                using (SolidBrush dotBrush = new SolidBrush(dotColor))
                {
                    g.FillEllipse(dotBrush, 16, 17, 14, 14);
                }

                using (Font font = new Font("Segoe UI", 9.5f, FontStyle.Bold))
                using (SolidBrush textBrush = new SolidBrush(Color.White))
                {
                    string procText = string.IsNullOrEmpty(_modeBadge)
                        ? "Распознаю через Gemini..."
                        : ("Перевожу (" + _modeBadge + ")...");
                    g.DrawString(procText, font, textBrush, 38, 15);
                }
            }
            else if (_state == OverlayState.Error)
            {
                using (SolidBrush dotBrush = new SolidBrush(Color.FromArgb(239, 68, 68)))
                {
                    g.FillEllipse(dotBrush, 16, 17, 14, 14);
                }

                using (Font font = new Font("Segoe UI", 8.5f, FontStyle.Regular))
                using (SolidBrush textBrush = new SolidBrush(Color.FromArgb(254, 202, 202)))
                {
                    RectangleF textRect = new RectangleF(38, 7, Width - 48, Height - 14);
                    StringFormat sf = new StringFormat();
                    sf.Trimming = StringTrimming.EllipsisCharacter;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(_errorMessage, font, textBrush, textRect, sf);
                }
            }
        }

        private static GraphicsPath CreateRoundedRectPath(Rectangle bounds, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int diameter = radius * 2;
            path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_uiTimer != null) _uiTimer.Dispose();
                if (_errorHideTimer != null) _errorHideTimer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
