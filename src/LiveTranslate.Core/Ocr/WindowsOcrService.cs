using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;
using System.Text.Json;

namespace LiveTranslate.Core.Ocr;

public sealed record OcrLanguageInfo(string LanguageTag, string DisplayName)
{
    public override string ToString() => $"{DisplayName} ({LanguageTag})";
}

public sealed record OcrResult(bool Success, string Text, string? ErrorMessage = null, bool LanguagePackMissing = false);

/// <summary>
/// Local Windows OCR via a persistent hidden PowerShell WinRT worker.
/// Payloads are Base64 UTF-8 encoded so control and CJK characters cannot break JSON line framing.
/// </summary>
public sealed class WindowsOcrService : IDisposable
{
    private const string WorkerScript = """
        $ErrorActionPreference = 'Stop'
        [Console]::InputEncoding = [System.Text.Encoding]::UTF8
        [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
        Add-Type -AssemblyName System.Runtime.WindowsRuntime
        [void][Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime]
        [void][Windows.Graphics.Imaging.BitmapDecoder, Windows.Foundation, ContentType=WindowsRuntime]
        [void][Windows.Graphics.Imaging.SoftwareBitmap, Windows.Foundation, ContentType=WindowsRuntime]
        [void][Windows.Graphics.Imaging.BitmapPixelFormat, Windows.Foundation, ContentType=WindowsRuntime]
        [void][Windows.Graphics.Imaging.BitmapAlphaMode, Windows.Foundation, ContentType=WindowsRuntime]
        [void][Windows.Storage.StorageFile, Windows.Foundation, ContentType=WindowsRuntime]
        [void][Windows.Storage.Streams.IRandomAccessStream, Windows.Foundation, ContentType=WindowsRuntime]
        [void][Windows.Globalization.Language, Windows.Foundation, ContentType=WindowsRuntime]

        $asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
            $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
        })[0]

        function Await-WinRt($op, $resultType) {
            $task = $asTaskGeneric.MakeGenericMethod($resultType).Invoke($null, @($op))
            try {
                return $task.GetAwaiter().GetResult()
            } catch {
                if ($_.Exception.InnerException) { throw $_.Exception.InnerException }
                throw
            }
        }

        function To-B64([string]$s) {
            if ([string]::IsNullOrEmpty($s)) { return '' }
            return [Convert]::ToBase64String([System.Text.Encoding]::UTF8.GetBytes($s))
        }

        $engines = @{}

        while ($true) {
            $line = [Console]::In.ReadLine()
            if ($null -eq $line) { break }
            if ([string]::IsNullOrWhiteSpace($line)) { continue }

            try {
                $req = $line | ConvertFrom-Json
                if ($req.cmd -eq 'langs') {
                    $langs = @([Windows.Media.Ocr.OcrEngine]::AvailableRecognizerLanguages | ForEach-Object {
                        @{ tag = $_.LanguageTag; nameB64 = (To-B64 $_.DisplayName) }
                    })
                    @{ ok = $true; langs = $langs } | ConvertTo-Json -Compress -Depth 4 | Write-Output
                    continue
                }

                if ($req.cmd -eq 'ocr') {
                    $langTag = [string]$req.lang
                    $engine = $null
                    if (-not [string]::IsNullOrWhiteSpace($langTag) -and $langTag -ne 'auto') {
                        if ($engines.ContainsKey($langTag)) {
                            $engine = $engines[$langTag]
                        } else {
                            $wLang = [Windows.Globalization.Language]::new($langTag)
                            if ([Windows.Media.Ocr.OcrEngine]::IsLanguageSupported($wLang)) {
                                $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage($wLang)
                                if ($null -ne $engine) { $engines[$langTag] = $engine }
                            } else {
                                @{ ok = $false; missingLang = $true; errorB64 = (To-B64 "Language pack OCR '$langTag' belum terpasang di Windows.") } | ConvertTo-Json -Compress | Write-Output
                                continue
                            }
                        }
                    }

                    if ($null -eq $engine) {
                        if ($engines.ContainsKey('__profile__')) {
                            $engine = $engines['__profile__']
                        } else {
                            $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
                            if ($null -ne $engine) { $engines['__profile__'] = $engine }
                        }
                    }

                    if ($null -eq $engine) {
                        @{ ok = $false; missingLang = $true; errorB64 = (To-B64 'Tidak ada language pack OCR yang terpasang di Windows.') } | ConvertTo-Json -Compress | Write-Output
                        continue
                    }

                    $fullPath = [System.IO.Path]::GetFullPath([string]$req.path)
                    $file = Await-WinRt ([Windows.Storage.StorageFile]::GetFileFromPathAsync($fullPath)) ([Windows.Storage.StorageFile])
                    $stream = Await-WinRt ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
                    try {
                        $decoder = Await-WinRt ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
                        $softwareBitmap = Await-WinRt ($decoder.GetSoftwareBitmapAsync([Windows.Graphics.Imaging.BitmapPixelFormat]::Bgra8, [Windows.Graphics.Imaging.BitmapAlphaMode]::Premultiplied)) ([Windows.Graphics.Imaging.SoftwareBitmap])
                        try {
                            $ocrRes = Await-WinRt ($engine.RecognizeAsync($softwareBitmap)) ([Windows.Media.Ocr.OcrResult])
                            $lines = @($ocrRes.Lines | ForEach-Object { $_.Text })
                            $joined = ($lines -join "`n").Trim()
                            @{ ok = $true; textB64 = (To-B64 $joined) } | ConvertTo-Json -Compress | Write-Output
                        } finally {
                            $softwareBitmap.Dispose()
                        }
                    } finally {
                        $stream.Dispose()
                    }
                }
            } catch {
                $msg = if ($_.Exception.InnerException) { $_.Exception.InnerException.Message } else { $_.Exception.Message }
                @{ ok = $false; errorB64 = (To-B64 $msg) } | ConvertTo-Json -Compress | Write-Output
            }
        }
        """;

