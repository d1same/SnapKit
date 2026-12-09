# SnapKit — Project Rules

Extends the global `# Execution Rules` with SnapKit-specific verification and release settings.

## Verification
- Always run `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1` before finishing any change and report the real output.
- Keep [FEATURES.md](FEATURES.md) updated whenever user-facing features, shortcuts, or files change, and regression-check adjacent flows.
- Verify both **Dark** and **Light** themes and narrow/HiDPI layouts when changing any WPF/WinForms UI in `app/Ui/`.
- Keep memory footprint lightweight: detach `RenderTargetBitmap` / clipboard `InteropBitmap` handles, avoid duplicate full-frame clones, clean up windows in `Closed`, and trigger `MemoryTrimmer.ScheduleIdleTrim()`.

## SnapKit Release Override
- **Automatic shipping (SnapKit only)**: Committing, pushing to `d1same/SnapKit` (`main`), and tagging/publishing **verified** `v*` releases to **GitHub Releases** and the **Microsoft Store** (`SnapKit`, Product ID `9PHTKVBK521J`) are pre-approved to run automatically once `scripts/verify.ps1` passes green.
- **Hard Stop (unchanged)**: Never touch any other Microsoft Partner Center app, delete untracked files/user data, modify secrets/billing, or send external emails without explicit approval.
