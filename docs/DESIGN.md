# Live Translate — Dokumen Desain Sistem

> **Status:** Disetujui (Validated Design)  
> **Target Platform:** Windows 10 / Windows 11  
> **Stack:** C# / .NET WPF Native (Single Desktop Application)

---

## 1. Ringkasan Pemahaman (Understanding Summary)

- **Apa yang dibangun:** Aplikasi desktop Windows ringan (berjalan di background / System Tray) untuk translasi dua arah secara real-time:
  1. **Gboard-Style Floating Translate Bar (`Alt+T`):** Bar melayang berisi pemilih bahasa (`Sumber ⇄ Target`) dan kolom ketik; saat user mengetik, hasil translasi disinkronkan secara *real-time* langsung ke kotak input aplikasi tujuan (Discord, browser, chat game), dengan tombol cadangan *Paste saat Enter*.
  2. **Snip Translate (`Alt+S`):** Seleksi area layar apa pun (teks, gambar, meme, dialog game) → OCR lokal → kartu overlay terjemahan instan.
  3. **Auto-Watch Area (`Alt+W`):** Pilih area chat masuk (mis. panel chat Discord / chat box game) sekali agar setiap pesan baru terdeteksi dan diterjemahkan otomatis pada overlay transparan *click-through*.
- **Tujuan:** Menghilangkan friksi bolak-balik *Alt-Tab* dan copy-paste saat berkomunikasi lintas bahasa di laptop.
- **Target Pengguna:** Pengguna desktop Windows (pemakaian personal untuk chatting, browsing, kerja, dan gaming).
- **Mesin Translasi:** Modular — langsung jalan gratis tanpa API key sebagai default, ditambah dukungan API key opsional (DeepL, Gemini, Google Cloud) untuk kualitas bahasa gaul/chat yang lebih natural.
- **Explicit Non-Goals (Bukan Cakupan v1):**
  - Translasi suara/mikrofon (*voice / speech-to-text*).
  - Dukungan macOS, Linux, atau mobile.
  - DirectX/Vulkan DLL injection untuk *True Exclusive Fullscreen* (dihindari demi keamanan anti-cheat).

---

## 2. Kebutuhan Non-Fungsional & Asumsi

### Non-Functional Requirements (NFR)
- **Performa:**
  - Ketikan di Translate Bar terasa responsif (debounce ~350–400 ms + translasi cepat).
  - OCR Snip selesai dalam < 1,5 detik.
  - Auto-Watch hemat CPU/RAM dan tidak menurunkan FPS game (pixel diffing melewati OCR/API saat layar tidak berubah).
  - Konsumsi RAM idle rendah (~40–60 MB, 1 proses native tanpa Chromium/WebView2).
- **Privasi & Keamanan:**
  - OCR berjalan **100% lokal** di laptop menggunakan `Windows.Media.Ocr` (screenshot tidak diunggah ke server mana pun).
  - Tidak ada backend perantara milik sendiri; teks hanya dikirim ke provider translasi pilihan user.
  - API key opsional disimpan lokal secara terenkripsi menggunakan Windows DPAPI.
- **Reliabilitas & Kemudahan Operasional:**
  - Satu aplikasi tunggal (tidak memisahkan frontend dan backend), sekali klik langsung jalan dan dapat di-publish menjadi `.exe` mandiri.
  - Penanganan error yang tenang dan jelas saat koneksi putus atau provider gratis terkena *rate-limit*.
  - Clipboard user selalu dipulihkan setelah sinkronisasi teks.

### Asumsi & Batasan Teknis
- Target OS adalah **Windows 10 / Windows 11** dengan `.NET SDK` tersedia untuk pengembangan.
- Karena Windows tidak menyediakan API *in-place composing* seperti IME Android (Gboard) untuk aplikasi desktop biasa, *real-time sync* dilakukan lewat pelacakan `lastSyncedLength` + `SendInput`/`Ctrl+V`, dengan toggle cadangan *Paste saat Enter* untuk aplikasi/game tertentu.
- Dukungan overlay di atas game berlaku penuh untuk **Borderless Windowed / Windowed Fullscreen (Flip-Model)** tanpa DLL injection. Untuk game *elevated* (berjalan sebagai Admin), tersedia opsi **"Restart as Administrator"** guna melewati isolasi UIPI Windows.

---

## 3. Decision Log

