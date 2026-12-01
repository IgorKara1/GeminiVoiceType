using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace GeminiVoiceType
{
    public static class TextInjector
    {
        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;

        private const ushort VK_CONTROL = 0x11;
        private const ushort VK_MENU = 0x12; // Alt
        private const ushort VK_SHIFT = 0x10;
        private const ushort VK_V = 0x56;

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)]
            public MOUSEINPUT mi;
            [FieldOffset(0)]
            public KEYBDINPUT ki;
            [FieldOffset(0)]
            public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        public static void InsertText(string text, InsertMode mode, bool restoreClipboard)
        {
            if (string.IsNullOrEmpty(text)) return;

            WaitForModifiersRelease(800);

            if (mode == InsertMode.DirectUnicode)
            {
                SendUnicodeText(text);
            }
            else
            {
                PasteViaClipboard(text, restoreClipboard);
            }
        }

        private static void WaitForModifiersRelease(int maxWaitMs)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(maxWaitMs);
            while (DateTime.UtcNow < deadline)
            {
                bool ctrlDown = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
                bool altDown = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
                bool shiftDown = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;

                if (!ctrlDown && !altDown && !shiftDown)
                {
                    break;
                }
                Thread.Sleep(20);
            }
        }

        private static void PasteViaClipboard(string text, bool restoreClipboard)
        {
            bool hadPreviousText = false;
            string previousText = null;

            if (restoreClipboard)
            {
                try
                {
                    if (Clipboard.ContainsText())
                    {
                        previousText = Clipboard.GetText();
                        hadPreviousText = true;
                    }
                }
                catch
                {
                    hadPreviousText = false;
                }
            }

            bool setOk = TrySetClipboardText(text);
            if (!setOk)
            {
                // Fallback to direct Unicode typing if clipboard is locked
                SendUnicodeText(text);
                return;
            }

            Thread.Sleep(35);

            INPUT[] inputs = new INPUT[4];
            inputs[0] = MakeKeyInput(VK_CONTROL, 0, 0);
            inputs[1] = MakeKeyInput(VK_V, 0, 0);
            inputs[2] = MakeKeyInput(VK_V, 0, KEYEVENTF_KEYUP);
            inputs[3] = MakeKeyInput(VK_CONTROL, 0, KEYEVENTF_KEYUP);

            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));

            if (restoreClipboard && hadPreviousText && previousText != null)
            {
                // Restore clipboard asynchronously after target app finishes reading Ctrl+V
                string textToRestore = previousText;
                System.Windows.Forms.Timer restoreTimer = new System.Windows.Forms.Timer();
                restoreTimer.Interval = 250;
                restoreTimer.Tick += delegate
                {
                    restoreTimer.Stop();
                    restoreTimer.Dispose();
                    TrySetClipboardText(textToRestore);
                };
                restoreTimer.Start();
            }
        }

        public static bool TrySetClipboardText(string text)
        {
            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    Clipboard.SetText(text);
                    return true;
                }
                catch
                {
                    Thread.Sleep(25);
                }
            }
            return false;
        }

        private static void SendUnicodeText(string text)
        {
            string normalized = text.Replace("\r\n", "\n").Replace("\r", "\n");
            List<INPUT> inputs = new List<INPUT>(normalized.Length * 2);

            for (int i = 0; i < normalized.Length; i++)
            {
                char ch = normalized[i];
                if (ch == '\n')
                {
                    inputs.Add(MakeKeyInput(0x0D, 0, 0));
                    inputs.Add(MakeKeyInput(0x0D, 0, KEYEVENTF_KEYUP));
                }
                else
                {
                    inputs.Add(MakeKeyInput(0, ch, KEYEVENTF_UNICODE));
                    inputs.Add(MakeKeyInput(0, ch, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP));
                }
            }

            if (inputs.Count > 0)
            {
                SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(INPUT)));
            }
        }

        private static INPUT MakeKeyInput(ushort vk, ushort scan, uint flags)
        {
            INPUT input = new INPUT();
            input.type = INPUT_KEYBOARD;
            input.U.ki.wVk = vk;
            input.U.ki.wScan = scan;
            input.U.ki.dwFlags = flags;
            input.U.ki.time = 0;
            input.U.ki.dwExtraInfo = IntPtr.Zero;
            return input;
        }
    }
}
