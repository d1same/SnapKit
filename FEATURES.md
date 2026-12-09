# SnapKit — User-Facing Features Map

Living map of all user-facing features, entry points, owning files, verification steps, and adjacent features to regression-check after edits (per `AGENTS.md` Rule 2).

---

## 1. Screen Capture & Selection
- **Area / Window / Full Screen / All Monitors / Repeat Last Area / Delayed Capture (3s, 5s, 10s)**
  - **Entry points**: Left-click tray icon, global hotkeys (`PrtSc`, `Shift+PrtSc`, `Alt+PrtSc`, `Ctrl+Alt+PrtSc`), tray menu (`More captures ▸`, `Delayed capture ▸`).
  - **Files**: `app/Session/CaptureCoordinator.cs`, `app/Ui/OverlayWindow.cs`, `app/Ui/CountdownWindow.cs`, `app/Native/ScreenGrabber.cs`, `core/Annotations/SelectionAdjust.cs`.
  - **Key behaviors**: Smooth snap outline, `Space` mode cycling, `Enter`/`F` capture, `Space`+drag move during selection, `Esc`/right-click cancel, clickable/Esc-cancellable delayed countdown, multi-monitor HiDPI support.
  - **Check adjacent**: In-place editor launch, OCR capture, Recording region selection, Recent captures memory cap.

- **Scrolling Capture**
  - **Entry points**: `Ctrl+Shift+PrtSc`, tray → `More captures ▸ Scrolling capture`.
  - **Files**: `app/Session/ScrollCapture.cs`, `core/Imaging/ImageStitcher.cs`, `app/Ui/EditorWindow.cs`.
  - **Key behaviors**: Excludes HUD from capture, contrast-weighted overlap stitching, stops at end/`Esc`/20,000 px, opens in `EditorWindow`.
  - **Check adjacent**: `EditorWindow` zoom/fit, `ImageFile.Print` pagination, `RecentCaptures` PNG compression.

---

## 2. In-Place & Windowed Annotation Editor
- **Tools & Controls**
  - **Entry points**: After any capture, or reopening from `Recent captures ▸`, `Combine shots…`, or Pin `Edit` (`E`).
  - **Files**: `app/Ui/InPlaceEditorWindow.cs`, `app/Ui/EditorWindow.cs`, `app/Ui/ShotSurface.cs`, `app/Ui/ToolbarView.cs`, `app/Ui/EditorSession.cs`, `app/Ui/EditorKeys.cs`, `app/Ui/AnnotationPainter.cs`, `app/Ui/ShotRenderer.cs`, `app/Ui/ShotMenu.cs`, `core/Annotations/`.
  - **Tools**: Select (`V`), Arrow (`A`), Pen (`P`), Rectangle (`R`), Ellipse (`E`), Highlighter (`H`), Text (`T`), Callout (`C`), Numbered step (`N` + `Reset #1`), Blur (`B` + `Auto-blur PII`), Redact (`D` + `Auto-redact PII`), Spotlight (`S`, dark dim + multi-hole), Magnifier (`M`, 2× square loupe), Crop (`X`), Eyedropper (`I`, auto-copies `#HEX`).
  - **Actions & Shortcuts**: Undo (`Ctrl+Z`), Redo (`Ctrl+Y` / `Ctrl+Shift+Z`), Clear, Copy & close (`Ctrl+C` / `Enter`), Quick Save (`Ctrl+Shift+S`), Save as (`Ctrl+S`), Print (`Ctrl+P`), OCR (`O`), Pin (`Ctrl+T` / `Shift+P`), Duplicate (`Ctrl+D`), Nudge (`Arrows` / `Shift+Arrows`), `Esc` (deselects first, then closes).
  - **Check adjacent**: Light & Dark theme contrast, Photoshop corner/edge resize handles, right-click menu (`ShotMenu`), `RecentCaptures` update, idle memory trim.

---

## 3. Offline OCR (Text & Excel Table Mode)
- **Entry points**: `Ctrl+Shift+O`, tray → `Capture text (OCR)`, editor `OCR` button / `O` / right-click, Pin `OCR` button / `O` / right-click.
- **Files**: `app/Ocr/OcrClient.cs`, `app/Ocr/OcrFlow.cs`, `app/Ocr/OcrPage.cs`, `app/Ui/OcrSelectWindow.cs`, `app/Ui/OcrWindow.cs`, `core/Ocr/OcrPreprocess.cs`, `core/Ocr/OcrTextFixer.cs`, `core/Ocr/OcrTable.cs`, `core/Ocr/OcrMap.cs`, `core/Ocr/OcrText.cs`, `core/Ocr/SensitiveTextDetector.cs`.
- **Key behaviors**: 2×–3× Catmull-Rom upscaling + ClearType BT.709 grayscale + auto dark-mode inversion + unsharp mask + quiet-zone padding, safe `0`/`O`/`o` & `1`/`l`/`I`/`|` fixer, Text vs. Excel TSV Table mode (`Tab`), drag-select words with live copied preview, draggable bottom bar, `Ctrl+A` / `Ctrl+C` / `Ctrl+Shift+C`, `Esc` closes.
- **Check adjacent**: Auto-blur PII (`SensitiveTextDetector`), Pin OCR (`closeOnClickAway: false`), Light/Dark theme visibility on white sheets & dark terminals.

---

