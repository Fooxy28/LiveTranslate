using System.Drawing;
using LiveTranslate.Core.Config;
using LiveTranslate.Core.Ocr;
using LiveTranslate.Core.Translation;
using LiveTranslate.Core.Translation.Providers;
using LiveTranslate.Core.Win32;

int passed = 0;
int failed = 0;

async Task RunTest(string name, Func<Task> test)
{
    try
    {
        await test();
        Console.WriteLine($"[PASS] {name}");
        passed++;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[FAIL] {name}: {ex.Message}");
        failed++;
    }
}

void Assert(bool condition, string message)
{
    if (!condition)
        throw new Exception(message);
}

await RunTest("LruCache evicts least-recently-used item", () =>
{
    var cache = new LruCache<string, int>(2);
    cache.Set("a", 1);
    cache.Set("b", 2);
    Assert(cache.TryGet("a", out int aVal) && aVal == 1, "Expected key 'a' == 1");
    cache.Set("c", 3);
    Assert(!cache.TryGet("b", out _), "Expected key 'b' to be evicted");
    Assert(cache.TryGet("a", out _), "Expected key 'a' to remain");
    Assert(cache.TryGet("c", out int cVal) && cVal == 3, "Expected key 'c' == 3");
    return Task.CompletedTask;
});

await RunTest("LiveSyncTracker minimizes backspaces with common prefix & rollback", () =>
{
    var tracker = new LiveSyncTracker();

    var d1 = tracker.ComputeDelta("Hello world");
    Assert(d1.NeedsUpdate && d1.BackspacesNeeded == 0 && d1.TextToPaste == "Hello world", "Initial delta mismatch");
    tracker.MarkSynced("Hello world");

    var d2 = tracker.ComputeDelta("Hello world!");
    Assert(d2.NeedsUpdate && d2.BackspacesNeeded == 0 && d2.TextToPaste == "!", "Append delta mismatch");
    tracker.MarkSynced("Hello world!");

    var d3 = tracker.ComputeDelta("Hello there");
    Assert(d3.NeedsUpdate && d3.BackspacesNeeded == 6 && d3.TextToPaste == "there", $"Prefix delta mismatch: bs={d3.BackspacesNeeded}, paste={d3.TextToPaste}");
    tracker.MarkSynced("Hello there");

    var dSame = tracker.ComputeDelta("Hello there");
    Assert(!dSame.NeedsUpdate, "Identical text should not trigger update");

    int rollback = tracker.ConsumeRollbackLength();
    Assert(rollback == "Hello there".Length && tracker.LastSyncedLength == 0, "Rollback mismatch");
    return Task.CompletedTask;
});

await RunTest("DPAPI secret encryption & ConfigService persistence", () =>
{
    string tempFile = Path.Combine(Path.GetTempPath(), $"lt_cfg_{Guid.NewGuid():N}.json");
    try
    {
        var svc = new ConfigService(tempFile);
        var cfg = new AppConfig { TypingSourceLang = "id", TypingTargetLang = "ja", Provider = TranslationProviderKind.Gemini };
        ConfigService.SetEncryptedApiKey(cfg, TranslationProviderKind.Gemini, "super-secret-key-123");
        svc.Save(cfg);

        string rawJson = File.ReadAllText(tempFile);
        Assert(!rawJson.Contains("super-secret-key-123"), "Plaintext API key must never appear in config.json");

        var loaded = svc.Load();
        Assert(loaded.TypingTargetLang == "ja", "Expected loaded TypingTargetLang == ja");
        Assert(ConfigService.GetDecryptedApiKey(loaded, TranslationProviderKind.Gemini) == "super-secret-key-123", "Decrypted key mismatch");
    }
    finally
    {
        if (File.Exists(tempFile)) File.Delete(tempFile);
    }
    return Task.CompletedTask;
});

await RunTest("HotkeyService parses modifier + key combinations", () =>
{
    Assert(HotkeyService.TryParseHotkey("Alt+T", out uint m1, out uint k1) && m1 == 0x0001 && k1 == 'T', "Alt+T parse failed");
    Assert(HotkeyService.TryParseHotkey("Ctrl+Shift+S", out uint m2, out uint k2) && m2 == (0x0002 | 0x0004) && k2 == 'S', "Ctrl+Shift+S parse failed");
    Assert(!HotkeyService.TryParseHotkey("", out _, out _), "Empty hotkey should fail");
    Assert(!HotkeyService.TryParseHotkey("Alt+InvalidKeyName", out _, out _), "Invalid key should fail");
    return Task.CompletedTask;
});