| Topik | Keputusan | Alternatif Dipertimbangkan | Alasan Pemilihan |
| :--- | :--- | :--- | :--- |
| **Tech Stack** | C# / .NET WPF Native (1 project tunggal) | Tauri v2 (Rust + React), Python (PySide6) | Paling ringan (tanpa proses WebView2/Chromium), paling sederhana dioperasikan (tidak pisah frontend/backend, sekali klik jalan), akses native penuh ke Win32 & WinRT, risiko false-positive antivirus rendah, dan `.NET SDK` sudah terpasang. |
| **Game Overlay** | Native `WS_EX_TOPMOST` + `WS_EX_NOACTIVATE` + `WS_EX_TRANSPARENT` | DirectX/Vulkan DLL Hook | 100% aman dari anti-cheat (Vanguard, EAC, BattlEye) untuk mode *Borderless Windowed / Flip-Model Fullscreen*. |
| **Elevation (Admin)** | Opsional via tombol *"Restart as Administrator"* | Wajib Admin selalu / Tanpa Admin | Tidak memaksa UAC saat hanya dipakai di Discord/browser, tetapi memungkinkan shortcut & `SendInput` bekerja di atas game yang berjalan sebagai Admin (UIPI). |
| **Mekanisme Live Sync** | Pelacakan `lastSyncedLength` + `Ctrl+V` (dengan backup/restore clipboard) + toggle *Paste saat Enter* | Hanya *Paste saat Enter*, atau *SendInput* per karakter | Mendekati pengalaman real-time Gboard, aman untuk Unicode/emoji, tidak menghapus teks sebelumnya di chat box, dan tetap punya fallback aman untuk chat box game yang sensitif fokus. |
| **OCR Engine** | `Windows.Media.Ocr` (WinRT bawaan Windows) | Tesseract, PaddleOCR, Cloud Vision | 100% lokal (privasi aman), cepat (<150 ms), gratis, tanpa membengkakkan ukuran aplikasi ratusan MB. |
| **Efisiensi Auto-Watch** | Pipeline *Capture → Pixel Diff → Local OCR → Text Diff/Cache → Translate* | Polling OCR & API setiap detik secara mentah | Menjaga beban CPU nyaris 0% saat tidak ada pesan baru dan menghemat kuota/rate-limit API. |
| **Translation Providers** | Default gratis (Google `gtx`) + antarmuka `ITranslationProvider` (DeepL, Gemini, Google Cloud) | Wajib API key berbayar / Model offline lokal | Langsung bisa dipakai tanpa setup awal, tapi fleksibel jika user butuh kualitas slang/gaming lebih natural (Gemini) atau stabilitas tinggi (DeepL/Google Cloud). |

---

## 4. Desain Final

### 4.1 Arsitektur & Struktur Komponen

Aplikasi berjalan sebagai **1 proses native Windows** di System Tray:

```text
LiveTranslate/
├── src/
│   ├── LiveTranslate.App/              # WPF Application (UI + System Tray + Entry Point)
│   │   ├── Windows/
│   │   │   ├── TranslateBarWindow      # Gboard-style floating bar (Alt+T)
│   │   │   ├── SnipOverlayWindow       # Fullscreen region selector + result card (Alt+S)
│   │   │   ├── WatchOverlayWindow      # Click-through live overlay (Alt+W)
│   │   │   └── SettingsWindow          # Bahasa, shortcut, provider, elevation
│   │   └── Tray/
│   │       └── TrayIconManager         # System tray menu & status indikator
│   └── LiveTranslate.Core/             # Class Library (Logic, Win32, OCR, Translation)
│       ├── Win32/
│       │   ├── WindowInputService      # HWND tracking, SendInput, clipboard save/restore
│       │   ├── HotkeyService           # Global RegisterHotKey manager
│       │   ├── OverlayWindowHelper     # WS_EX_TOPMOST / NOACTIVATE / TRANSPARENT
│       │   └── ElevationHelper         # Cek status Admin, UIPI detection, Restart as Admin
│       ├── Ocr/
│       │   ├── ScreenCaptureService    # Multi-monitor & DPI-aware region capture
│       │   ├── PixelDiffService        # Fast frame comparison untuk Auto-Watch
│       │   └── WindowsOcrService       # Wrapper Windows.Media.Ocr + cek language pack
│       ├── Translation/
│       │   ├── ITranslationProvider    # Kontrak modular provider
│       │   ├── TranslationManager      # Debounce, cancellation, LRU cache
│       │   └── Providers/              # GoogleFree, DeepL, Gemini, GoogleCloud
│       └── Config/
│           ├── AppConfig               # Model pengaturan
│           └── ConfigService           # JSON storage + enkripsi API key via DPAPI
└── tests/
    └── LiveTranslate.Core.Tests/       # xUnit tests (cache, diff, sync logic, providers)
```

