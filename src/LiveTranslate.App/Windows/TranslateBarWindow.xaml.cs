using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LiveTranslate.Core.Config;
using LiveTranslate.Core.Translation;
using LiveTranslate.Core.Win32;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;

namespace LiveTranslate.App.Windows;

public partial class TranslateBarWindow : Window
{
    private readonly AppConfig _config;
    private readonly ConfigService _configService;
    private readonly TranslationManager _translationManager;
    private readonly WindowInputService _inputService;
    private readonly KeyboardCaptureHook _keyboardHook;
    private readonly SourceTextBuffer _buffer = new();
    private readonly DispatcherTimer _debounceTimer;

    private CancellationTokenSource? _translateCts;
    private string _latestTranslation = string.Empty;
    private bool _isInitializing = true;
    private bool _isClosing;

    public event Action? RestartAsAdminRequested;

    public TranslateBarWindow(
        AppConfig config,
        ConfigService configService,
        TranslationManager translationManager,
        WindowInputService inputService)
    {
        InitializeComponent();

        _config = config;
        _configService = configService;
        _translationManager = translationManager;
        _inputService = inputService;

        _debounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(Math.Clamp(_config.DebounceMs, 150, 1500))
        };
        _debounceTimer.Tick += DebounceTimer_Tick;

        _keyboardHook = new KeyboardCaptureHook();
        _keyboardHook.TextTyped += ch => Dispatcher.BeginInvoke(() => OnTextTyped(ch));
        _keyboardHook.BackspacePressed += ctrl => Dispatcher.BeginInvoke(() => OnBackspacePressed(ctrl));
        _keyboardHook.DeletePressed += ctrl => Dispatcher.BeginInvoke(() => OnDeletePressed(ctrl));
        _keyboardHook.SelectAllPressed += () => Dispatcher.BeginInvoke(OnSelectAllPressed);
        _keyboardHook.PastePressed += () => Dispatcher.BeginInvoke(OnPastePressed);
        _keyboardHook.CopyPressed += () => Dispatcher.BeginInvoke(OnCopyPressed);
        _keyboardHook.CutPressed += () => Dispatcher.BeginInvoke(OnCutPressed);
        _keyboardHook.NewLinePressed += () => Dispatcher.BeginInvoke(OnNewLinePressed);
        _keyboardHook.EnterCommitPressed += () => Dispatcher.BeginInvoke(async () => await CommitAndHideAsync());
        _keyboardHook.EscapePressed += () => Dispatcher.BeginInvoke(async () => await CancelAndHideAsync());
        _keyboardHook.LeftPressed += () => Dispatcher.BeginInvoke(() => { _buffer.MoveLeft(); UpdateSourceDisplay(); });
        _keyboardHook.RightPressed += () => Dispatcher.BeginInvoke(() => { _buffer.MoveRight(); UpdateSourceDisplay(); });
        _keyboardHook.HomePressed += () => Dispatcher.BeginInvoke(() => { _buffer.MoveHome(); UpdateSourceDisplay(); });
        _keyboardHook.EndPressed += () => Dispatcher.BeginInvoke(() => { _buffer.MoveEnd(); UpdateSourceDisplay(); });
        _keyboardHook.SwapLanguagesPressed += () => Dispatcher.BeginInvoke(() => SwapButton_Click(this, new RoutedEventArgs()));

