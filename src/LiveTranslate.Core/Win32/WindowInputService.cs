using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LiveTranslate.Core.Win32;

/// <summary>
/// Pure state machine tracking how many characters of translated text are currently
/// injected into the target chat box, so updates only replace the changed suffix.
/// </summary>
public sealed class LiveSyncTracker
{
    public string LastSyncedText { get; private set; } = string.Empty;
    public int LastSyncedLength => LastSyncedText.Length;

    public (int BackspacesNeeded, string TextToPaste, bool NeedsUpdate) ComputeDelta(string newText)
    {
        string normalized = NormalizeLineEndings(newText);
        if (string.Equals(normalized, LastSyncedText, StringComparison.Ordinal))
            return (0, string.Empty, false);

        int commonPrefix = 0;
        int minLen = Math.Min(LastSyncedText.Length, normalized.Length);
        while (commonPrefix < minLen && LastSyncedText[commonPrefix] == normalized[commonPrefix])
            commonPrefix++;

        // Never split a UTF-16 surrogate pair (e.g. emojis sharing the same high surrogate).
        if (commonPrefix > 0 && char.IsHighSurrogate(LastSyncedText[commonPrefix - 1]))
            commonPrefix--;

        int backspaces = new StringInfo(LastSyncedText[commonPrefix..]).LengthInTextElements;
        string suffix = normalized[commonPrefix..];
        return (backspaces, suffix, true);
    }

    public void MarkSynced(string newText) => LastSyncedText = NormalizeLineEndings(newText);

    public int ConsumeRollbackLength()
    {
        int len = new StringInfo(LastSyncedText).LengthInTextElements;
        LastSyncedText = string.Empty;
        return len;
    }

    public void Reset() => LastSyncedText = string.Empty;

    public static string NormalizeLineEndings(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : text.Replace("\r\n", "\n").Replace('\r', '\n');
}

/// <summary>
/// Injects live translated text into the focused chat box via Shift+Left selection and Ctrl+V
/// without switching focus, preserving the user's clipboard for the duration of the session.
/// </summary>
public sealed class WindowInputService
{
    public static readonly IntPtr InjectedExtraInfo = new(0x4C54524E); // "LTRN"

    private readonly LiveSyncTracker _tracker = new();
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    private bool _hasSavedClipboard;
    private string? _savedClipboardText;
    private string? _lastInjectedClipboardText;
    private bool _clipboardTouchedInSession;
    private int _sessionId;

    public IntPtr TargetHwnd { get; private set; }
    public bool TargetRequiresElevation { get; private set; }
    public string LastSyncedText => _tracker.LastSyncedText;

    public void BeginSession(IntPtr selfHwnd)
    {
        _sessionId++;
        IntPtr fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero)
        {
            TargetHwnd = IntPtr.Zero;
            TargetRequiresElevation = false;
        }
        else if (fg != selfHwnd)
        {
            TargetHwnd = fg;
            TargetRequiresElevation = ElevationHelper.IsUipiBlockedForTarget(fg);
        }
        else if (TargetHwnd != IntPtr.Zero && !NativeMethods.IsWindow(TargetHwnd))
        {
            TargetHwnd = IntPtr.Zero;
            TargetRequiresElevation = false;
        }

        _tracker.Reset();
        _clipboardTouchedInSession = false;
        _lastInjectedClipboardText = null;
        BackupClipboardOnce();
    }

    /// <summary>
    /// Returns the user's real clipboard text (ignoring any internal text our Live Sync placed
    /// into the clipboard during the active session).
    /// </summary>
    public string? GetUserClipboardText()
    {
        string? current = null;
        RunOnSta(() =>
        {
            try
            {
                if (Clipboard.ContainsText())
                    current = Clipboard.GetText();
            }
            catch { }
        });

        if (_clipboardTouchedInSession &&
            _lastInjectedClipboardText is not null &&
            string.Equals(current, _lastInjectedClipboardText, StringComparison.Ordinal))
        {
            return _savedClipboardText;
        }

        return current;
    }

    public void SetUserClipboardText(string text)
    {
        _hasSavedClipboard = true;
        _savedClipboardText = text;
        _lastInjectedClipboardText = null;
        _clipboardTouchedInSession = false;
        TrySetClipboardVerified(text);
    }