await RunTest("PixelDiffService detects identical vs changed frames", () =>
{
    using var bmp1 = new Bitmap(64, 64);
    using var bmp2 = new Bitmap(64, 64);
    using (var g = Graphics.FromImage(bmp1)) g.Clear(Color.Black);
    using (var g = Graphics.FromImage(bmp2)) g.Clear(Color.Black);

    Assert(!PixelDiffService.HasMeaningfulChange(bmp1, bmp2), "Identical bitmaps should have no change");

    using (var g = Graphics.FromImage(bmp2))
        g.FillRectangle(Brushes.White, 10, 10, 20, 20);

    Assert(PixelDiffService.HasMeaningfulChange(bmp1, bmp2), "Modified bitmap should register change");
    return Task.CompletedTask;
});

await RunTest("Provider JSON parsers parse GoogleFree (gtx/clients5/MyMemory), DeepL, Gemini, and GoogleCloud responses", () =>
{
    var gFree = GoogleFreeProvider.ParseResponse("""[[["Hello ","Halo ",null,null,1],["world","dunia",null,null,1]],null,"id"]""");
    Assert(gFree.Success && gFree.TranslatedText == "Hello world" && gFree.DetectedSourceLanguage == "id", "GoogleFree gtx parse failed");

    var c5Direct = GoogleFreeProvider.ParseClients5Response("""["Hello, how are you"]""");
    Assert(c5Direct.Success && c5Direct.TranslatedText == "Hello, how are you", "GoogleFree clients5 direct parse failed");

    var c5Auto = GoogleFreeProvider.ParseClients5Response("""[["Hello, how are you","id"]]""");
    Assert(c5Auto.Success && c5Auto.TranslatedText == "Hello, how are you" && c5Auto.DetectedSourceLanguage == "id", "GoogleFree clients5 auto parse failed");

    var c5Single = GoogleFreeProvider.ParseClients5SingleResponse("""{"sentences":[{"trans":"hello bro\n"},{"trans":"how are you?"}],"src":"id"}""");
    Assert(c5Single.Success && c5Single.TranslatedText == "hello bro\nhow are you?" && c5Single.DetectedSourceLanguage == "id", "GoogleFree clients5 single parse failed");

    var mm = GoogleFreeProvider.ParseMyMemoryResponse("""{"responseData":{"translatedText":"Hello, how are you?"},"quotaFinished":false,"responseStatus":200}""");
    Assert(mm.Success && mm.TranslatedText == "Hello, how are you?", "MyMemory parse failed");

    var deepL = DeepLProvider.ParseResponse("""{"translations":[{"detected_source_language":"ID","text":"Good morning"}]}""");
    Assert(deepL.Success && deepL.TranslatedText == "Good morning" && deepL.DetectedSourceLanguage == "id", "DeepL parse failed");

    var gemini = GeminiProvider.ParseResponse("""{"candidates":[{"content":{"parts":[{"text":"gg wp bro"}]}}]}""");
    Assert(gemini.Success && gemini.TranslatedText == "gg wp bro", "Gemini parse failed");

    var gCloud = GoogleCloudProvider.ParseResponse("""{"data":{"translations":[{"translatedText":"See you soon","detectedSourceLanguage":"id"}]}}""");
    Assert(gCloud.Success && gCloud.TranslatedText == "See you soon" && gCloud.DetectedSourceLanguage == "id", "GoogleCloud parse failed");
    return Task.CompletedTask;
});

await RunTest("TranslationManager caches repeated translations & short-circuits same language", async () =>
{
    var fake = new FakeProvider();
    using var mgr = new TranslationManager(fake);

    var r1 = await mgr.TranslateAsync("halo dunia", "id", "en");
    var r2 = await mgr.TranslateAsync("halo dunia", "id", "en");
    var rSame = await mgr.TranslateAsync("same", "en", "en");

    Assert(r1.Success && !r1.FromCache && r1.TranslatedText == "[en] halo dunia", "First call mismatch");
    Assert(r2.Success && r2.FromCache && r2.TranslatedText == "[en] halo dunia", "Second call should hit cache");
    Assert(fake.CallCount == 1, $"Expected provider called once, actual {fake.CallCount}");
    Assert(rSame.Success && rSame.TranslatedText == "same", "Same-language short-circuit mismatch");
});

