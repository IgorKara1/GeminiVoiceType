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

    public enum DictationMode
    {
        Original = 0,
        TranslateRuToEn = 1,
        TranslateRuToFr = 2
    }

    public class AppSettings
    {
        public const string DefaultModel = "gemini-3.5-flash-lite";
        public const string DefaultPrompt =
            "Транскрибируй речь из этого аудио максимально точно на языке оригинала (русский, английский или смешанный). " +
            "Расставь правильную пунктуацию и заглавные буквы. Убери явные звуки-паразиты (эм, аа). " +
            "Выведи ТОЛЬКО распознанный текст, без кавычек, пояснений и комментариев. " +
            "Если речи нет или слышен только шум, верни пустую строку.";

        public const string PromptRuToEn =
            "Прослушай русскую речь в этом аудио и переведи её на естественный, грамотный английский язык. " +
            "Сохрани смысл, тон и правильную пунктуацию. Убери слова-паразиты и оговорки. " +
            "Выведи ТОЛЬКО итоговый перевод на английском языке, без кавычек, оригинала и каких-либо пояснений. " +
            "Если речи нет или слышен только шум, верни пустую строку.";

        public const string PromptRuToFr =
            "Прослушай русскую речь в этом аудио и переведи её на естественный, грамотный французский язык. " +
            "Сохрани смысл, тон и правильную пунктуацию. Убери слова-паразиты и оговорки. " +
            "Выведи ТОЛЬКО итоговый перевод на французском языке, без кавычек, оригинала и каких-либо пояснений. " +
            "Если речи нет или слышен только шум, верни пустую строку.";

        public string ApiKey { get; set; }
        public string Model { get; set; }
        public string Prompt { get; set; }
        public DictationMode DictationMode { get; set; }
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
            DictationMode = DictationMode.Original;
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

        public string GetEffectivePrompt()
        {
            switch (DictationMode)
            {
                case DictationMode.TranslateRuToEn:
                    return PromptRuToEn;
                case DictationMode.TranslateRuToFr:
                    return PromptRuToFr;
                default:
                    return string.IsNullOrWhiteSpace(Prompt) ? DefaultPrompt : Prompt;
            }
        }

        public string GetModeBadge()
        {
            switch (DictationMode)
            {
                case DictationMode.TranslateRuToEn:
                    return "RU→EN";
                case DictationMode.TranslateRuToFr:
                    return "RU→FR";
                default:
                    return "";
            }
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
                        if (string.IsNullOrWhiteSpace(loaded.Model))
                            loaded.Model = DefaultModel;
                        if (string.IsNullOrWhiteSpace(loaded.Prompt))
                            loaded.Prompt = DefaultPrompt;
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
