# SnapKit Privacy Policy

**Last updated:** November 30, 2026

SnapKit is designed to work **100% locally on your Windows device**.

## Data Collection

- **No telemetry or analytics**: SnapKit does not collect usage analytics, crash telemetry, advertising IDs, or personal information.
- **No cloud uploads**: Screenshots, OCR text/tables, step-by-step guides, and MP4/GIF recordings are processed entirely on your computer using built-in Windows APIs (`Windows.Media.Ocr`, Media Foundation, WASAPI, and GDI/WPF). Nothing is ever uploaded to any remote server.
- **Memory-first captures**: Captures stay in memory unless you explicitly choose to copy, save, or print them. Temporary recording files are stored locally in your Windows user temp folder and automatically cleaned up.
- **Audio & Microphone (Optional)**: Microphone and system audio capture are only used while you actively record an MP4 video with those options enabled. Audio is written only to your local recording file and never transmitted anywhere.
- **Local Settings**: Your shortcut and style preferences are stored locally on your PC under `%APPDATA%\SnapKit\settings.json`.
- **Microsoft Store Updates**: When installed from the Microsoft Store, app updates are handled solely by the Microsoft Store and SnapKit makes **zero** outbound network requests. *(The standalone GitHub release build checks public GitHub Releases on `github.com/d1same/SnapKit` for newer versions.)*

## Contact

For questions or privacy requests, open an issue at [https://github.com/d1same/SnapKit/issues](https://github.com/d1same/SnapKit/issues) or email `mhmobasheri@hotmail.com`.
