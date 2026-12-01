using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace GeminiVoiceType
{
    public class HotkeyManager : NativeWindow, IDisposable
    {
        private const int WM_HOTKEY = 0x0312;
        private const int HOTKEY_ID = 0x5456; // 'VT'

        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        private const uint MOD_NOREPEAT = 0x4000;

        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;

        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12; // Alt
        private const int VK_SHIFT = 0x10;
        private const int VK_LWIN = 0x5B;
        private const int VK_RWIN = 0x5C;

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        private readonly SynchronizationContext _uiContext;
        private LowLevelKeyboardProc _hookCallback; // Keep rooted against GC
        private IntPtr _hookHandle = IntPtr.Zero;

        private bool _registeredHotKey;
        private int _lastRegisterError;
        private uint _modifiers;
        private uint _vk;
        private bool _keyDownConsumed;
        private long _lastTriggerTicks;

        public event Action HotkeyPressed;

        public bool IsRegisterHotKeyActive
        {
            get { return _registeredHotKey; }
        }

        public bool IsLowLevelHookActive
        {
            get { return _hookHandle != IntPtr.Zero; }
        }

        public int LastRegisterError
        {
            get { return _lastRegisterError; }
        }

        public bool IsAnyActive
        {
            get { return _registeredHotKey || _hookHandle != IntPtr.Zero; }
        }

        public HotkeyManager()
        {
            _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            CreateHandle(new CreateParams());
            _hookCallback = HookCallback;
        }

        public bool Register(uint modifiers, uint virtualKey)
        {
            Unregister();

            _modifiers = modifiers & (MOD_CONTROL | MOD_ALT | MOD_SHIFT | MOD_WIN);
            _vk = virtualKey;
            _keyDownConsumed = false;

            // 1. Register Win32 global hotkey (works even when elevated/admin windows have focus)
            _registeredHotKey = RegisterHotKey(Handle, HOTKEY_ID, _modifiers | MOD_NOREPEAT, _vk);
            _lastRegisterError = _registeredHotKey ? 0 : Marshal.GetLastWin32Error();

            // 2. Also install WH_KEYBOARD_LL hook (catches hotkey even if another app reserved RegisterHotKey or AltGr quirks occur)
            using (Process curProcess = Process.GetCurrentProcess())
            using (ProcessModule curModule = curProcess.MainModule)
            {
                IntPtr hMod = GetModuleHandle(curModule != null ? curModule.ModuleName : null);
                _hookHandle = SetWindowsHookEx(WH_KEYBOARD_LL, _hookCallback, hMod, 0);
                if (_hookHandle == IntPtr.Zero)
                {
                    // Fallback with IntPtr.Zero module handle
                    _hookHandle = SetWindowsHookEx(WH_KEYBOARD_LL, _hookCallback, IntPtr.Zero, 0);
                }
            }

            AppLogger.Log(string.Format(
                "Hotkey register ({0}): RegisterHotKey={1} (err={2}), LowLevelHook={3}",
                FormatHotkey(_modifiers, _vk),
                _registeredHotKey,
                _lastRegisterError,
                IsLowLevelHookActive));

            return IsAnyActive;
        }

        public void Unregister()
        {
            if (_registeredHotKey && Handle != IntPtr.Zero)
            {
                UnregisterHotKey(Handle, HOTKEY_ID);
                _registeredHotKey = false;
            }

            if (_hookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookHandle);
                _hookHandle = IntPtr.Zero;
            }

            _keyDownConsumed = false;
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && _vk != 0)
            {
                int msg = wParam.ToInt32();
                bool isKeyDown = (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN);
                bool isKeyUp = (msg == WM_KEYUP || msg == WM_SYSKEYUP);

                if (isKeyDown || isKeyUp)
                {
                    KBDLLHOOKSTRUCT info = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));

                    if (info.vkCode == _vk)
                    {
                        if (isKeyUp)
                        {
                            _keyDownConsumed = false;
                        }
                        else if (isKeyDown && AreModifiersPressed())
                        {
                            if (!_keyDownConsumed)
                            {
                                _keyDownConsumed = true;
                                TriggerHotkeyDebounced("WH_KEYBOARD_LL");
                            }
                            // Swallow the key so active app doesn't also trigger Ctrl+Alt+S or type a character
                            return new IntPtr(1);
                        }
                    }
                }
            }

            return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        private bool AreModifiersPressed()
        {
            bool needCtrl = (_modifiers & MOD_CONTROL) != 0;
            bool needAlt = (_modifiers & MOD_ALT) != 0;
            bool needShift = (_modifiers & MOD_SHIFT) != 0;
            bool needWin = (_modifiers & MOD_WIN) != 0;

            bool hasCtrl = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
            bool hasAlt = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
            bool hasShift = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;
            bool hasWin = ((GetAsyncKeyState(VK_LWIN) & 0x8000) != 0) || ((GetAsyncKeyState(VK_RWIN) & 0x8000) != 0);

            return (hasCtrl == needCtrl) && (hasAlt == needAlt) && (hasShift == needShift) && (hasWin == needWin);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID)
            {
                TriggerHotkeyDebounced("WM_HOTKEY");
            }
            base.WndProc(ref m);
        }

        private void TriggerHotkeyDebounced(string source)
        {
            long now = Environment.TickCount & Int32.MaxValue;
            long prev = Interlocked.Read(ref _lastTriggerTicks);
            long diff = Math.Abs(now - prev);
            if (diff < 350)
            {
                return;
            }
            Interlocked.Exchange(ref _lastTriggerTicks, now);

            AppLogger.Log("Hotkey triggered via " + source);

            _uiContext.Post(delegate
            {
                Action handler = HotkeyPressed;
                if (handler != null)
                {
                    handler();
                }
            }, null);
        }

        public static string FormatHotkey(uint modifiers, uint vk)
        {
            string s = "";
            if ((modifiers & MOD_CONTROL) != 0) s += "Ctrl + ";
            if ((modifiers & MOD_ALT) != 0) s += "Alt + ";
            if ((modifiers & MOD_SHIFT) != 0) s += "Shift + ";
            if ((modifiers & MOD_WIN) != 0) s += "Win + ";
            Keys key = (Keys)vk;
            s += key.ToString();
            return s;
        }

        public void Dispose()
        {
            Unregister();
            if (Handle != IntPtr.Zero)
            {
                DestroyHandle();
            }
        }
    }
}