    public async Task<bool> SyncLiveTextAsync(string translatedText)
    {
        if (TargetHwnd == IntPtr.Zero || !NativeMethods.IsWindow(TargetHwnd))
            return false;

        if (TargetRequiresElevation)
            return false;

        await _syncLock.WaitAsync();
        try
        {
            string normalized = LiveSyncTracker.NormalizeLineEndings(translatedText);
            var (backspaces, suffix, needsUpdate) = _tracker.ComputeDelta(normalized);
            if (!needsUpdate)
                return true;

            ReplaceSpanAtomically(backspaces, suffix);
            _tracker.MarkSynced(normalized);
            return true;
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<bool> CommitTextAsync(string finalText, bool autoSendEnter, bool liveSyncWasActive)
    {
        if (TargetHwnd == IntPtr.Zero || !NativeMethods.IsWindow(TargetHwnd))
        {
            await EndSessionRestoreClipboardAsync();
            return false;
        }

        if (TargetRequiresElevation)
        {
            await EndSessionRestoreClipboardAsync();
            return false;
        }

        await _syncLock.WaitAsync();
        try
        {
            string normalized = LiveSyncTracker.NormalizeLineEndings(finalText);
            if (liveSyncWasActive)
            {
                var (backspaces, suffix, needsUpdate) = _tracker.ComputeDelta(normalized);
                if (needsUpdate)
                    ReplaceSpanAtomically(backspaces, suffix);
            }
            else if (!string.IsNullOrEmpty(normalized))
            {
                ReplaceSpanAtomically(0, normalized);
            }

            if (autoSendEnter)
            {
                await Task.Delay(35);
                SendKeyTap(NativeMethods.VkReturn);
            }

            _tracker.Reset();
        }
        finally
        {
            _syncLock.Release();
        }

        await EndSessionRestoreClipboardAsync();
        return true;
    }

    public async Task RollbackAsync()
    {
        await _syncLock.WaitAsync();
        try
        {
            int backspaces = _tracker.ConsumeRollbackLength();
            if (backspaces > 0 && TargetHwnd != IntPtr.Zero && NativeMethods.IsWindow(TargetHwnd) && !TargetRequiresElevation)
                ReplaceSpanAtomically(backspaces, string.Empty);
        }
        finally
        {
            _syncLock.Release();
        }

        await EndSessionRestoreClipboardAsync();
    }

    public async Task EndSessionAsync()
    {
        _tracker.Reset();
        await EndSessionRestoreClipboardAsync();
    }

    /// <summary>
    /// Replaces charsToDelete text elements before the caret with replacementText
    /// in a single SendInput batch using Shift+Left selection and Ctrl+V.
    /// </summary>
    private void ReplaceSpanAtomically(int charsToDelete, string replacementText)
    {
        int del = Math.Min(Math.Max(0, charsToDelete), 500);
        bool hasReplacement = !string.IsNullOrEmpty(replacementText);
        if (del == 0 && !hasReplacement)
            return;

        // Clipboard is restored only when the bar closes, never mid-session.
        bool clipboardReady = false;
        if (hasReplacement)
        {
            clipboardReady = TrySetClipboardVerified(replacementText);
            if (clipboardReady)
            {
                _clipboardTouchedInSession = true;
                _lastInjectedClipboardText = replacementText;
            }
        }

        var inputs = new List<NativeMethods.Input>((del + 6) * 2);

        if (del == 1 && !hasReplacement)
        {
            inputs.Add(CreateVkInput(NativeMethods.VkBack, keyUp: false));
            inputs.Add(CreateVkInput(NativeMethods.VkBack, keyUp: true));
        }
        else if (del > 0)
        {
            inputs.Add(CreateVkInput(NativeMethods.VkShift, keyUp: false));
            for (int i = 0; i < del; i++)
            {
                inputs.Add(CreateVkInput(NativeMethods.VkLeft, keyUp: false, extended: true));
                inputs.Add(CreateVkInput(NativeMethods.VkLeft, keyUp: true, extended: true));
            }
            inputs.Add(CreateVkInput(NativeMethods.VkShift, keyUp: true));

            if (!hasReplacement)
            {
                inputs.Add(CreateVkInput(NativeMethods.VkBack, keyUp: false));
                inputs.Add(CreateVkInput(NativeMethods.VkBack, keyUp: true));
            }
        }

        if (hasReplacement)
        {
            if (clipboardReady)
            {
                inputs.Add(CreateVkInput(NativeMethods.VkControl, keyUp: false));
                inputs.Add(CreateVkInput(NativeMethods.VkV, keyUp: false));
                inputs.Add(CreateVkInput(NativeMethods.VkV, keyUp: true));
                inputs.Add(CreateVkInput(NativeMethods.VkControl, keyUp: true));
            }
            else
            {
                // Fallback if clipboard is locked by another process: direct Unicode injection
                foreach (char ch in replacementText)
                {
                    if (ch == '\n')
                    {
                        inputs.Add(CreateVkInput(NativeMethods.VkShift, keyUp: false));
                        inputs.Add(CreateVkInput(NativeMethods.VkReturn, keyUp: false));
                        inputs.Add(CreateVkInput(NativeMethods.VkReturn, keyUp: true));
                        inputs.Add(CreateVkInput(NativeMethods.VkShift, keyUp: true));
                    }
                    else
                    {
                        inputs.Add(CreateUnicodeInput(ch, keyUp: false));
                        inputs.Add(CreateUnicodeInput(ch, keyUp: true));
                    }
                }
            }
        }

        if (inputs.Count > 0)
        {
            var arr = inputs.ToArray();
            NativeMethods.SendInput((uint)arr.Length, arr, Marshal.SizeOf<NativeMethods.Input>());
        }
    }

    private void BackupClipboardOnce()
    {
        _hasSavedClipboard = false;
        _savedClipboardText = null;
        RunOnSta(() =>
        {
            try
            {
                if (Clipboard.ContainsText())
                {
                    _hasSavedClipboard = true;
                    _savedClipboardText = Clipboard.GetText();
                }
            }
            catch { }
        });
    }

    private async Task EndSessionRestoreClipboardAsync()
    {
        if (!_clipboardTouchedInSession || !_hasSavedClipboard || _savedClipboardText is null)
            return;

        int sessionId = _sessionId;
        string toRestore = _savedClipboardText;
        string? expectedInjected = _lastInjectedClipboardText;
        _clipboardTouchedInSession = false;

        // Wait generously so the target app finishes consuming the final Ctrl+V before restoring user's clipboard
        await Task.Delay(250);
        if (_sessionId != sessionId)
            return;

        RunOnSta(() =>
        {
            try
            {
                if (expectedInjected is not null &&
                    Clipboard.ContainsText() &&
                    !string.Equals(Clipboard.GetText(), expectedInjected, StringComparison.Ordinal))
                {
                    return;
                }

                Clipboard.SetText(toRestore);
            }
            catch { }
        });
    }

    private static bool TrySetClipboardVerified(string text)
    {
        bool ok = false;
        RunOnSta(() =>
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    Clipboard.SetText(text);
                    if (Clipboard.ContainsText() && string.Equals(Clipboard.GetText(), text, StringComparison.Ordinal))
                    {
                        ok = true;
                        return;
                    }
                }
                catch
                {
                    Thread.Sleep(10);
                }
            }
        });
        return ok;
    }

    private static void RunOnSta(Action action)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            action();
            return;
        }

        var thread = new Thread(() => action()) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(500);
    }

    private static void SendKeyTap(ushort vk)
    {
        var inputs = new[]
        {
            CreateVkInput(vk, keyUp: false),
            CreateVkInput(vk, keyUp: true)
        };
        NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.Input>());
    }

    private static NativeMethods.Input CreateVkInput(ushort vk, bool keyUp, bool extended = false) => new()
    {
        type = NativeMethods.InputKeyboard,
        u = new NativeMethods.InputUnion
        {
            ki = new NativeMethods.KeyboardInput
            {
                wVk = vk,
                dwFlags = (extended ? NativeMethods.KeyEventfExtendedKey : 0) | (keyUp ? NativeMethods.KeyEventfKeyUp : 0),
                dwExtraInfo = InjectedExtraInfo
            }
        }
    };

    private static NativeMethods.Input CreateUnicodeInput(char ch, bool keyUp) => new()
    {
        type = NativeMethods.InputKeyboard,
        u = new NativeMethods.InputUnion
        {
            ki = new NativeMethods.KeyboardInput
            {
                wVk = 0,
                wScan = ch,
                dwFlags = NativeMethods.KeyEventfUnicode | (keyUp ? NativeMethods.KeyEventfKeyUp : 0),
                dwExtraInfo = InjectedExtraInfo
            }
        }
    };
}
