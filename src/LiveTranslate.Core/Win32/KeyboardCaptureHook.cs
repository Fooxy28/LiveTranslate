using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace LiveTranslate.Core.Win32;

/// <summary>
/// Low-level keyboard hook active only while Translate Bar is open, keeping the target window
/// focused while routing typing and editing shortcuts to the bar.
/// </summary>
public sealed class KeyboardCaptureHook : IDisposable
{
    private readonly NativeMethods.LowLevelKeyboardProc _proc;
    private IntPtr _hookId = IntPtr.Zero;

    public bool IsPaused { get; set; }

    public event Action<string>? TextTyped;
    public event Action<bool>? BackspacePressed;
    public event Action<bool>? DeletePressed;
    public event Action? SelectAllPressed;
    public event Action? PastePressed;
    public event Action? CopyPressed;
    public event Action? CutPressed;
    public event Action? NewLinePressed;
    public event Action? EnterCommitPressed;
    public event Action? EscapePressed;
    public event Action? LeftPressed;
    public event Action? RightPressed;
    public event Action? HomePressed;
    public event Action? EndPressed;
    public event Action? SwapLanguagesPressed;

    public KeyboardCaptureHook()
    {
        _proc = HookCallback;
    }

    public void Start()
    {
        if (_hookId != IntPtr.Zero) return;
        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        IntPtr hMod = NativeMethods.GetModuleHandle(curModule?.ModuleName);
        _hookId = NativeMethods.SetWindowsHookEx(NativeMethods.WhKeyboardLl, _proc, hMod, 0);
    }

    public void Stop()
    {
        if (_hookId == IntPtr.Zero) return;
        NativeMethods.UnhookWindowsHookEx(_hookId);
        _hookId = IntPtr.Zero;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !IsPaused && (wParam == (IntPtr)NativeMethods.WmKeyDown || wParam == (IntPtr)NativeMethods.WmSysKeyDown))
        {
            var info = Marshal.PtrToStructure<NativeMethods.KbdLlHookStruct>(lParam);

            // Always pass through our own injected SendInput keystrokes so they go straight to the chat box.
            if (info.dwExtraInfo == WindowInputService.InjectedExtraInfo || (info.flags & NativeMethods.LlkhfInjected) != 0)
                return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);

            bool ctrl = IsKeyDown(NativeMethods.VkControl);
            bool shift = IsKeyDown(NativeMethods.VkShift);
            bool alt = IsKeyDown(NativeMethods.VkMenu);

            // Pass through Alt combos (Alt+T, Alt+S, Alt+W, Alt+Tab)
            if (alt)
                return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);

            if (info.vkCode == NativeMethods.VkEscape)
            {
                EscapePressed?.Invoke();
                return (IntPtr)1;
            }

            if (info.vkCode == NativeMethods.VkReturn)
            {
                if (shift)
                    NewLinePressed?.Invoke();
                else
                    EnterCommitPressed?.Invoke();
                return (IntPtr)1;
            }

            if (info.vkCode == NativeMethods.VkBack)
            {
                BackspacePressed?.Invoke(ctrl);
                return (IntPtr)1;
            }

            if (info.vkCode == NativeMethods.VkDelete)
            {
                DeletePressed?.Invoke(ctrl);
                return (IntPtr)1;
            }

            if (!ctrl && !shift)
            {
                if (info.vkCode == NativeMethods.VkLeft) { LeftPressed?.Invoke(); return (IntPtr)1; }
                if (info.vkCode == NativeMethods.VkRight) { RightPressed?.Invoke(); return (IntPtr)1; }
                if (info.vkCode == NativeMethods.VkHome) { HomePressed?.Invoke(); return (IntPtr)1; }
                if (info.vkCode == NativeMethods.VkEnd) { EndPressed?.Invoke(); return (IntPtr)1; }
            }

            if (ctrl && shift && info.vkCode == NativeMethods.VkS)
            {
                SwapLanguagesPressed?.Invoke();
                return (IntPtr)1;
            }

            if (ctrl && !shift && info.vkCode == NativeMethods.VkA)
            {
                SelectAllPressed?.Invoke();
                return (IntPtr)1;
            }

            if (ctrl && !shift && info.vkCode == NativeMethods.VkV)
            {
                PastePressed?.Invoke();
                return (IntPtr)1;
            }

            if (ctrl && !shift && info.vkCode == NativeMethods.VkC)
            {
                CopyPressed?.Invoke();
                return (IntPtr)1;
            }

            if (ctrl && !shift && info.vkCode == NativeMethods.VkX)
            {
                CutPressed?.Invoke();
                return (IntPtr)1;
            }

            if (ctrl)
                return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);

            string? ch = TranslateVkToUnicode(info.vkCode, info.scanCode);
            if (!string.IsNullOrEmpty(ch) && !char.IsControl(ch[0]))
            {
                TextTyped?.Invoke(ch);
                return (IntPtr)1;
            }
        }

        return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private static bool IsKeyDown(int vk) => (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;

    private static string? TranslateVkToUnicode(uint vkCode, uint scanCode)
    {
        byte[] keyState = new byte[256];
        if (IsKeyDown(NativeMethods.VkShift)) keyState[NativeMethods.VkShift] = 0x80;
        if ((NativeMethods.GetKeyState(NativeMethods.VkCapital) & 0x0001) != 0) keyState[NativeMethods.VkCapital] = 0x01;

        var sb = new StringBuilder(8);
        IntPtr fgHwnd = NativeMethods.GetForegroundWindow();
        uint fgThread = fgHwnd != IntPtr.Zero ? NativeMethods.GetWindowThreadProcessId(fgHwnd, out _) : 0;
        IntPtr layout = NativeMethods.GetKeyboardLayout(fgThread);
        int len = NativeMethods.ToUnicodeEx(vkCode, scanCode, keyState, sb, sb.Capacity, 4, layout);
        return len > 0 ? sb.ToString(0, len) : null;
    }

    public void Dispose() => Stop();
}
