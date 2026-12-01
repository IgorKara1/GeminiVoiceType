using System;
using System.IO;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace GeminiVoiceType
{
    public enum InsertMode
    {
        ClipboardPaste = 0,
        DirectUnicode = 1
    }

    public class AppSettings
    {
        public const string DefaultModel = "gemini-3.5-flash-lite";

        private const string LegacyDefaultPromptV1 =
            "Транскрибируй речь из этого аудио максимально точно на языке оригинала (русский, английский или смешанный). " +
            "Расставь правильную пунктуацию и заглавные буквы. Убери явные звуки-паразиты (эм, аа). " +
            "Выведи ТОЛЬКО распознанный текст, без кавычек, пояснений и комментариев. " +
            "Если речи нет или слышен только шум, верни пустую строку.";

        private const string LegacyDefaultPromptV2 =
            "Обработай речь из этого аудио по следующим правилам:\r\n" +
            "1. Если фраза начинается с голосовой команды «английский» (или «на английский», «по-английски») и далее идёт текст на русском — убери само слово-команду и переведи остальной текст на естественный, грамотный английский язык.\r\n" +
            "2. Если фраза начинается с голосовой команды «французский» (или «на французский», «по-французски») и далее идёт текст на русском — убери само слово-команду и переведи остальной текст на естественный, грамотный французский язык.\r\n" +
            "3. Во всех остальных случаях максимально точно транскрибируй речь на языке оригинала (русский, английский или смешанный).\r\n\r\n" +
            "Общие требования: расставь правильную пунктуацию и заглавные буквы, убери явные звуки-паразиты (эм, аа). " +
            "Выведи ТОЛЬКО итоговый текст, без кавычек, пояснений и комментариев. " +
            "Если речи нет или слышен только шум, верни пустую строку.";

        public const string DefaultPrompt =
            "Ты — голосовой ввод текста. Прослушай аудио и верни ТОЛЬКО готовый текст для вставки (без кавычек, меток и пояснений).\r\n" +
            "Правила:\r\n" +
            "- Если аудио начинается со слова «французский» (или «на французский», «по-французски») и далее идёт фраза на русском — УДАЛИ слово-команду и выведи ТОЛЬКО грамотный перевод фразы на французский язык.\r\n" +
            "- Если аудио начинается со слова «английский» (или «на английский», «по-английски») и далее идёт фраза на русском — УДАЛИ слово-команду и выведи ТОЛЬКО грамотный перевод фразы на английский язык.\r\n" +
            "- Во всех остальных случаях точно транскрибируй речь на языке оригинала с пунктуацией и заглавными буквами, убирая звуки-паразиты (эм, аа).\r\n" +
            "Примеры:\r\n" +
            "Аудио: «Французский, привет, как дела?» -> Salut, comment ça va ?\r\n" +
            "Аудио: «Английский, давай созвонимся завтра.» -> Let's have a call tomorrow.\r\n" +
            "Аудио: «Привет, как дела?» -> Привет, как дела?\r\n" +
            "Если речи нет (только шум/тишина), верни пустую строку.";

        public string ApiKey { get; set; }
        public string Model { get; set; }
        public string Prompt { get; set; }
        public uint HotkeyModifiers { get; set; }
        public uint HotkeyKey { get; set; }
        public int MicrophoneDeviceIndex { get; set; }
        public bool AutoStopOnSilence { get; set; }
        public double SilenceTimeoutSeconds { get; set; }
        public int SilenceThresholdPercent { get; set; }
        public InsertMode InsertMode { get; set; }
        public bool RestoreClipboard { get; set; }
        public bool PlaySounds { get; set; }
        public bool ShowOverlay { get; set; }
        public bool StartWithWindows { get; set; }

        public AppSettings()
        {
            ApiKey = "";
            Model = DefaultModel;
            Prompt = DefaultPrompt;
            HotkeyModifiers = HotkeyManager.MOD_CONTROL | HotkeyManager.MOD_ALT;
            HotkeyKey = (uint)System.Windows.Forms.Keys.S;
            MicrophoneDeviceIndex = -1; // Default system microphone (WAVE_MAPPER)
            AutoStopOnSilence = true;
            SilenceTimeoutSeconds = 2.0;
            SilenceThresholdPercent = 4;
            InsertMode = InsertMode.ClipboardPaste;
            RestoreClipboard = true;
            PlaySounds = true;
            ShowOverlay = true;
            StartWithWindows = false;
        }

        public static string SettingsDirectory
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "GeminiVoiceType");
            }
        }

        public static string SettingsPath
        {
            get { return Path.Combine(SettingsDirectory, "settings.json"); }
        }

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    string json = File.ReadAllText(SettingsPath);
                    JavaScriptSerializer serializer = new JavaScriptSerializer();
                    AppSettings loaded = serializer.Deserialize<AppSettings>(json);
                    if (loaded != null)
                    {
                        bool needsSave = false;
                        if (string.IsNullOrWhiteSpace(loaded.Model))
                            loaded.Model = DefaultModel;
                        string trimmedPrompt = (loaded.Prompt ?? "").Trim().Replace("\r\n", "\n");
                        if (string.IsNullOrWhiteSpace(trimmedPrompt) ||
                            string.Equals(trimmedPrompt, LegacyDefaultPromptV1.Replace("\r\n", "\n"), StringComparison.Ordinal) ||
                            string.Equals(trimmedPrompt, LegacyDefaultPromptV2.Replace("\r\n", "\n"), StringComparison.Ordinal))
                        {
                            loaded.Prompt = DefaultPrompt;
                            needsSave = true;
                        }
                        if (loaded.HotkeyKey == 0)
                        {
                            loaded.HotkeyModifiers = HotkeyManager.MOD_CONTROL | HotkeyManager.MOD_ALT;
                            loaded.HotkeyKey = (uint)System.Windows.Forms.Keys.S;
                        }
                        if (loaded.SilenceTimeoutSeconds < 0.8 || loaded.SilenceTimeoutSeconds > 15.0)
                            loaded.SilenceTimeoutSeconds = 2.0;
                        if (loaded.SilenceThresholdPercent < 1 || loaded.SilenceThresholdPercent > 50)
                            loaded.SilenceThresholdPercent = 4;
                        loaded.StartWithWindows = IsAutostartEnabled();
                        if (needsSave)
                        {
                            try { loaded.Save(); } catch { }
                        }
                        return loaded;
                    }
                }
            }
            catch
            {
                // Fall back to defaults if config is corrupted
            }

            AppSettings defaults = new AppSettings();
            defaults.StartWithWindows = IsAutostartEnabled();
            return defaults;
        }

        public void Save()
        {
            if (!Directory.Exists(SettingsDirectory))
            {
                Directory.CreateDirectory(SettingsDirectory);
            }

            JavaScriptSerializer serializer = new JavaScriptSerializer();
            string json = serializer.Serialize(this);
            File.WriteAllText(SettingsPath, json);
            SetAutostart(StartWithWindows);
        }

        private const string RunRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppRegistryValueName = "GeminiVoiceType";

        public static bool IsAutostartEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AppRegistryValueName);
                    return val != null && !string.IsNullOrEmpty(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        public static void SetAutostart(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, true))
                {
                    if (key == null) return;
                    if (enable)
                    {
                        string exePath = System.Windows.Forms.Application.ExecutablePath;
                        key.SetValue(AppRegistryValueName, "\"" + exePath + "\"");
                    }
                    else
                    {
                        if (key.GetValue(AppRegistryValueName) != null)
                        {
                            key.DeleteValue(AppRegistryValueName, false);
                        }
                    }
                }
            }
            catch
            {
                // Ignore registry access issues
            }
        }
    }
}
