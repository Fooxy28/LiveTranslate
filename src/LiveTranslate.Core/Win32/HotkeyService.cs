using System.Windows.Forms;

namespace LiveTranslate.Core.Win32;

public enum HotkeyAction
{
    TranslateBar = 1,
    SnipTranslate = 2,
    AutoWatch = 3,
    ToggleWatchEdit = 4
}

public sealed class HotkeyService : IDisposable
{
    private readonly MessageWindow _window;
    private readonly HashSet<int> _registeredIds = [];

    public event Action<HotkeyAction>? HotkeyPressed;

    public HotkeyService()
    {
        _window = new MessageWindow(OnHotKeyMessage);
    }

    public bool Register(HotkeyAction action, string hotkeyString)
    {
        Unregister(action);
        if (!TryParseHotkey(hotkeyString, out uint modifiers, out uint vk))
            return false;

        int id = (int)action;
        bool ok = NativeMethods.RegisterHotKey(_window.Handle, id, modifiers | NativeMethods.ModNoRepeat, vk);
        if (ok)
            _registeredIds.Add(id);
        return ok;
    }

    public void Unregister(HotkeyAction action)
    {
        int id = (int)action;
        if (_registeredIds.Remove(id))
            NativeMethods.UnregisterHotKey(_window.Handle, id);
    }

    public void UnregisterAll()
    {
        foreach (int id in _registeredIds.ToArray())
            NativeMethods.UnregisterHotKey(_window.Handle, id);
        _registeredIds.Clear();
    }

    public static bool TryParseHotkey(string? hotkeyString, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        if (string.IsNullOrWhiteSpace(hotkeyString))
            return false;

        string[] parts = hotkeyString.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
            return false;

        foreach (string part in parts)
        {
            switch (part.ToUpperInvariant())
            {
                case "ALT":
                    modifiers |= NativeMethods.ModAlt;
                    break;
                case "CTRL":
                case "CONTROL":
                    modifiers |= NativeMethods.ModControl;
                    break;
                case "SHIFT":
                    modifiers |= NativeMethods.ModShift;
                    break;
                case "WIN":
                case "WINDOWS":
                    modifiers |= NativeMethods.ModWin;
                    break;
                default:
                    if (Enum.TryParse<Keys>(part, ignoreCase: true, out var parsedKey))
                    {
                        vk = (uint)parsedKey;
                    }
                    else if (part.Length == 1 && char.IsLetterOrDigit(part[0]))
                    {
                        vk = char.ToUpperInvariant(part[0]);
                    }
                    else
                    {
                        return false;
                    }
                    break;
            }
        }

        return vk != 0;
    }

    private void OnHotKeyMessage(int id)
    {
        if (Enum.IsDefined(typeof(HotkeyAction), id))
            HotkeyPressed?.Invoke((HotkeyAction)id);
    }

    public void Dispose()
    {
        UnregisterAll();
        _window.DestroyHandle();
    }

    private sealed class MessageWindow : NativeWindow
    {
        private readonly Action<int> _callback;

        public MessageWindow(Action<int> callback)
        {
            _callback = callback;
            CreateHandle(new CreateParams());
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WmHotKey)
                _callback(m.WParam.ToInt32());

            base.WndProc(ref m);
        }
    }
}