### 4.2 Alur Data Inti

#### A. Gboard-Style Floating Bar (`Alt+T`)
1. Hotkey `Alt+T` ditekan → `WindowInputService` mencatat `targetHwnd = GetForegroundWindow()`, mereset `lastSyncedLength = 0`, lalu memunculkan `TranslateBarWindow`.
2. User mengetik dalam bahasa sumber → debounce 350–400 ms (membatalkan request lama via `CancellationToken`) → `TranslationManager` mengembalikan teks terjemahan.
3. **Mode `Live Sync` (default):**
   - Simpan teks clipboard user sementara → tulis hasil translasi ke clipboard.
   - Aktifkan `targetHwnd` sesaat → kirim `Backspace` sebanyak `lastSyncedLength` → kirim `Ctrl+V` → kembalikan fokus ke `TranslateBarWindow` → pulihkan clipboard.
   - Perbarui `lastSyncedLength = translatedText.Length`.
4. **Mode `Paste saat Enter` (toggle 1-klik di bar):** Preview live tampil di bar tanpa menyentuh fokus `targetHwnd`; teks baru ditempel saat `Enter`.
5. **`Enter`:** Pastikan translasi terbaru tersinkron → kembalikan fokus ke `targetHwnd` → opsional kirim `Enter` (auto-send) → bersihkan bar.
6. **`Esc`:** Rollback (`Backspace` sebanyak `lastSyncedLength` bila dalam mode Live Sync) → sembunyikan bar → kembalikan fokus ke `targetHwnd`.

#### B. Snip Translate (`Alt+S`)
1. `Alt+S` → `ScreenCaptureService` mengambil snapshot seluruh virtual screen (DPI-aware).
2. `SnipOverlayWindow` tampil dengan dimming ringan; user drag-select area target.
3. Crop bitmap → `WindowsOcrService` ekstrak teks lokal → `TranslationManager` terjemahkan.
4. Kartu hasil muncul di dekat area snip dengan tombol **Copy**, **Pin** (ubah menjadi floating card), atau tutup (`Esc`/klik luar).

#### C. Auto-Watch Area (`Alt+W`)
1. `Alt+W` → user memilih area chat di layar sekali (mis. panel Discord / chat box game).
2. Timer latar belakang berjalan setiap ~1,2 detik (konfigurabel):
   - Capture area → `PixelDiffService` cek perubahan piksel. Jika sama → *skip*.
   - Jika berubah → `WindowsOcrService` → normalisasi & bandingkan teks dengan state terakhir. Jika sama → *skip*.
   - Jika ada teks baru → terjemahkan (lewat cache LRU) → perbarui tampilan `WatchOverlayWindow`.
3. `WatchOverlayWindow` selalu berjalan dengan `WS_EX_TOPMOST | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT` (*click-through*). Mode pindah/resize overlay dapat di-toggle dari System Tray atau shortcut.

### 4.3 Error Handling & Edge Cases
- **Koneksi Putus / Rate-Limit:** Status error singkat tampil di footer bar/overlay (non-blocking) tanpa crash atau popup mengganggu.
- **UIPI Blocked (Game Elevated):** Bila `SendInput` gagal terhadap `targetHwnd` yang memiliki privilege lebih tinggi, tampilkan banner ringan dengan aksi 1-klik **"Restart as Administrator"**.
- **OCR Language Pack Missing:** Deteksi bahasa yang belum terpasang di `Windows.Media.Ocr` dan sediakan tombol buka *Windows Language Settings*.
- **Multi-Monitor & DPI Scaling:** Semua koordinat snip dan watch dikonversi menggunakan skala DPI per-monitor agar posisi crop & overlay selalu presisi.

### 4.4 Strategi Pengujian
- **Unit Tests (xUnit):**
  - `TranslationManager` (debounce, cancellation token, LRU cache hit/miss).
  - `PixelDiffService` (frame identik vs berubah).
  - Kalkulasi `lastSyncedLength` & rollback state.
  - Parser JSON untuk tiap `ITranslationProvider` dengan mocked HTTP responses.
- **Manual Integration Tests:**
  - Uji live sync & rollback di Notepad, Discord, dan browser.
  - Uji Snip Translate pada teks UI dan gambar/meme.
  - Uji Auto-Watch *click-through* di atas Discord & game *Borderless Windowed*.
  - Uji toggle *Restart as Administrator* pada aplikasi/game *elevated*.
