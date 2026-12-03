using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace TyperHyper
{
    public static class SafeClipboard
    {
        public static bool SetText(string text)
        {
            if (text == null) text = "";
            try
            {
                Clipboard.SetDataObject(text, true, 6, 40);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    public sealed class KeyboardTriggerHook : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const uint LLKHF_INJECTED = 0x00000010;

        private const int VK_BACK = 0x08;
        private const int VK_TAB = 0x09;
        private const int VK_RETURN = 0x0D;
        private const int VK_SHIFT = 0x10;
        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12;
        private const int VK_CAPITAL = 0x14;
        private const int VK_ESCAPE = 0x1B;
        private const int VK_END = 0x23;
        private const int VK_HOME = 0x24;
        private const int VK_LEFT = 0x25;
        private const int VK_UP = 0x26;
        private const int VK_RIGHT = 0x27;
        private const int VK_DOWN = 0x28;
        private const int VK_DELETE = 0x2E;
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

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int nVirtKey);

        [DllImport("user32.dll")]
        private static extern int ToUnicodeEx(
            uint wVirtKey,
            uint wScanCode,
            byte[] lpKeyState,
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pwszBuff,
            int cchBuff,
            uint wFlags,
            IntPtr dwhkl);

        [DllImport("user32.dll")]
        private static extern IntPtr GetKeyboardLayout(uint idThread);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        private readonly LowLevelKeyboardProc _proc;
        private IntPtr _hookId = IntPtr.Zero;
        private readonly StringBuilder _buffer = new StringBuilder();
        private string _triggerKeyword = "/go";
        private IntPtr _lastForegroundWnd = IntPtr.Zero;
        private readonly object _lock = new object();

        public event Action TriggerDetected;
        public event Action EscapePressed;

        public string TriggerKeyword
        {
            get
            {
                lock (_lock) { return _triggerKeyword; }
            }
            set
            {
                lock (_lock)
                {
                    _triggerKeyword = string.IsNullOrWhiteSpace(value) ? "/go" : value.Trim();
                    _buffer.Clear();
                }
            }
        }

        public KeyboardTriggerHook()
        {
            _proc = HookCallback;
        }

        public bool Install()
        {
            if (_hookId != IntPtr.Zero) return true;
            using (Process curProcess = Process.GetCurrentProcess())
            using (ProcessModule curModule = curProcess.MainModule)
            {
                IntPtr hMod = GetModuleHandle(curModule.ModuleName);
                _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, hMod, 0);
            }
            return _hookId != IntPtr.Zero;
        }

        public void ClearBuffer()
        {
            lock (_lock)
            {
                _buffer.Clear();
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                KBDLLHOOKSTRUCT info = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                if ((info.flags & LLKHF_INJECTED) == 0)
                {
                    int msg = wParam.ToInt32();
                    if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                    {
                        ProcessKeyDown((int)info.vkCode, info.scanCode);
                    }
                }
            }
            return CallNextHookEx(_hookId, nCode, wParam, lParam);
        }

        private void ProcessKeyDown(int vkCode, uint scanCode)
        {
            if (vkCode == VK_ESCAPE)
            {
                ClearBuffer();
                if (EscapePressed != null)
                {
                    EscapePressed();
                }
                return;
            }

            IntPtr fg = GetForegroundWindow();
            lock (_lock)
            {
                if (fg != _lastForegroundWnd)
                {
                    _lastForegroundWnd = fg;
                    _buffer.Clear();
                }
            }

            bool ctrlDown = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
            bool altDown = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
            bool winDown = (GetAsyncKeyState(VK_LWIN) & 0x8000) != 0 || (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0;

            if (ctrlDown || altDown || winDown)
            {
                ClearBuffer();
                return;
            }

            if (vkCode == VK_SHIFT || vkCode == 0xA0 || vkCode == 0xA1 || vkCode == VK_CAPITAL)
            {
                return;
            }

            if (vkCode == VK_BACK)
            {
                lock (_lock)
                {
                    if (_buffer.Length > 0)
                    {
                        _buffer.Remove(_buffer.Length - 1, 1);
                    }
                }
                return;
            }

            if (vkCode == VK_RETURN || vkCode == VK_TAB ||
                vkCode == VK_LEFT || vkCode == VK_RIGHT || vkCode == VK_UP || vkCode == VK_DOWN ||
                vkCode == VK_HOME || vkCode == VK_END || vkCode == VK_DELETE)
            {
                ClearBuffer();
                return;
            }

            string typed = VkToText(vkCode, scanCode, fg);
            if (string.IsNullOrEmpty(typed))
            {
                return;
            }

            bool matched = false;
            lock (_lock)
            {
                _buffer.Append(typed);
                if (_buffer.Length > 64)
                {
                    _buffer.Remove(0, _buffer.Length - 64);
                }

                string current = _buffer.ToString();
                if (!string.IsNullOrEmpty(_triggerKeyword) &&
                    current.EndsWith(_triggerKeyword, StringComparison.OrdinalIgnoreCase))
                {
                    _buffer.Clear();
                    matched = true;
                }
            }

            if (matched && TriggerDetected != null)
            {
                TriggerDetected();
            }
        }

        private static string VkToText(int vkCode, uint scanCode, IntPtr fgWnd)
        {
            byte[] keyState = new byte[256];
            if ((GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0)
            {
                keyState[VK_SHIFT] = 0x80;
            }
            if ((GetKeyState(VK_CAPITAL) & 0x0001) != 0)
            {
                keyState[VK_CAPITAL] = 0x01;
            }

            uint fgPid;
            uint fgThread = fgWnd != IntPtr.Zero ? GetWindowThreadProcessId(fgWnd, out fgPid) : 0;
            IntPtr layout = GetKeyboardLayout(fgThread);

            StringBuilder sb = new StringBuilder(8);
            int rc = ToUnicodeEx((uint)vkCode, scanCode, keyState, sb, sb.Capacity, 4, layout);
            if (rc > 0)
            {
                return sb.ToString(0, rc);
            }
            if (rc == 0)
            {
                rc = ToUnicodeEx((uint)vkCode, scanCode, keyState, sb, sb.Capacity, 0, layout);
                if (rc > 0)
                {
                    return sb.ToString(0, rc);
                }
            }

            return null;
        }

        public void Dispose()
        {
            if (_hookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookId);
                _hookId = IntPtr.Zero;
            }
        }
    }

    public static class TextInjector
    {
        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;

        private const ushort VK_BACK = 0x08;
        private const ushort VK_TAB = 0x09;
        private const ushort VK_RETURN = 0x0D;
        private const ushort VK_SHIFT = 0x10;
        private const ushort VK_CONTROL = 0x11;
        private const ushort VK_MENU = 0x12;
        private const ushort VK_V = 0x56;
        private const ushort VK_LWIN = 0x5B;
        private const ushort VK_RWIN = 0x5C;
        private const ushort VK_LSHIFT = 0xA0;
        private const ushort VK_RSHIFT = 0xA1;
        private const ushort VK_LCONTROL = 0xA2;
        private const ushort VK_RCONTROL = 0xA3;
        private const ushort VK_LMENU = 0xA4;
        private const ushort VK_RMENU = 0xA5;

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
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

        public static void EraseTriggerAndDeliver(
            int triggerLength,
            string content,
            DeliveryMode mode,
            int typingDelayMs,
            int typingJitterMs,
            Action<string> staClipboardSetter,
            Action<int, int> onTypingProgress,
            CancellationToken cancelToken)
        {
            if (content == null) content = "";

            ReleaseModifiersIfHeld();

            if (triggerLength > 0)
            {
                SendBackspaces(triggerLength);
                Thread.Sleep(25);
            }

            if (mode == DeliveryMode.InstantPaste)
            {
                if (staClipboardSetter != null)
                {
                    staClipboardSetter(content);
                }
                else
                {
                    SafeClipboard.SetText(content);
                }
                Thread.Sleep(40);
                SendCtrlV();
            }
            else
            {
                TypeLikeHuman(content, typingDelayMs, typingJitterMs, onTypingProgress, cancelToken);
            }
        }

        private static void ReleaseModifiersIfHeld()
        {
            ushort[] mods = new ushort[]
            {
                VK_SHIFT, VK_LSHIFT, VK_RSHIFT,
                VK_CONTROL, VK_LCONTROL, VK_RCONTROL,
                VK_MENU, VK_LMENU, VK_RMENU,
                VK_LWIN, VK_RWIN
            };

            List<INPUT> inputs = new List<INPUT>();
            for (int i = 0; i < mods.Length; i++)
            {
                if ((GetAsyncKeyState(mods[i]) & 0x8000) != 0)
                {
                    inputs.Add(MakeKeyInput(mods[i], 0, KEYEVENTF_KEYUP));
                }
            }
            if (inputs.Count > 0)
            {
                SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(INPUT)));
                Thread.Sleep(15);
            }
        }

        private static void SendBackspaces(int count)
        {
            List<INPUT> inputs = new List<INPUT>(count * 2);
            for (int i = 0; i < count; i++)
            {
                inputs.Add(MakeKeyInput(VK_BACK, 0, 0));
                inputs.Add(MakeKeyInput(VK_BACK, 0, KEYEVENTF_KEYUP));
            }
            SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(INPUT)));
        }

        private static void SendCtrlV()
        {
            int cbSize = Marshal.SizeOf(typeof(INPUT));
            SendInput(1, new INPUT[] { MakeKeyInput(VK_CONTROL, 0, 0) }, cbSize);
            Thread.Sleep(15);
            SendInput(2, new INPUT[]
            {
                MakeKeyInput(VK_V, 0, 0),
                MakeKeyInput(VK_V, 0, KEYEVENTF_KEYUP)
            }, cbSize);
            Thread.Sleep(15);
            SendInput(1, new INPUT[] { MakeKeyInput(VK_CONTROL, 0, KEYEVENTF_KEYUP) }, cbSize);
        }

        public static void TypeLikeHuman(
            string text,
            int baseDelayMs,
            int jitterMs,
            Action<int, int> onProgress,
            CancellationToken cancelToken)
        {
            if (string.IsNullOrEmpty(text)) return;

            string normalized = text.Replace("\r\n", "\n").Replace("\r", "\n");
            int total = normalized.Length;
            int clampedBase = Math.Max(1, Math.Min(250, baseDelayMs));
            int clampedJitter = Math.Max(0, Math.Min(100, jitterMs));
            Random rng = new Random();
            int cbSize = Marshal.SizeOf(typeof(INPUT));

            for (int i = 0; i < total; i++)
            {
                cancelToken.ThrowIfCancellationRequested();

                char ch = normalized[i];
                if (ch == '\n')
                {
                    INPUT[] enterInputs = new INPUT[]
                    {
                        MakeKeyInput(VK_RETURN, 0, 0),
                        MakeKeyInput(VK_RETURN, 0, KEYEVENTF_KEYUP)
                    };
                    SendInput(2, enterInputs, cbSize);
                }
                else if (ch == '\t')
                {
                    INPUT[] tabInputs = new INPUT[]
                    {
                        MakeKeyInput(VK_TAB, 0, 0),
                        MakeKeyInput(VK_TAB, 0, KEYEVENTF_KEYUP)
                    };
                    SendInput(2, tabInputs, cbSize);
                }
                else if (char.IsHighSurrogate(ch) && i + 1 < total && char.IsLowSurrogate(normalized[i + 1]))
                {
                    char low = normalized[i + 1];
                    INPUT[] pairInputs = new INPUT[]
                    {
                        MakeKeyInput(0, (ushort)ch, KEYEVENTF_UNICODE),
                        MakeKeyInput(0, (ushort)low, KEYEVENTF_UNICODE),
                        MakeKeyInput(0, (ushort)ch, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP),
                        MakeKeyInput(0, (ushort)low, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP)
                    };
                    SendInput(4, pairInputs, cbSize);
                    i++;
                }
                else
                {
                    INPUT[] charInputs = new INPUT[]
                    {
                        MakeKeyInput(0, (ushort)ch, KEYEVENTF_UNICODE),
                        MakeKeyInput(0, (ushort)ch, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP)
                    };
                    SendInput(2, charInputs, cbSize);
                }

                if (onProgress != null && (i % 12 == 0 || i == total - 1))
                {
                    onProgress(i + 1, total);
                }

                int delay = clampedBase;
                if (clampedJitter > 0)
                {
                    delay += rng.Next(-clampedJitter / 2, clampedJitter + 1);
                }
                if (ch == '\n')
                {
                    delay += Math.Min(35, clampedBase + 10);
                }
                else if (ch == ';' || ch == '{' || ch == '}' || ch == '.')
                {
                    delay += Math.Min(15, clampedBase / 2 + 2);
                }
                if (delay < 1) delay = 1;

                if (cancelToken.WaitHandle.WaitOne(delay))
                {
                    cancelToken.ThrowIfCancellationRequested();
                }
            }
        }

        private static INPUT MakeKeyInput(ushort vk, ushort scan, uint flags)
        {
            INPUT inp = new INPUT();
            inp.type = INPUT_KEYBOARD;
            inp.U.ki = new KEYBDINPUT
            {
                wVk = vk,
                wScan = scan,
                dwFlags = flags,
                time = 0,
                dwExtraInfo = IntPtr.Zero
            };
            return inp;
        }
    }

    public static class HotkeyParser
    {
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_NOREPEAT = 0x4000;

        public static bool TryParse(string text, out uint modifiers, out Keys key)
        {
            modifiers = 0;
            key = Keys.None;
            if (string.IsNullOrWhiteSpace(text)) return false;

            string[] parts = text.Split(new char[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string token = parts[i].Trim();
                if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                    token.Equals("Control", StringComparison.OrdinalIgnoreCase))
                {
                    modifiers |= MOD_CONTROL;
                }
                else if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                {
                    modifiers |= MOD_SHIFT;
                }
                else if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                {
                    modifiers |= MOD_ALT;
                }
                else
                {
                    Keys parsed;
                    if (Enum.TryParse(token, true, out parsed))
                    {
                        key = parsed;
                    }
                    else
                    {
                        return false;
                    }
                }
            }
            return key != Keys.None;
        }
    }
}