await RunTest("WindowsOcrService initializes locally, lists languages, and recognizes text from a rendered Bitmap", async () =>
{
    using var ocr = new WindowsOcrService();
    var langs = await ocr.GetAvailableLanguagesAsync();
    Assert(langs.Count > 0, "Expected at least one Windows OCR language installed on this machine");

    using var bmp = new Bitmap(360, 90);
    using (var g = Graphics.FromImage(bmp))
    {
        g.Clear(Color.White);
        using var font = new Font("Arial", 24, FontStyle.Bold);
        g.DrawString("Hello Coastlines 123", font, Brushes.Black, 12, 20);
    }

    var res = await ocr.RecognizeAsync(bmp, "en-US");
    Assert(res.Success, $"OCR failed: {res.ErrorMessage}");
    Assert(res.Text.Contains("Hello", StringComparison.OrdinalIgnoreCase) && res.Text.Contains("123"),
        $"Unexpected OCR text: '{res.Text}'");
});

await RunTest("SourceTextBuffer handles Ctrl+A selection without deleting, Shift+Enter newlines, and caret editing", () =>
{
    var buf = new SourceTextBuffer();
    buf.InsertText("halo bro");
    Assert(buf.Text == "halo bro" && buf.CaretIndex == 8 && !buf.IsAllSelected, "Initial insert failed");

    bool mutated = buf.SelectAll();
    Assert(!mutated && buf.IsAllSelected && buf.Text == "halo bro", "Ctrl+A must select without deleting text");

    buf.InsertText("baris 1");
    Assert(!buf.IsAllSelected && buf.Text == "baris 1", "Replace selected text failed");

    buf.InsertNewLine();
    buf.InsertText("baris 2");
    Assert(buf.Text == "baris 1\nbaris 2", "Shift+Enter newline failed");

    buf.MoveLeft();
    buf.InsertText("X");
    Assert(buf.Text == "baris 1\nbaris X2", $"Caret mid-insert failed: {buf.Text}");

    buf.SelectAll();
    Assert(buf.Delete(false) && buf.Text == "", "Ctrl+A + Delete failed");
    return Task.CompletedTask;
});

await RunTest("IndonesianSlangNormalizer maps target-aware gaming slang for SEA, JP, KR, CN, and EN", () =>
{
    Assert(IndonesianSlangNormalizer.Normalize("lu gblk beban hoki", "tl") == "kamu bobo pabuhat swerte lang", "TL failed");
    Assert(IndonesianSlangNormalizer.Normalize("lu baper mampus", "ms") == "kamu koyak padan muka", "MS failed");
    Assert(IndonesianSlangNormalizer.Normalize("cupu beban", "th") == "กาก ตัวถ่วง", "TH failed");
    Assert(IndonesianSlangNormalizer.Normalize("cupu bocil", "vi") == "gà trẻ trâu", "VI failed");
    Assert(IndonesianSlangNormalizer.Normalize("cupu ampas mampus", "ja") == "雑魚 ゴミ ざまあ", "JA failed");
    Assert(IndonesianSlangNormalizer.Normalize("cupu hoki", "ko") == "허접 운빨", "KO failed");
    Assert(IndonesianSlangNormalizer.Normalize("cupu beban baper", "zh-CN") == "菜鸟 坑货 破防", "ZH-CN failed");
    Assert(IndonesianSlangNormalizer.Normalize("cupu beban bocil", "zh-TW") == "菜雞 雷包 屁孩", "ZH-TW failed");
    Assert(IndonesianSlangNormalizer.Normalize("gw bct lu cupu\ngaskeun bro wkwkwk", "en") == "aku all talk kamu trash\nlet's go bro haha", "EN failed");

    var shielded = IndonesianSlangNormalizer.PrepareWithShield("eh goblok lu tolol", "tl");
    Assert(shielded.TextForMt == "eh [0] kamu [1]" && shielded.Replacements.Count == 2, "Shield prepare failed");
    Assert(IndonesianSlangNormalizer.RestoreShield("eh [ 0 ] ikaw 【1】", shielded.Replacements) == "eh bobo ikaw tanga", "Shield restore failed");
    return Task.CompletedTask;
});

