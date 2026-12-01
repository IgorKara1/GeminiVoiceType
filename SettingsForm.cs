using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace GeminiVoiceType
{
    public class SettingsForm : Form
    {
        private readonly AppSettings _settings;

        private TextBox _txtApiKey;
        private CheckBox _chkShowKey;
        private ComboBox _cmbModel;
        private Button _btnLoadModels;
        private TextBox _txtHotkey;
        private Button _btnCaptureHotkey;
        private uint _pendingModifiers;
        private uint _pendingKey;
        private bool _capturingHotkey;
        private ComboBox _cmbMicrophone;
        private CheckBox _chkAutoStop;
        private NumericUpDown _numSilenceSeconds;
        private TrackBar _trkThreshold;
        private Label _lblThresholdValue;
        private ComboBox _cmbInsertMode;
        private CheckBox _chkRestoreClipboard;
        private CheckBox _chkPlaySounds;
        private CheckBox _chkShowOverlay;
        private CheckBox _chkAutostart;
        private TextBox _txtPrompt;
        private Label _lblStatus;

        public SettingsForm(AppSettings settings)
        {
            _settings = settings;
            KeyPreview = true;
            KeyDown += OnFormKeyDown;
            InitializeUi();
            LoadSettingsIntoUi();
        }

        private void InitializeUi()
        {
            Text = "Настройки — GeminiVoiceType";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(560, 616);
            Font = new Font("Segoe UI", 9.5f);

            int xLabel = 18;
            int xField = 18;
            int fullW = 524;
            int y = 14;

            // API Key
            Label lblApiKey = new Label();
            lblApiKey.Text = "Gemini API ключ (из Google AI Studio):";
            lblApiKey.Location = new Point(xLabel, y);
            lblApiKey.AutoSize = true;
            Controls.Add(lblApiKey);

            LinkLabel lnkAiStudio = new LinkLabel();
            lnkAiStudio.Text = "Получить ключ / активировать кредиты Ultra →";
            lnkAiStudio.AutoSize = true;
            lnkAiStudio.Location = new Point(255, y);
            lnkAiStudio.LinkClicked += delegate
            {
                try { Process.Start("https://aistudio.google.com/apikey"); } catch { }
            };
            Controls.Add(lnkAiStudio);

            y += 22;
            _txtApiKey = new TextBox();
            _txtApiKey.Location = new Point(xField, y);
            _txtApiKey.Width = 430;
            _txtApiKey.UseSystemPasswordChar = true;
            Controls.Add(_txtApiKey);

            _chkShowKey = new CheckBox();
            _chkShowKey.Text = "Показать";
            _chkShowKey.Location = new Point(456, y + 2);
            _chkShowKey.AutoSize = true;
            _chkShowKey.CheckedChanged += delegate
            {
                _txtApiKey.UseSystemPasswordChar = !_chkShowKey.Checked;
            };
            Controls.Add(_chkShowKey);

            // Model
            y += 34;
            Label lblModel = new Label();
            lblModel.Text = "Модель Gemini:";
            lblModel.Location = new Point(xLabel, y);
            lblModel.AutoSize = true;
            Controls.Add(lblModel);

            y += 22;
            _cmbModel = new ComboBox();
            _cmbModel.Location = new Point(xField, y);
            _cmbModel.Width = 340;
            _cmbModel.DropDownStyle = ComboBoxStyle.DropDown;
            _cmbModel.Items.AddRange(new object[]
            {
                "gemini-3.5-flash-lite",
                "gemini-3.5-flash",
                "gemini-2.5-flash"
            });
            Controls.Add(_cmbModel);

            _btnLoadModels = new Button();
            _btnLoadModels.Text = "Проверить ключ и модели";
            _btnLoadModels.Location = new Point(366, y - 1);
            _btnLoadModels.Size = new Size(176, 27);
            _btnLoadModels.Click += OnLoadModelsClick;
            Controls.Add(_btnLoadModels);

            // Hotkey
            y += 36;
            Label lblHotkey = new Label();
            lblHotkey.Text = "Горячая клавиша диктовки:";
            lblHotkey.Location = new Point(xLabel, y);
            lblHotkey.AutoSize = true;
            Controls.Add(lblHotkey);

            y += 22;
            _txtHotkey = new TextBox();
            _txtHotkey.Location = new Point(xField, y);
            _txtHotkey.Width = 240;
            _txtHotkey.ReadOnly = true;
            _txtHotkey.BackColor = SystemColors.Window;
            Controls.Add(_txtHotkey);

            _btnCaptureHotkey = new Button();
            _btnCaptureHotkey.Text = "Изменить клавишу...";
            _btnCaptureHotkey.Location = new Point(266, y - 1);
            _btnCaptureHotkey.Size = new Size(150, 27);
            _btnCaptureHotkey.Click += delegate
            {
                _capturingHotkey = true;
                _txtHotkey.Text = "Нажмите новую комбинацию...";
                _btnCaptureHotkey.Text = "Ожидание...";
                _lblStatus.ForeColor = Color.DarkBlue;
                _lblStatus.Text = "Нажмите нужную комбинацию клавиш (например, Ctrl+Alt+S или F9).";
            };
            Controls.Add(_btnCaptureHotkey);

            Button btnResetHotkey = new Button();
            btnResetHotkey.Text = "Ctrl+Alt+S";
            btnResetHotkey.Location = new Point(424, y - 1);
            btnResetHotkey.Size = new Size(118, 27);
            btnResetHotkey.Click += delegate
            {
                _capturingHotkey = false;
                _pendingModifiers = HotkeyManager.MOD_CONTROL | HotkeyManager.MOD_ALT;
                _pendingKey = (uint)Keys.S;
                _txtHotkey.Text = HotkeyManager.FormatHotkey(_pendingModifiers, _pendingKey);
                _btnCaptureHotkey.Text = "Изменить клавишу...";
            };
            Controls.Add(btnResetHotkey);

            // Microphone
            y += 36;
            Label lblMic = new Label();
            lblMic.Text = "Микрофон:";
            lblMic.Location = new Point(xLabel, y);
            lblMic.AutoSize = true;
            Controls.Add(lblMic);

            y += 22;
            _cmbMicrophone = new ComboBox();
            _cmbMicrophone.Location = new Point(xField, y);
            _cmbMicrophone.Width = fullW;
            _cmbMicrophone.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (MicrophoneInfo mic in AudioRecorder.GetMicrophones())
            {
                _cmbMicrophone.Items.Add(mic);
            }
            Controls.Add(_cmbMicrophone);

            // Auto-stop on silence
            y += 36;
            _chkAutoStop = new CheckBox();
            _chkAutoStop.Text = "Автоматически останавливать запись после паузы (как на часах)";
            _chkAutoStop.Location = new Point(xLabel, y);
            _chkAutoStop.AutoSize = true;
            _chkAutoStop.CheckedChanged += delegate { UpdateSilenceControlsEnabled(); };
            Controls.Add(_chkAutoStop);

            y += 26;
            Label lblPause = new Label();
            lblPause.Text = "Пауза (сек):";
            lblPause.Location = new Point(xLabel + 20, y + 3);
            lblPause.AutoSize = true;
            Controls.Add(lblPause);

            _numSilenceSeconds = new NumericUpDown();
            _numSilenceSeconds.Location = new Point(120, y);
            _numSilenceSeconds.Width = 65;
            _numSilenceSeconds.DecimalPlaces = 1;
            _numSilenceSeconds.Increment = 0.2M;
            _numSilenceSeconds.Minimum = 0.8M;
            _numSilenceSeconds.Maximum = 10.0M;
            Controls.Add(_numSilenceSeconds);

            Label lblSens = new Label();
            lblSens.Text = "Порог тишины:";
            lblSens.Location = new Point(210, y + 3);
            lblSens.AutoSize = true;
            Controls.Add(lblSens);

            _trkThreshold = new TrackBar();
            _trkThreshold.Location = new Point(315, y - 4);
            _trkThreshold.Size = new Size(175, 32);
            _trkThreshold.Minimum = 1;
            _trkThreshold.Maximum = 25;
            _trkThreshold.TickFrequency = 4;
            _trkThreshold.Scroll += delegate
            {
                _lblThresholdValue.Text = _trkThreshold.Value.ToString();
            };
            Controls.Add(_trkThreshold);

            _lblThresholdValue = new Label();
            _lblThresholdValue.Location = new Point(496, y + 3);
            _lblThresholdValue.AutoSize = true;
            Controls.Add(_lblThresholdValue);

            // Insert mode
            y += 38;
            Label lblInsert = new Label();
            lblInsert.Text = "Способ вставки текста в активное окно:";
            lblInsert.Location = new Point(xLabel, y);
            lblInsert.AutoSize = true;
            Controls.Add(lblInsert);

            y += 22;
            _cmbInsertMode = new ComboBox();
            _cmbInsertMode.Location = new Point(xField, y);
            _cmbInsertMode.Width = 300;
            _cmbInsertMode.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbInsertMode.Items.Add("Буфер обмена (Ctrl+V — рекомендуется)");
            _cmbInsertMode.Items.Add("Прямой ввод символов (SendInput)");
            _cmbInsertMode.SelectedIndexChanged += delegate
            {
                _chkRestoreClipboard.Enabled = (_cmbInsertMode.SelectedIndex == 0);
            };
            Controls.Add(_cmbInsertMode);

            _chkRestoreClipboard = new CheckBox();
            _chkRestoreClipboard.Text = "Восстанавливать буфер";
            _chkRestoreClipboard.Location = new Point(332, y + 3);
            _chkRestoreClipboard.AutoSize = true;
            Controls.Add(_chkRestoreClipboard);

            // Behavior checkboxes
            y += 34;
            _chkPlaySounds = new CheckBox();
            _chkPlaySounds.Text = "Звуковые сигналы";
            _chkPlaySounds.Location = new Point(xLabel, y);
            _chkPlaySounds.AutoSize = true;
            Controls.Add(_chkPlaySounds);

            _chkShowOverlay = new CheckBox();
            _chkShowOverlay.Text = "Индикатор записи";
            _chkShowOverlay.Location = new Point(175, y);
            _chkShowOverlay.AutoSize = true;
            Controls.Add(_chkShowOverlay);

            _chkAutostart = new CheckBox();
            _chkAutostart.Text = "Запускать с Windows";
            _chkAutostart.Location = new Point(345, y);
            _chkAutostart.AutoSize = true;
            Controls.Add(_chkAutostart);

            // Prompt
            y += 32;
            Label lblPrompt = new Label();
            lblPrompt.Text = "Инструкция (промпт) для Gemini:";
            lblPrompt.Location = new Point(xLabel, y);
            lblPrompt.AutoSize = true;
            Controls.Add(lblPrompt);

            LinkLabel lnkResetPrompt = new LinkLabel();
            lnkResetPrompt.Text = "Сбросить по умолчанию";
            lnkResetPrompt.Location = new Point(392, y);
            lnkResetPrompt.AutoSize = true;
            lnkResetPrompt.LinkClicked += delegate
            {
                _txtPrompt.Text = AppSettings.DefaultPrompt;
            };
            Controls.Add(lnkResetPrompt);

            y += 22;
            _txtPrompt = new TextBox();
            _txtPrompt.Location = new Point(xField, y);
            _txtPrompt.Size = new Size(fullW, 82);
            _txtPrompt.Multiline = true;
            _txtPrompt.ScrollBars = ScrollBars.Vertical;
            Controls.Add(_txtPrompt);

            // Status + Buttons
            y += 94;
            _lblStatus = new Label();
            _lblStatus.Text = "Готово.";
            _lblStatus.ForeColor = Color.DimGray;
            _lblStatus.Location = new Point(xLabel, y + 6);
            _lblStatus.Size = new Size(340, 36);
            Controls.Add(_lblStatus);

            Button btnSave = new Button();
            btnSave.Text = "Сохранить";
            btnSave.Location = new Point(362, y + 4);
            btnSave.Size = new Size(88, 30);
            btnSave.Click += OnSaveClick;
            Controls.Add(btnSave);

            Button btnCancel = new Button();
            btnCancel.Text = "Отмена";
            btnCancel.Location = new Point(458, y + 4);
            btnCancel.Size = new Size(84, 30);
            btnCancel.DialogResult = DialogResult.Cancel;
            Controls.Add(btnCancel);

            AcceptButton = btnSave;
            CancelButton = btnCancel;
        }

        private void OnFormKeyDown(object sender, KeyEventArgs e)
        {
            if (!_capturingHotkey) return;

            e.SuppressKeyPress = true;
            e.Handled = true;

            if (e.KeyCode == Keys.Escape)
            {
                _capturingHotkey = false;
                _txtHotkey.Text = HotkeyManager.FormatHotkey(_pendingModifiers, _pendingKey);
                _btnCaptureHotkey.Text = "Изменить клавишу...";
                _lblStatus.Text = "Выбор клавиши отменён.";
                return;
            }

            // Ignore bare modifier presses
            if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.ShiftKey ||
                e.KeyCode == Keys.Menu || e.KeyCode == Keys.LWin || e.KeyCode == Keys.RWin)
            {
                return;
            }

            uint mods = 0;
            if (e.Control) mods |= HotkeyManager.MOD_CONTROL;
            if (e.Alt) mods |= HotkeyManager.MOD_ALT;
            if (e.Shift) mods |= HotkeyManager.MOD_SHIFT;

            // Require at least one modifier unless it's a function key (F1..F24) or Pause/Insert
            bool isFunctionKey = (e.KeyCode >= Keys.F1 && e.KeyCode <= Keys.F24) || e.KeyCode == Keys.Pause;
            if (mods == 0 && !isFunctionKey)
            {
                _lblStatus.ForeColor = Color.Firebrick;
                _lblStatus.Text = "Добавьте Ctrl/Alt/Shift или выберите F1–F12.";
                return;
            }

            _pendingModifiers = mods;
            _pendingKey = (uint)e.KeyCode;
            _capturingHotkey = false;
            _txtHotkey.Text = HotkeyManager.FormatHotkey(_pendingModifiers, _pendingKey);
            _btnCaptureHotkey.Text = "Изменить клавишу...";
            _lblStatus.ForeColor = Color.DarkGreen;
            _lblStatus.Text = "Выбрано: " + _txtHotkey.Text + ". Нажмите «Сохранить».";
        }

        private void LoadSettingsIntoUi()
        {
            _txtApiKey.Text = _settings.ApiKey ?? "";
            _cmbModel.Text = string.IsNullOrWhiteSpace(_settings.Model) ? AppSettings.DefaultModel : _settings.Model;

            _pendingModifiers = _settings.HotkeyModifiers;
            _pendingKey = _settings.HotkeyKey == 0 ? (uint)Keys.S : _settings.HotkeyKey;
            _txtHotkey.Text = HotkeyManager.FormatHotkey(_pendingModifiers, _pendingKey);
            _lblStatus.Text = "Текущая комбинация: " + _txtHotkey.Text;

            int selectedMic = 0;
            for (int i = 0; i < _cmbMicrophone.Items.Count; i++)
            {
                MicrophoneInfo info = _cmbMicrophone.Items[i] as MicrophoneInfo;
                if (info != null && info.DeviceIndex == _settings.MicrophoneDeviceIndex)
                {
                    selectedMic = i;
                    break;
                }
            }
            if (_cmbMicrophone.Items.Count > 0)
            {
                _cmbMicrophone.SelectedIndex = selectedMic;
            }

            _chkAutoStop.Checked = _settings.AutoStopOnSilence;
            decimal sec = (decimal)_settings.SilenceTimeoutSeconds;
            if (sec < _numSilenceSeconds.Minimum) sec = _numSilenceSeconds.Minimum;
            if (sec > _numSilenceSeconds.Maximum) sec = _numSilenceSeconds.Maximum;
            _numSilenceSeconds.Value = sec;

            int thr = _settings.SilenceThresholdPercent;
            if (thr < _trkThreshold.Minimum) thr = _trkThreshold.Minimum;
            if (thr > _trkThreshold.Maximum) thr = _trkThreshold.Maximum;
            _trkThreshold.Value = thr;
            _lblThresholdValue.Text = thr.ToString();

            _cmbInsertMode.SelectedIndex = (_settings.InsertMode == InsertMode.DirectUnicode) ? 1 : 0;
            _chkRestoreClipboard.Checked = _settings.RestoreClipboard;
            _chkRestoreClipboard.Enabled = (_cmbInsertMode.SelectedIndex == 0);

            _chkPlaySounds.Checked = _settings.PlaySounds;
            _chkShowOverlay.Checked = _settings.ShowOverlay;
            _chkAutostart.Checked = _settings.StartWithWindows;
            _txtPrompt.Text = string.IsNullOrWhiteSpace(_settings.Prompt) ? AppSettings.DefaultPrompt : _settings.Prompt;

            UpdateSilenceControlsEnabled();
        }

        private void UpdateSilenceControlsEnabled()
        {
            bool enabled = _chkAutoStop.Checked;
            _numSilenceSeconds.Enabled = enabled;
            _trkThreshold.Enabled = enabled;
        }

        private async void OnLoadModelsClick(object sender, EventArgs e)
        {
            string key = _txtApiKey.Text.Trim();
            if (string.IsNullOrEmpty(key))
            {
                MessageBox.Show(this, "Сначала вставьте Gemini API ключ.", "Проверка ключа", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _btnLoadModels.Enabled = false;
            _lblStatus.ForeColor = Color.DarkBlue;
            _lblStatus.Text = "Проверяю ключ и загружаю список моделей...";

            try
            {
                List<string> models = await GeminiClient.ListAvailableModelsAsync(key);
                string currentModel = _cmbModel.Text.Trim();

                _cmbModel.Items.Clear();
                foreach (string m in models)
                {
                    _cmbModel.Items.Add(m);
                }

                if (!string.IsNullOrEmpty(currentModel) && _cmbModel.Items.Contains(currentModel))
                {
                    _cmbModel.Text = currentModel;
                }
                else
                {
                    string preferred = PickPreferredModel(models);
                    if (!string.IsNullOrEmpty(preferred))
                    {
                        _cmbModel.Text = preferred;
                    }
                }

                _lblStatus.ForeColor = Color.DarkGreen;
                _lblStatus.Text = string.Format("Ключ рабочий! Загружено моделей: {0}.", models.Count);
            }
            catch (Exception ex)
            {
                _lblStatus.ForeColor = Color.Firebrick;
                _lblStatus.Text = "Ошибка проверки ключа.";
                MessageBox.Show(this, ex.Message, "Ошибка подключения к Gemini API", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _btnLoadModels.Enabled = true;
            }
        }

        private static string PickPreferredModel(List<string> models)
        {
            string[] priorities = new string[]
            {
                "gemini-3.5-flash-lite",
                "gemini-3.5-flash",
                "gemini-2.5-flash-lite",
                "gemini-2.5-flash"
            };

            foreach (string p in priorities)
            {
                foreach (string m in models)
                {
                    if (string.Equals(m, p, StringComparison.OrdinalIgnoreCase))
                    {
                        return m;
                    }
                }
            }

            foreach (string m in models)
            {
                if (m.IndexOf("flash", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return m;
                }
            }

            return models.Count > 0 ? models[0] : AppSettings.DefaultModel;
        }

        private void OnSaveClick(object sender, EventArgs e)
        {
            _settings.ApiKey = _txtApiKey.Text.Trim();
            _settings.Model = string.IsNullOrWhiteSpace(_cmbModel.Text) ? AppSettings.DefaultModel : _cmbModel.Text.Trim();
            _settings.HotkeyModifiers = _pendingModifiers;
            _settings.HotkeyKey = _pendingKey;

            MicrophoneInfo selectedMic = _cmbMicrophone.SelectedItem as MicrophoneInfo;
            _settings.MicrophoneDeviceIndex = selectedMic != null ? selectedMic.DeviceIndex : -1;

            _settings.AutoStopOnSilence = _chkAutoStop.Checked;
            _settings.SilenceTimeoutSeconds = (double)_numSilenceSeconds.Value;
            _settings.SilenceThresholdPercent = _trkThreshold.Value;
            _settings.InsertMode = (_cmbInsertMode.SelectedIndex == 1) ? InsertMode.DirectUnicode : InsertMode.ClipboardPaste;
            _settings.RestoreClipboard = _chkRestoreClipboard.Checked;
            _settings.PlaySounds = _chkPlaySounds.Checked;
            _settings.ShowOverlay = _chkShowOverlay.Checked;
            _settings.StartWithWindows = _chkAutostart.Checked;
            _settings.Prompt = string.IsNullOrWhiteSpace(_txtPrompt.Text) ? AppSettings.DefaultPrompt : _txtPrompt.Text.Trim();

            try
            {
                _settings.Save();
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось сохранить настройки: " + ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