## 4. Pinned Floating Screenshots
- **Entry points**: Editor `Pin` button / `Ctrl+T` / `Shift+P` / right-click, tray → `Pin clipboard image`.
- **Files**: `app/Ui/PinnedWindow.cs`, `app/Imaging/ImageFile.cs` (`TryReadClipboardImage`).
- **Key behaviors**: Always-on-top floating window, hover bar (`Copy`, `OCR`, `Edit`, `Save`, opacity `%`, `×`) with responsive narrow-pin collapse, drag to move, wheel resize (exact aspect ratio, current-monitor clamp, HiDPI `%`), `Ctrl+Wheel` opacity (`20%–100%`), `O` OCR, `E` Edit in editor, double-click/`Ctrl+C` copy, `Ctrl+S`/`Ctrl+Shift+S`/`Ctrl+P`/`Ctrl+0`/`Esc`, detached clipboard read (no HBITMAP leak).
- **Check adjacent**: `OcrFlow` from pin, `EditorWindow.OpenNew` from pin, Light/Dark shadows, idle memory trim on close.

---

## 5. Tutorial Recording (MP4 & GIF) & Post-Recording Video Editor
- **Entry points**: `Ctrl+Alt+V` (MP4), `Ctrl+Alt+G` (GIF), tray → `Record video (MP4)` / `Record GIF`.
- **Files**: `app/Ui/RecordHudWindow.cs`, `app/Ui/LiveDrawOverlayWindow.cs`, `app/Ui/RecordingDoneWindow.cs`, `app/Ui/VideoEditorWindow.cs`, `app/Capture/RegionRecorder.cs`, `app/Capture/Mp4SinkWriter.cs`, `app/Capture/Mp4SourceReader.cs`, `core/Imaging/GifEncoder.cs`, `app/Capture/VideoAnnotationExporter.cs`, `app/Capture/WasapiCapture.cs`.
- **Key behaviors**: Floating HUD excluded from capture, MP4/GIF toggle, cursor/click rings, system audio + mic meter, 3-2-1 countdown (cancellable via `×`/`Esc`), Pause/Resume, live `Draw` (with Auto-fade & live pixelate blur, HUD auto-reclamps on-screen, `Esc` exits draw), post-recording `VideoEditorWindow` (trim handles with live seek, timed annotations, export lock, streaming GIF/MP4 export, Copy file / Save / Quick Save).
- **Check adjacent**: Global hotkey stop while recording, Light/Dark mode visibility, memory teardown on close.

---

## 6. Step-by-Step Client Guide & Combine Recent Shots
- **Step-by-Step Guide**
  - **Entry points**: Tray → `Step-by-step guide…`.
  - **Files**: `app/Session/StepGuideRecorder.cs`, `app/Ui/StepGuideWindow.cs`, `core/Imaging/StepGuideHtml.cs`.
  - **Key behaviors**: Records click-by-click steps, editable title & captions (multi-line supported in PNG export), Light/Dark output theme, `Copy as Image` (`Ctrl+C`), `Copy for Email / Docs` (CF_HTML), `Save PNG…` (`Ctrl+S`), `Save HTML…`, `Print…` (`Ctrl+P`).
- **Combine Recent Shots**
  - **Entry points**: Tray → `Combine shots…`.
  - **Files**: `app/Ui/CombineShotsWindow.cs`, `app/Session/RecentCaptures.cs`.
  - **Key behaviors**: Picks 2–6 recent captures (240 px WIC thumbnails), Side-by-Side / Vertical, No Labels / Before-After / Step 1, 2…, Dark/Light canvas, `Copy combined` (`Ctrl+C`), `Open in Editor`, `Save PNG…` (`Ctrl+S`), `Print…` (`Ctrl+P`).
- **Check adjacent**: `RecentCaptures` 10-item / 24 MB PNG cap, responsive wrapped bars at `MinWidth`, memory teardown on close.

---

## 7. System Tray, Themes, Settings, Auto-Update & Store Packaging
- **Tray Menu**: `app/Ui/TrayHost.cs` — flat divider-grouped menu, Dark/Light Windows popup theming, zero-leak `Recent captures` submenu (deferred cleanup on close), `Pin clipboard image`, `Check for updates…` (hidden in MSIX Store build).
- **Themes**: `app/Ui/Palette.cs`, `app/Native/WindowChrome.cs`, `app/Ui/DarkMenu.cs` — `Dark`, `Light`, and `System` (follow Windows) modes with distinct surface/border contrast against both dark and light desktops.
- **Settings**: `app/Ui/SettingsWindow.cs`, `core/Settings/AppSettings.cs`, `core/Settings/SettingsStore.cs` — global hotkeys (safe re-registration on theme switch), Appearance theme, Start with Windows, Click-away, Flash/Shutter, Quick Save folder, `PrtSc` Snipping Tool toggle.
- **Auto-Update & Releases**: `app/Update/ReleaseClient.cs`, `app/Ui/UpdateWindow.cs`, `.github/workflows/release.yml`, `.github/workflows/store-msix.yml` — GitHub Releases zip + automated Microsoft Store MSIX publishing for **SnapKit (`9PHTKVBK521J`)**.
- **Memory & Idle Footprint**: `app/Native/MemoryTrimmer.cs`, `app/Session/RecentCaptures.cs` — compact PNG recent store, detached `RenderTargetBitmap`s, zero duplicate OCR clones, full window `Closed` teardown, debounced idle LOH compaction.
