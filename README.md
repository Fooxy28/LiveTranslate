# Live Translate (Windows Desktop)

Aplikasi desktop Windows native (**C# / .NET 11 WPF**, berjalan ringan di System Tray) untuk translasi dua arah real-time saat chatting di Discord, browser, maupun game (*Borderless Windowed / Windowed Fullscreen*).

## Fitur Utama

1. **Floating Translate Bar (`Alt+T`)**
   - Dropdown bahasa `Sumber <-> Target` dengan tukar cepat (`Ctrl+Shift+S`).
   - **Live Sync (`Live`):** Mengetik langsung menyinkronkan terjemahan ke kotak chat aktif tanpa mengambil fokus jendela dan tanpa merusak clipboard pengguna.
   - **Mode Enter (`Enter`):** Preview live di bar, lalu tempel teks saat menekan `Enter`.
   - Mendukung `Shift+Enter` (baris baru), `Ctrl+A`, `Ctrl+C`, `Ctrl+V`, `Ctrl+X`, klik preview untuk menyalin terjemahan, `Enter` untuk commit (opsional auto-send), dan `Esc` untuk batal + rollback.
2. **Snip Translate (`Alt+S`)**
   - Membekukan tampilan layar sebelum drag-select sehingga subtitle game atau tooltip tidak hilang saat diseleksi (multi-monitor & Per-Monitor V2 DPI-aware).
   - OCR 100% lokal via `Windows.Media.Ocr` (otomatis memilih language pack Windows sesuai bahasa sumber).
   - Kartu hasil mendukung klik header bahasa untuk tukar & terjemahkan ulang langsung, tombol **Salin**, **Pin**, **Asli**, dan ukuran huruf `A-`/`A+` yang tersimpan otomatis.
3. **Auto-Watch Area Chat (`Alt+W` / `Alt+E`)**
   - Memantau area chat masuk dengan *pixel diffing*, *text diffing*, dan *LRU cache* di background thread agar ringan saat bermain game.
   - Overlay bersifat **Always-On-Top**, **No-Activate**, **Click-Through**, dan dikecualikan dari tangkapan layar (`WDA_EXCLUDEFROMCAPTURE`).
   - Tekan **`Alt+E`** untuk masuk Mode Edit: geser/resize overlay, tukar bahasa langsung dari header, ubah ukuran huruf `A-`/`A+`, salin teks, atau hentikan pantauan.
4. **Mesin Translasi Modular**
   - Default gratis tanpa API key (**Google Translate Gratis**).
   - Mendukung API key opsional (**DeepL**, **Gemini AI**, **Google Cloud**) yang disimpan terenkripsi lokal via **Windows DPAPI**, lengkap dengan tombol **Tes** di Pengaturan.

## Cara Menjalankan

1. **Jalankan langsung:** Double-click **`Live Translate.lnk`** di folder root (atau `dist\LiveTranslate.exe`).
2. **Pasang shortcut Desktop & Start Menu (opsional):** Double-click **`Install-Shortcut.bat`** sekali.

## Struktur Folder

```text
Live Translate/
├── .gitignore
├── Install-Shortcut.bat     # Membuat shortcut Desktop & Start Menu ke dist\LiveTranslate.exe
├── Live Translate.lnk       # Shortcut 1-klik ke dist\LiveTranslate.exe
├── LiveTranslate.slnx       # Solution .NET
├── README.md
├── dist/                    # Hasil build Release siap pakai (5 file)
├── docs/
│   └── DESIGN.md            # Spesifikasi arsitektur
├── src/
│   ├── LiveTranslate.App/   # Aplikasi WPF, System Tray, dan overlay
│   └── LiveTranslate.Core/  # Config (DPAPI), OCR, Translation providers, Win32 hooks
└── tests/
    └── LiveTranslate.Core.Tests/
```

## Perintah Developer

```powershell
dotnet build LiveTranslate.slnx -c Release --nologo
dotnet run --project tests/LiveTranslate.Core.Tests/LiveTranslate.Core.Tests.csproj -c Release --no-build
dotnet publish src/LiveTranslate.App/LiveTranslate.App.csproj -c Release -p:DebugType=none -p:DebugSymbols=false -o dist --nologo
```

## Tips Game & OCR

- Gunakan mode **Borderless Windowed / Windowed Fullscreen** agar overlay tampil normal dan aman dari anti-cheat.
- Jika game berjalan sebagai **Administrator** (UIPI memblokir input), klik kanan ikon **LT** di System Tray lalu pilih **Restart sebagai Administrator** (atau klik tombol di Translate Bar).
- Untuk OCR bahasa lain (Jepang, Korea, Mandarin, dll.), pasang Language Pack di **Windows Settings > Time & language > Language & region** (bisa dibuka langsung dari Pengaturan).