        PopulateLanguages();
        UpdateSyncModeUi();
        _isInitializing = false;

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            OverlayWindowHelper.SetClickThrough(hwnd, clickThrough: false, noActivate: true);
        };
    }

    public void OpenForActiveTarget()
    {
        _isClosing = false;
        IntPtr selfHwnd = new WindowInteropHelper(this).Handle;
        _inputService.BeginSession(selfHwnd);

        ElevationBanner.Visibility = _inputService.TargetRequiresElevation
            ? Visibility.Visible
            : Visibility.Collapsed;

        _debounceTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_config.DebounceMs, 150, 1500));
        _buffer.Clear();
        _latestTranslation = string.Empty;
        UpdateSourceDisplay();
        PreviewText.Text = "Hasil terjemahan akan muncul live di sini";
        PreviewText.Foreground = (Brush)FindResource("PreviewTextBrush");
        StatusText.Text = _config.LiveSyncEnabled ? "Live Sync aktif" : "Mode Enter";

        PositionWindow();
        Show();
        _keyboardHook.IsPaused = false;
        _keyboardHook.Start();
    }

    public void CloseWithoutRollback()
    {
        if (_isClosing) return;
        _isClosing = true;
        _debounceTimer.Stop();
        CancelPendingTranslation();
        _keyboardHook.Stop();
        Hide();
        _buffer.Clear();
        _latestTranslation = string.Empty;
        _ = _inputService.EndSessionAsync();
    }

    public void DisposeHook()
    {
        CancelPendingTranslation();
        _keyboardHook.Dispose();
    }

    public void RefreshFromConfig()
    {
        _isInitializing = true;
        SourceLangCombo.SelectedItem = LanguageCatalog.FindByCode(_config.TypingSourceLang, allowAuto: true);
        TargetLangCombo.SelectedItem = LanguageCatalog.FindByCode(_config.TypingTargetLang, allowAuto: false);
        UpdateSyncModeUi();
        _debounceTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_config.DebounceMs, 150, 1500));
        _isInitializing = false;
    }

    private void CancelPendingTranslation()
    {
        if (_translateCts is null) return;
        _translateCts.Cancel();
        _translateCts.Dispose();
        _translateCts = null;
    }

    private void PopulateLanguages()
    {
        SourceLangCombo.ItemsSource = LanguageCatalog.SourceLanguages;
        TargetLangCombo.ItemsSource = LanguageCatalog.TargetLanguages;

        SourceLangCombo.SelectedItem = LanguageCatalog.FindByCode(_config.TypingSourceLang, allowAuto: true);
        TargetLangCombo.SelectedItem = LanguageCatalog.FindByCode(_config.TypingTargetLang, allowAuto: false);
    }

    private void PositionWindow()
    {
        double vsLeft = SystemParameters.VirtualScreenLeft;
        double vsTop = SystemParameters.VirtualScreenTop;
        double vsRight = vsLeft + SystemParameters.VirtualScreenWidth;
        double vsBottom = vsTop + SystemParameters.VirtualScreenHeight;

        if (_config.BarLeft.HasValue && _config.BarTop.HasValue &&
            _config.BarLeft.Value >= vsLeft - 50 && _config.BarLeft.Value <= vsRight - 100 &&
            _config.BarTop.Value >= vsTop - 20 && _config.BarTop.Value <= vsBottom - 60)
        {
            Left = _config.BarLeft.Value;
            Top = _config.BarTop.Value;
        }
        else
        {
            var workArea = MonitorHelper.GetCursorWorkAreaDip(this);
            Left = workArea.Left + (workArea.Width - Width) / 2;
            Top = workArea.Bottom - 165;
        }
    }

    private void UpdateSyncModeUi()
    {
        if (_config.LiveSyncEnabled)
        {
            SyncModeText.Text = "Live";
            SyncDot.Fill = (Brush)FindResource("SuccessBrush");
        }
        else
        {
            SyncModeText.Text = "Enter";
            SyncDot.Fill = (Brush)FindResource("WarningBrush");
        }
    }

    private void UpdateSourceDisplay()
    {
        SourceDisplayText.Inlines.Clear();
        string text = _buffer.Text;
        bool empty = string.IsNullOrEmpty(text);
        PlaceholderText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;

        if (empty)
            return;

        if (_buffer.IsAllSelected)
        {
            SourceDisplayText.Inlines.Add(new Run(text)
            {
                Background = new SolidColorBrush(Color.FromRgb(37, 99, 235)),
                Foreground = new SolidColorBrush(Colors.White)
            });
        }
        else
        {
            int caret = Math.Clamp(_buffer.CaretIndex, 0, text.Length);
            string before = text[..caret];
            string after = text[caret..];

            if (!string.IsNullOrEmpty(before))
                SourceDisplayText.Inlines.Add(new Run(before));

            SourceDisplayText.Inlines.Add(new Run("▏")
            {
                Foreground = (Brush)FindResource("AccentBrush"),
                FontWeight = FontWeights.Bold
            });

            if (!string.IsNullOrEmpty(after))
                SourceDisplayText.Inlines.Add(new Run(after));
        }

        if (_buffer.CaretIndex >= text.Length)
            SourceScrollViewer.ScrollToEnd();
    }

    private void OnTextTyped(string ch)
    {
        if (!IsVisible) return;
        if (_buffer.InsertText(ch))
        {
            UpdateSourceDisplay();
            TriggerDebouncedTranslation();
        }
    }

    private void OnNewLinePressed()
    {
        if (!IsVisible) return;
        if (_buffer.InsertNewLine())
        {
            UpdateSourceDisplay();
            TriggerDebouncedTranslation();
        }
    }

    private void OnBackspacePressed(bool ctrlHeld)
    {
        if (!IsVisible) return;
        if (_buffer.Backspace(ctrlHeld))
        {
            UpdateSourceDisplay();
            TriggerDebouncedTranslation();
        }
    }

    private void OnDeletePressed(bool ctrlHeld)
    {
        if (!IsVisible) return;
        if (_buffer.Delete(ctrlHeld))
        {
            UpdateSourceDisplay();
            TriggerDebouncedTranslation();
        }
    }

    private void OnSelectAllPressed()
    {
        if (!IsVisible) return;
        _buffer.SelectAll();
        UpdateSourceDisplay();
    }

    private void OnPastePressed()
    {
        if (!IsVisible) return;
        string? raw = _inputService.GetUserClipboardText();
        if (string.IsNullOrEmpty(raw)) return;

        string normalized = LiveSyncTracker.NormalizeLineEndings(raw);
        if (_buffer.InsertText(normalized))
        {
            UpdateSourceDisplay();
            TriggerDebouncedTranslation();
        }
    }

    private void OnCopyPressed()
    {
        if (!IsVisible || string.IsNullOrEmpty(_buffer.Text)) return;
        _inputService.SetUserClipboardText(_buffer.Text);
        StatusText.Text = "Teks disalin";
    }

    private void OnCutPressed()
    {
        if (!IsVisible || string.IsNullOrEmpty(_buffer.Text)) return;
        _inputService.SetUserClipboardText(_buffer.Text);
        _buffer.Clear();
        UpdateSourceDisplay();
        TriggerDebouncedTranslation();
    }

    private void PreviewText_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (string.IsNullOrEmpty(_latestTranslation)) return;
        _inputService.SetUserClipboardText(_latestTranslation);
        StatusText.Text = "Terjemahan disalin";
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
            _config.BarLeft = Left;
            _config.BarTop = Top;
            _configService.Save(_config);
        }
    }

    private void LangCombo_DropDownOpened(object? sender, EventArgs e) => _keyboardHook.IsPaused = true;

    private void LangCombo_DropDownClosed(object? sender, EventArgs e) => _keyboardHook.IsPaused = false;

    private void LangCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;

        if (SourceLangCombo.SelectedItem is LanguageOption src)
            _config.TypingSourceLang = src.Code;
        if (TargetLangCombo.SelectedItem is LanguageOption tgt)
            _config.TypingTargetLang = tgt.Code;

        _configService.Save(_config);

        if (!string.IsNullOrWhiteSpace(_buffer.Text))
            TriggerDebouncedTranslation();
    }

    private void SwapButton_Click(object sender, RoutedEventArgs e)
    {
        string currentSrc = (SourceLangCombo.SelectedItem as LanguageOption)?.Code ?? "id";
        string currentTgt = (TargetLangCombo.SelectedItem as LanguageOption)?.Code ?? "en";

        string newSrc = currentTgt;
        string newTgt = currentSrc == "auto" ? (currentTgt == "en" ? "id" : "en") : currentSrc;

        _isInitializing = true;
        SourceLangCombo.SelectedItem = LanguageCatalog.FindByCode(newSrc, allowAuto: true);
        TargetLangCombo.SelectedItem = LanguageCatalog.FindByCode(newTgt, allowAuto: false);
        _config.TypingSourceLang = newSrc;
        _config.TypingTargetLang = newTgt;
        _configService.Save(_config);
        _isInitializing = false;

        if (!string.IsNullOrWhiteSpace(_buffer.Text))
            TriggerDebouncedTranslation();
    }

    private void SyncModeButton_Click(object sender, RoutedEventArgs e)
    {
        _config.LiveSyncEnabled = !_config.LiveSyncEnabled;
        _configService.Save(_config);
        UpdateSyncModeUi();
        StatusText.Text = _config.LiveSyncEnabled ? "Live Sync aktif" : "Mode Enter";
    }

    private void TriggerDebouncedTranslation()
    {
        _debounceTimer.Stop();
        CancelPendingTranslation();

        if (string.IsNullOrWhiteSpace(_buffer.Text))
        {
            _latestTranslation = string.Empty;
            PreviewText.Text = "Hasil terjemahan akan muncul live di sini";
            PreviewText.Foreground = (Brush)FindResource("PreviewTextBrush");
            StatusText.Text = "Siap";

            if (_config.LiveSyncEnabled && !string.IsNullOrEmpty(_inputService.LastSyncedText))
            {
                _ = _inputService.SyncLiveTextAsync(string.Empty);
            }
            return;
        }

        StatusText.Text = "Mengetik...";
        _debounceTimer.Start();
    }

    private async void DebounceTimer_Tick(object? sender, EventArgs e)
    {
        _debounceTimer.Stop();
        await TranslateAndMaybeSyncAsync();
    }

    private async Task TranslateAndMaybeSyncAsync()
    {
        string snapshotSource = _buffer.Text.Trim();
        if (string.IsNullOrEmpty(snapshotSource))
            return;

        CancelPendingTranslation();
        _translateCts = new CancellationTokenSource();
        var token = _translateCts.Token;

        StatusText.Text = "Menerjemahkan...";
        try
        {
            var result = await _translationManager.TranslateAsync(
                snapshotSource,
                _config.TypingSourceLang,
                _config.TypingTargetLang,
                token);

            if (token.IsCancellationRequested || _isClosing || !string.Equals(snapshotSource, _buffer.Text.Trim(), StringComparison.Ordinal))
                return;

            if (!result.Success)
            {
                PreviewText.Text = result.ErrorMessage ?? "Gagal menerjemahkan.";
                PreviewText.Foreground = (Brush)FindResource("DangerBrush");
                StatusText.Text = "Error";
                return;
            }

            _latestTranslation = LiveSyncTracker.NormalizeLineEndings(result.TranslatedText);
            PreviewText.Text = $"→ {_latestTranslation}";
            PreviewText.Foreground = (Brush)FindResource("PreviewTextBrush");

            if (_config.LiveSyncEnabled)
            {
                bool synced = await _inputService.SyncLiveTextAsync(_latestTranslation);
                StatusText.Text = synced
                    ? (result.FromCache ? "Tersinkron (cache)" : "Tersinkron live")
                    : "Preview saja (cek Admin)";
            }
            else
            {
                StatusText.Text = result.FromCache ? "Siap (cache)" : "Tekan Enter";
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!_isClosing)
            {
                PreviewText.Text = $"Error: {ex.Message}";
                PreviewText.Foreground = (Brush)FindResource("DangerBrush");
                StatusText.Text = "Error";
            }
        }
    }

    private async void CommitButton_Click(object sender, RoutedEventArgs e) => await CommitAndHideAsync();

    private async void CloseButton_Click(object sender, RoutedEventArgs e) => await CancelAndHideAsync();

    private void RestartAdminButton_Click(object sender, RoutedEventArgs e) => RestartAsAdminRequested?.Invoke();

    private async Task CommitAndHideAsync()
    {
        if (_isClosing) return;
        _isClosing = true;

        _debounceTimer.Stop();
        CancelPendingTranslation();
        _keyboardHook.Stop();

        string sourceText = _buffer.Text.Trim();
        string finalTranslation = _latestTranslation;
        bool needsTranslate = string.IsNullOrEmpty(finalTranslation) || StatusText.Text is "Mengetik..." or "Menerjemahkan...";

        _buffer.Clear();
        _latestTranslation = string.Empty;

        if (string.IsNullOrEmpty(sourceText))
        {
            Hide();
            await _inputService.EndSessionAsync();
            return;
        }

        if (needsTranslate)
        {
            try
            {
                var res = await _translationManager.TranslateAsync(sourceText, _config.TypingSourceLang, _config.TypingTargetLang);
                if (res.Success && !string.IsNullOrEmpty(res.TranslatedText))
                    finalTranslation = LiveSyncTracker.NormalizeLineEndings(res.TranslatedText);
            }
            catch { }
        }

        Hide();
        if (!string.IsNullOrEmpty(finalTranslation))
        {
            await _inputService.CommitTextAsync(finalTranslation, _config.AutoSendOnEnter, _config.LiveSyncEnabled);
        }
        else
        {
            await _inputService.EndSessionAsync();
        }
    }

    private async Task CancelAndHideAsync()
    {
        if (_isClosing) return;
        _isClosing = true;

        _debounceTimer.Stop();
        CancelPendingTranslation();
        _keyboardHook.Stop();
        _buffer.Clear();
        _latestTranslation = string.Empty;
        Hide();
        await _inputService.RollbackAsync();
    }
}
