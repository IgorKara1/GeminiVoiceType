using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace GeminiVoiceType
{
    public class TrayAppContext : ApplicationContext
    {
        private enum AppState
        {
            Idle,
            Recording,
            Processing
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private readonly SynchronizationContext _uiContext;
        private readonly AppSettings _settings;
        private readonly NotifyIcon _trayIcon;
        private readonly HotkeyManager _hotkeyManager;
        private readonly AudioRecorder _recorder;
        private readonly RecordingOverlayForm _overlay;

        private readonly Icon _iconIdle;
        private readonly Icon _iconIdleEn;
        private readonly Icon _iconIdleFr;
        private readonly Icon _iconRecording;
        private readonly Icon _iconProcessing;

        private readonly ToolStripMenuItem _menuToggle;
        private readonly ToolStripMenuItem _menuCancel;
        private readonly ToolStripMenuItem _menuModeOriginal;
        private readonly ToolStripMenuItem _menuModeEn;
        private readonly ToolStripMenuItem _menuModeFr;
        private readonly ToolStripMenuItem _menuCopyLast;

        private AppState _state = AppState.Idle;
        private string _lastRecognizedText = "";
        private SettingsForm _openSettingsForm;

        public TrayAppContext()
        {
            AppLogger.Log("GeminiVoiceType starting...");
            _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            _settings = AppSettings.Load();

            _iconIdle = CreateTrayIcon(Color.FromArgb(37, 99, 235), Color.White, null);
            _iconIdleEn = CreateTrayIcon(Color.FromArgb(37, 99, 235), Color.White, Color.FromArgb(34, 197, 94));
            _iconIdleFr = CreateTrayIcon(Color.FromArgb(37, 99, 235), Color.White, Color.FromArgb(192, 132, 252));
            _iconRecording = CreateTrayIcon(Color.FromArgb(220, 38, 38), Color.White, null);
            _iconProcessing = CreateTrayIcon(Color.FromArgb(217, 119, 6), Color.White, null);

            ContextMenuStrip menu = new ContextMenuStrip();

            _menuToggle = new ToolStripMenuItem();
            _menuToggle.Click += delegate { ToggleDictation(); };
            menu.Items.Add(_menuToggle);

            _menuCancel = new ToolStripMenuItem("Отменить запись");
            _menuCancel.Enabled = false;
            _menuCancel.Click += delegate { CancelRecording(); };
            menu.Items.Add(_menuCancel);

            menu.Items.Add(new ToolStripSeparator());

            _menuModeOriginal = new ToolStripMenuItem("Диктовка (без перевода)");
            _menuModeOriginal.Click += delegate { SetDictationMode(DictationMode.Original); };
            menu.Items.Add(_menuModeOriginal);

            _menuModeEn = new ToolStripMenuItem("Перевод: Русский → Английский (EN)");
            _menuModeEn.Click += delegate { SetDictationMode(DictationMode.TranslateRuToEn); };
            menu.Items.Add(_menuModeEn);

            _menuModeFr = new ToolStripMenuItem("Перевод: Русский → Французский (FR)");
            _menuModeFr.Click += delegate { SetDictationMode(DictationMode.TranslateRuToFr); };
            menu.Items.Add(_menuModeFr);

            menu.Items.Add(new ToolStripSeparator());

            _menuCopyLast = new ToolStripMenuItem("Копировать последний текст");
            _menuCopyLast.Enabled = false;
            _menuCopyLast.Click += delegate
            {
                if (!string.IsNullOrEmpty(_lastRecognizedText))
                {
                    TextInjector.TrySetClipboardText(_lastRecognizedText);
                    ShowBalloon("Скопировано", "Последний распознанный текст скопирован в буфер обмена.", ToolTipIcon.Info);
                }
            };
            menu.Items.Add(_menuCopyLast);

            ToolStripMenuItem menuSettings = new ToolStripMenuItem("Настройки...");
            menuSettings.Click += delegate { OpenSettings(); };
            menu.Items.Add(menuSettings);

            ToolStripMenuItem menuLog = new ToolStripMenuItem("Открыть лог работы...");
            menuLog.Click += delegate { OpenLogFile(); };
            menu.Items.Add(menuLog);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem menuExit = new ToolStripMenuItem("Выход");
            menuExit.Click += delegate { ExitApplication(); };
            menu.Items.Add(menuExit);

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _iconIdle;
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { OpenSettings(); };

            _overlay = new RecordingOverlayForm();
            _overlay.CancelClicked += delegate { CancelRecording(); };

            _recorder = new AudioRecorder();
            _recorder.LevelChanged += OnAudioLevelChanged;
            _recorder.AutoStopRequested += OnRecorderAutoStopRequested;

            _hotkeyManager = new HotkeyManager();
            _hotkeyManager.HotkeyPressed += delegate { ToggleDictation(); };

            ApplyConfiguredHotkey(true);
            UpdateModeMenuChecks();
            SetState(AppState.Idle);

            if (string.IsNullOrWhiteSpace(_settings.ApiKey))
            {
                ShowBalloon(
                    "GeminiVoiceType запущен",
                    "Укажите Gemini API ключ в настройках, чтобы начать диктовку.",
                    ToolTipIcon.Info);
                OpenSettings();
            }
        }

        private string CurrentHotkeyLabel
        {
            get { return HotkeyManager.FormatHotkey(_settings.HotkeyModifiers, _settings.HotkeyKey); }
        }

        private void SetDictationMode(DictationMode mode)
        {
            _settings.DictationMode = mode;
            try { _settings.Save(); } catch { }
            UpdateModeMenuChecks();
            SetState(_state);
            AppLogger.Log("DictationMode changed to " + mode);
        }

        private void UpdateModeMenuChecks()
        {
            _menuModeOriginal.Checked = (_settings.DictationMode == DictationMode.Original);
            _menuModeEn.Checked = (_settings.DictationMode == DictationMode.TranslateRuToEn);
            _menuModeFr.Checked = (_settings.DictationMode == DictationMode.TranslateRuToFr);
        }

        private Icon GetIdleIconForMode()
        {
            switch (_settings.DictationMode)
            {
                case DictationMode.TranslateRuToEn:
                    return _iconIdleEn;
                case DictationMode.TranslateRuToFr:
                    return _iconIdleFr;
                default:
                    return _iconIdle;
            }
        }

        private void ApplyConfiguredHotkey(bool isStartup)
        {
            bool ok = _hotkeyManager.Register(_settings.HotkeyModifiers, _settings.HotkeyKey);
            if (!ok)
            {
                string msg = "Не удалось перехватить " + CurrentHotkeyLabel + ". Выберите другую клавишу в настройках.";
                AppLogger.Log("ERROR: " + msg);
                _overlay.ShowError(msg);
                ShowBalloon("Конфликт горячей клавиши", msg, ToolTipIcon.Warning);
            }
            else if (isStartup && !string.IsNullOrWhiteSpace(_settings.ApiKey))
            {
                ShowBalloon(
                    "GeminiVoiceType готов",
                    "Нажмите " + CurrentHotkeyLabel + " в любом текстовом поле и начните говорить.",
                    ToolTipIcon.Info);
            }
        }

        private void ToggleDictation()
        {
            AppLogger.Log("ToggleDictation called in state=" + _state);
            if (_state == AppState.Idle)
            {
                StartRecording();
            }
            else if (_state == AppState.Recording)
            {
                StopAndTranscribe(false);
            }
        }

        private void StartRecording()
        {
            if (string.IsNullOrWhiteSpace(_settings.ApiKey))
            {
                ShowErrorFeedback("Нет API ключа — откройте настройки.");
                OpenSettings();
                return;
            }

            try
            {
                AppLogger.Log("Starting audio capture on device=" + _settings.MicrophoneDeviceIndex);
                _recorder.Start(
                    _settings.MicrophoneDeviceIndex,
                    _settings.AutoStopOnSilence,
                    _settings.SilenceTimeoutSeconds,
                    _settings.SilenceThresholdPercent);

                SetState(AppState.Recording);

                if (_settings.PlaySounds)
                {
                    SoundFeedback.PlayStart();
                }

                if (_settings.ShowOverlay)
                {
                    _overlay.ShowRecording(_settings.GetModeBadge());
                }
            }
            catch (Exception ex)
            {
                AppLogger.Log("Microphone start ERROR: " + ex);
                SetState(AppState.Idle);
                if (_settings.PlaySounds)
                {
                    SoundFeedback.PlayError();
                }
                ShowErrorFeedback(ex.Message);
            }
        }

        private void CancelRecording()
        {
            if (_state != AppState.Recording) return;

            AppLogger.Log("Recording cancelled by user.");
            _recorder.Cancel();
            _overlay.HideOverlay();
            SetState(AppState.Idle);

            if (_settings.PlaySounds)
            {
                SoundFeedback.PlayStop();
            }
        }

        private void OnAudioLevelChanged(float level)
        {
            if (!_settings.ShowOverlay || _state != AppState.Recording) return;

            _uiContext.Post(delegate
            {
                if (_state == AppState.Recording)
                {
                    _overlay.UpdateAudioLevel(level);
                }
            }, null);
        }

        private void OnRecorderAutoStopRequested()
        {
            _uiContext.Post(delegate
            {
                if (_state == AppState.Recording)
                {
                    AppLogger.Log("Auto-stop requested by silence detector.");
                    StopAndTranscribe(true);
                }
            }, null);
        }

        private async void StopAndTranscribe(bool triggeredBySilence)
        {
            if (_state != AppState.Recording) return;

            bool detectedSpeech = _recorder.HasDetectedSpeech;
            byte[] wavBytes = _recorder.StopAndGetWav();
            AppLogger.Log(string.Format("Stopped recording. wavBytes={0}, detectedSpeech={1}, autoStop={2}",
                wavBytes != null ? wavBytes.Length : 0, detectedSpeech, triggeredBySilence));

            if (_settings.PlaySounds)
            {
                SoundFeedback.PlayStop();
            }

            if (wavBytes == null || wavBytes.Length == 0 || (triggeredBySilence && !detectedSpeech))
            {
                _overlay.HideOverlay();
                SetState(AppState.Idle);
                if (triggeredBySilence && !detectedSpeech)
                {
                    ShowErrorFeedback("Речь не обнаружена (микрофон слышит тишину).");
                }
                return;
            }

            SetState(AppState.Processing);
            if (_settings.ShowOverlay)
            {
                _overlay.ShowProcessing(_settings.GetModeBadge());
            }

            try
            {
                AppLogger.Log("Sending WAV to Gemini model=" + _settings.Model + " mode=" + _settings.DictationMode);
                string recognized = await GeminiClient.TranscribeWavAsync(
                    _settings.ApiKey,
                    _settings.Model,
                    _settings.GetEffectivePrompt(),
                    wavBytes);

                _overlay.HideOverlay();
                SetState(AppState.Idle);

                if (string.IsNullOrWhiteSpace(recognized))
                {
                    AppLogger.Log("Gemini returned empty transcript.");
                    ShowErrorFeedback("Gemini не распознал речь в записи.");
                    return;
                }

                AppLogger.Log("Recognized chars=" + recognized.Length + ", inserting via " + _settings.InsertMode);
                _lastRecognizedText = recognized;
                UpdateLastTextMenuItem(recognized);

                TextInjector.InsertText(recognized, _settings.InsertMode, _settings.RestoreClipboard);
            }
            catch (Exception ex)
            {
                AppLogger.Log("Gemini transcription ERROR: " + ex);
                SetState(AppState.Idle);

                if (_settings.PlaySounds)
                {
                    SoundFeedback.PlayError();
                }

                ShowErrorFeedback(ex.Message);
            }
        }

        private void ShowErrorFeedback(string message)
        {
            _overlay.ShowError(message);
            ShowBalloon("GeminiVoiceType — Ошибка", message, ToolTipIcon.Error);
        }

        private void UpdateLastTextMenuItem(string text)
        {
            string preview = text.Replace("\r", " ").Replace("\n", " ");
            if (preview.Length > 36)
            {
                preview = preview.Substring(0, 36) + "...";
            }
            _menuCopyLast.Text = "Копировать: \"" + preview + "\"";
            _menuCopyLast.Enabled = true;
        }

        private void SetState(AppState newState)
        {
            _state = newState;
            string hk = CurrentHotkeyLabel;
            string badge = _settings.GetModeBadge();
            string modeSuffix = string.IsNullOrEmpty(badge) ? "" : (" [" + badge + "]");

            switch (newState)
            {
                case AppState.Idle:
                    _trayIcon.Icon = GetIdleIconForMode();
                    SetTrayTooltip("GeminiVoiceType" + modeSuffix + " — Готов (" + hk + ")");
                    _menuToggle.Text = "Начать диктовку" + modeSuffix + " (" + hk + ")";
                    _menuToggle.Enabled = true;
                    _menuCancel.Enabled = false;
                    break;

                case AppState.Recording:
                    _trayIcon.Icon = _iconRecording;
                    SetTrayTooltip("GeminiVoiceType" + modeSuffix + " — Запись... (" + hk + ")");
                    _menuToggle.Text = "Остановить и распознать (" + hk + ")";
                    _menuToggle.Enabled = true;
                    _menuCancel.Enabled = true;
                    break;

                case AppState.Processing:
                    _trayIcon.Icon = _iconProcessing;
                    SetTrayTooltip("GeminiVoiceType" + modeSuffix + " — Обработка...");
                    _menuToggle.Text = "Обработка речи...";
                    _menuToggle.Enabled = false;
                    _menuCancel.Enabled = false;
                    break;
            }
        }

        private void SetTrayTooltip(string text)
        {
            // NotifyIcon.Text limit on Windows is 63 chars
            if (text.Length > 63)
            {
                text = text.Substring(0, 63);
            }
            _trayIcon.Text = text;
        }

        private void OpenSettings()
        {
            if (_openSettingsForm != null && !_openSettingsForm.IsDisposed)
            {
                _openSettingsForm.Activate();
                return;
            }

            _openSettingsForm = new SettingsForm(_settings);
            _openSettingsForm.FormClosed += delegate
            {
                bool saved = (_openSettingsForm != null && _openSettingsForm.DialogResult == DialogResult.OK);
                _openSettingsForm = null;
                if (saved)
                {
                    ApplyConfiguredHotkey(false);
                    SetState(_state);
                }
            };
            _openSettingsForm.Show();
        }

        private void OpenLogFile()
        {
            try
            {
                if (!File.Exists(AppLogger.LogPath))
                {
                    AppLogger.Log("Log opened by user.");
                }
                Process.Start("notepad.exe", "\"" + AppLogger.LogPath + "\"");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось открыть лог: " + ex.Message, "GeminiVoiceType");
            }
        }

        private void ShowBalloon(string title, string text, ToolTipIcon icon)
        {
            try
            {
                _trayIcon.BalloonTipTitle = title;
                _trayIcon.BalloonTipText = text;
                _trayIcon.BalloonTipIcon = icon;
                _trayIcon.ShowBalloonTip(3500);
            }
            catch
            {
                // Ignore balloon failures
            }
        }

        private static Icon CreateTrayIcon(Color bgColor, Color fgColor, Color? badgeDotColor)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (SolidBrush bg = new SolidBrush(bgColor))
                {
                    g.FillEllipse(bg, 1, 1, 30, 30);
                }

                using (SolidBrush fg = new SolidBrush(fgColor))
                using (Pen pen = new Pen(fgColor, 2.2f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;

                    g.FillEllipse(fg, 12, 6, 8, 8);
                    g.FillRectangle(fg, 12, 10, 8, 6);
                    g.FillEllipse(fg, 12, 12, 8, 8);

                    g.DrawArc(pen, 9, 10, 14, 12, 10, 160);
                    g.DrawLine(pen, 16, 22, 16, 26);
                    g.DrawLine(pen, 12, 26, 20, 26);
                }

                if (badgeDotColor.HasValue)
                {
                    using (SolidBrush border = new SolidBrush(Color.FromArgb(20, 24, 34)))
                    using (SolidBrush dot = new SolidBrush(badgeDotColor.Value))
                    {
                        g.FillEllipse(border, 19, 19, 12, 12);
                        g.FillEllipse(dot, 21, 21, 8, 8);
                    }
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        private void ExitApplication()
        {
            AppLogger.Log("GeminiVoiceType exiting.");
            _hotkeyManager.Dispose();
            _recorder.Dispose();
            _overlay.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _iconIdle.Dispose();
            _iconIdleEn.Dispose();
            _iconIdleFr.Dispose();
            _iconRecording.Dispose();
            _iconProcessing.Dispose();
            ExitThread();
        }
    }
}