    private readonly SemaphoreSlim _workerLock = new(1, 1);
    private Process? _worker;
    private bool _disposed;

    public async Task<IReadOnlyList<OcrLanguageInfo>> GetAvailableLanguagesAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
            return [];

        await _workerLock.WaitAsync(cancellationToken);
        try
        {
            if (_disposed)
                return [];

            EnsureWorkerStarted();
            string? responseLine = await SendRequestAsync(JsonSerializer.Serialize(new { cmd = "langs" }), cancellationToken);
            if (string.IsNullOrWhiteSpace(responseLine))
                return [];

            using var doc = JsonDocument.Parse(responseLine);
            if (!doc.RootElement.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
                return [];

            var list = new List<OcrLanguageInfo>();
            if (doc.RootElement.TryGetProperty("langs", out var langs))
            {
                if (langs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in langs.EnumerateArray())
                        AddLang(item, list);
                }
                else if (langs.ValueKind == JsonValueKind.Object)
                {
                    AddLang(langs, list);
                }
            }

            return list;
        }
        catch
        {
            RestartWorkerLocked();
            return [];
        }
        finally
        {
            ReleaseLockSafe();
        }
    }

    public async Task<OcrResult> RecognizeAsync(Bitmap bitmap, string? languageTag = null, CancellationToken cancellationToken = default)
    {
        string tempFile = Path.Combine(Path.GetFullPath(Path.GetTempPath()), $"lt_ocr_{Guid.NewGuid():N}.png");
        Bitmap? prepared = null;
        try
        {
            // Scale into Windows.Media.Ocr safe bounds (upscale <48px, cap at 2500px).
            prepared = PrepareBitmapForOcr(bitmap);
            (prepared ?? bitmap).Save(tempFile, ImageFormat.Png);
            return await RecognizeFileAsync(tempFile, languageTag, cancellationToken);
        }
        finally
        {
            prepared?.Dispose();
            try { if (File.Exists(tempFile)) File.Delete(tempFile); }
            catch { }
        }
    }

    public async Task<OcrResult> RecognizeFileAsync(string imagePath, string? languageTag = null, CancellationToken cancellationToken = default)
    {
        if (_disposed)
            return new OcrResult(false, string.Empty, "OCR service telah dihentikan.");

        await _workerLock.WaitAsync(cancellationToken);
        try
        {
            if (_disposed)
                return new OcrResult(false, string.Empty, "OCR service telah dihentikan.");

            EnsureWorkerStarted();
            string req = JsonSerializer.Serialize(new { cmd = "ocr", path = Path.GetFullPath(imagePath), lang = languageTag ?? string.Empty });
            string? responseLine = await SendRequestAsync(req, cancellationToken);
            if (string.IsNullOrWhiteSpace(responseLine))
                return new OcrResult(false, string.Empty, "Worker OCR tidak merespons.");

            using var doc = JsonDocument.Parse(responseLine);
            var root = doc.RootElement;
            bool ok = root.TryGetProperty("ok", out var okProp) && okProp.GetBoolean();
            if (ok)
            {
                string text = root.TryGetProperty("textB64", out var b64Prop)
                    ? DecodeBase64Utf8(b64Prop.GetString())
                    : string.Empty;
                return new OcrResult(true, StripControlChars(text));
            }

            bool missingLang = root.TryGetProperty("missingLang", out var ml) && ml.GetBoolean();
            string err = root.TryGetProperty("errorB64", out var errProp)
                ? DecodeBase64Utf8(errProp.GetString())
                : "OCR gagal.";
            return new OcrResult(false, string.Empty, string.IsNullOrWhiteSpace(err) ? "OCR gagal." : err, missingLang);
        }
        catch (OperationCanceledException)
        {
            RestartWorkerLocked();
            throw;
        }
        catch (Exception ex)
        {
            RestartWorkerLocked();
            return new OcrResult(false, string.Empty, $"OCR error: {ex.Message}");
        }
        finally
        {
            ReleaseLockSafe();
        }
    }

    public static void OpenWindowsLanguageSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "ms-settings:regionlanguage",
                UseShellExecute = true
            });
        }
        catch { }
    }

    private static Bitmap? PrepareBitmapForOcr(Bitmap source)
    {
        const int maxDim = 2500;
        double scale = 1.0;

        if (source.Width > maxDim || source.Height > maxDim)
            scale = Math.Min((double)maxDim / source.Width, (double)maxDim / source.Height);
        else if (source.Height < 48 || source.Width < 48)
            scale = 2.0;

        if (Math.Abs(scale - 1.0) < 0.01)
            return null;

        int newW = Math.Max(1, (int)Math.Round(source.Width * scale));
        int newH = Math.Max(1, (int)Math.Round(source.Height * scale));
        var resized = new Bitmap(newW, newH, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(resized);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(source, 0, 0, newW, newH);
        return resized;
    }

    private static string DecodeBase64Utf8(string? b64)
    {
        if (string.IsNullOrEmpty(b64))
            return string.Empty;
        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(b64));
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string StripControlChars(string text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (c == '\n' || c == '\r' || c == '\t' || !char.IsControl(c))
                sb.Append(c);
        }
        return sb.ToString();
    }

    private void EnsureWorkerStarted()
    {
        if (_worker is { HasExited: false })
            return;

        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(WorkerScript));
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = false,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8
        };

        _worker = Process.Start(psi) ?? throw new InvalidOperationException("Gagal memulai Windows OCR worker.");
    }

    private async Task<string?> SendRequestAsync(string jsonLine, CancellationToken cancellationToken)
    {
        if (_worker is null || _worker.HasExited)
            EnsureWorkerStarted();

        await _worker!.StandardInput.WriteLineAsync(jsonLine.AsMemory(), cancellationToken);
        await _worker.StandardInput.FlushAsync(cancellationToken);
        return await _worker.StandardOutput.ReadLineAsync(cancellationToken);
    }

    private void RestartWorkerLocked()
    {
        try
        {
            if (_worker is { HasExited: false })
                _worker.Kill(entireProcessTree: true);
        }
        catch { }
        _worker?.Dispose();
        _worker = null;
    }

    private static void AddLang(JsonElement item, List<OcrLanguageInfo> list)
    {
        string tag = item.TryGetProperty("tag", out var t) ? t.GetString() ?? string.Empty : string.Empty;
        string name = item.TryGetProperty("nameB64", out var n) ? DecodeBase64Utf8(n.GetString()) : tag;
        if (!string.IsNullOrWhiteSpace(tag))
            list.Add(new OcrLanguageInfo(tag, string.IsNullOrWhiteSpace(name) ? tag : name));
    }

    private void ReleaseLockSafe()
    {
        try { _workerLock.Release(); }
        catch (ObjectDisposedException) { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RestartWorkerLocked();
        if (_workerLock.Wait(500))
        {
            RestartWorkerLocked();
            _workerLock.Dispose();
        }
    }
}