await RunTest("LiveSyncTracker counts Unicode text elements for emojis without splitting surrogate pairs", () =>
{
    var tracker = new LiveSyncTracker();
    tracker.MarkSynced("hi 😀");

    // 😀 (U+1F600) and 😂 (U+1F602) share the same high surrogate U+D83D; must replace 1 text element, not 1 char
    var delta = tracker.ComputeDelta("hi 😂");
    Assert(delta.NeedsUpdate && delta.BackspacesNeeded == 1 && delta.TextToPaste == "😂",
        $"Emoji delta mismatch: bs={delta.BackspacesNeeded}, paste='{delta.TextToPaste}'");
    tracker.MarkSynced("hi 😂");

    int rollback = tracker.ConsumeRollbackLength();
    Assert(rollback == 4, $"Expected 4 text elements for 'hi 😂', got {rollback}");
    return Task.CompletedTask;
});

await RunTest("TranslationManager does not apply Indonesian slang normalizer when sourceLang is auto", async () =>
{
    var fake = new FakeProvider();
    using var mgr = new TranslationManager(fake, new AppConfig { NormalizeIndonesianSlang = true });

    var autoRes = await mgr.TranslateAsync("dr tar g", "auto", "id");
    Assert(autoRes.Success && autoRes.TranslatedText == "[id] dr tar g",
        $"Auto mode should not rewrite English/short words, got: '{autoRes.TranslatedText}'");

    var idRes = await mgr.TranslateAsync("dr tar g", "id", "en");
    Assert(idRes.Success && idRes.TranslatedText == "[en] dari nanti tidak",
        $"Indonesian mode should still normalize slang, got: '{idRes.TranslatedText}'");
});

await RunTest("OcrTextFormatter normalizes and formats readable OCR lines", () =>
{
    string raw = "  Line one \r\n\r\n   Line two  \n  ";
    Assert(OcrTextFormatter.NormalizeOcrText(raw) == $"Line one{Environment.NewLine}Line two", "NormalizeOcrText mismatch");
    Assert(OcrTextFormatter.FormatReadableText(raw) == $"Line one{Environment.NewLine}{Environment.NewLine}Line two", "FormatReadableText mismatch");
    Assert(OcrTextFormatter.NormalizeOcrText("   ") == string.Empty, "Whitespace should normalize to empty");
    return Task.CompletedTask;
});

await RunTest("LanguageCatalog.ResolveOcrLanguageTag matches installed OCR packs when auto", () =>
{
    string[] installed = ["en-US", "ja", "zh-Hans-CN"];

    Assert(LanguageCatalog.ResolveOcrLanguageTag("en", "auto", installed) == "en-US", "Should match en-US prefix");
    Assert(LanguageCatalog.ResolveOcrLanguageTag("ja", "auto", installed) == "ja", "Should match exact ja");
    Assert(LanguageCatalog.ResolveOcrLanguageTag("zh-CN", "", installed) == "zh-Hans-CN", "Should match zh-Hans-CN prefix");
    Assert(LanguageCatalog.ResolveOcrLanguageTag("ko", "auto", installed) == "auto", "Missing pack should fall back to auto");
    Assert(LanguageCatalog.ResolveOcrLanguageTag("en", "ja", installed) == "ja", "Explicit OCR tag must be respected");
    Assert(LanguageCatalog.ResolveOcrLanguageTag("en", "auto", null) == "auto", "Null availableTags should fall back to auto");
    return Task.CompletedTask;
});

Console.WriteLine();
Console.WriteLine($"Test summary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

sealed class FakeProvider : ITranslationProvider
{
    public int CallCount { get; private set; }
    public string Name => "Fake";

    public Task<TranslationResult> TranslateAsync(string text, string sourceLang, string targetLang, CancellationToken cancellationToken = default)
    {
        CallCount++;
        return Task.FromResult(new TranslationResult(true, $"[{targetLang}] {text}"));
    }
}
