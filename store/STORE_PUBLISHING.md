# Publishing SnapKit to the Microsoft Store

SnapKit is already configured to run cleanly as a Microsoft Store **MSIX** app (`PackagedRuntime.IsPackaged` automatically disables the GitHub self-installer and self-updater, switches startup to Windows' native `StartupTask`, and lets Microsoft Store sign and update the package for free).

## Step 1 — Reserve the App Name in Partner Center (~1 minute)

1. Sign in to [Microsoft Partner Center](https://partner.microsoft.com/dashboard/apps-and-games/overview) with your developer account (`mhmobasheri@hotmail.com`).
2. Click **Create a new app** → choose **MSIX or PWA app**.
3. Type **`SnapKit`** → click **Check availability** → **Reserve product name**.
   *(If `SnapKit` is already reserved by an unpublished app, pick a clean variant like `SnapKit Capture` and note the exact name.)*
4. In the left menu open **Product management → Product Identity** and copy these 3 exact values:
   - **`Package/Identity/Name`** *(example: `12345YourName.SnapKit`)*
   - **`Package/Identity/Publisher`** *(example: `CN=XXXXXXXX-XXXX-XXXX-XXXX-XXXXXXXXXXXX`)*
   - **`Package/Properties/PublisherDisplayName`**

> **Optional (one-time convenience):** Save those 3 values once in GitHub under **Settings → Secrets and variables → Actions → Variables** as:
> `MSIX_IDENTITY_NAME`, `MSIX_PUBLISHER`, and `MSIX_PUBLISHER_DISPLAY_NAME`.
> Then future builds only require clicking **Run workflow** with no typing!

## Step 2 — Build the Store `.msix` on GitHub (~1 minute)

1. Open [Actions → Build Microsoft Store MSIX](https://github.com/d1same/SnapKit/actions/workflows/store-msix.yml).
2. Click **Run workflow**, paste your 3 Partner Center values *(or leave blank if you saved them as repo variables)*, and click **Run workflow**.
3. When finished (~1 minute), download the **`SnapKit-Store-MSIX`** artifact zip and unzip **`SnapKit-store-x.y.z.0-x64.msix`**.
   *(Do **not** sign it yourself — Microsoft Store signs MSIX packages automatically with Microsoft's trusted certificate for free!)*

## Step 3 — Submit in Partner Center (~3 minutes)

Start a new submission in Partner Center and fill out the 4 required sections:

- **Packages**: Upload **`SnapKit-store-x.y.z.0-x64.msix`**.
- **Properties**:
  - Category: **Productivity** (Subcategory: **Tools**)
  - Privacy Policy URL: `https://github.com/d1same/SnapKit/blob/main/PRIVACY.md`
  - **Notes for certification** *(important for `runFullTrust`)* — paste this:
    > SnapKit is a Win32/WPF desktop screenshot, offline OCR, and screen-recording utility. It declares `runFullTrust` to capture desktop regions/windows via Win32 GDI, register global Print Screen / capture hotkeys (`WH_KEYBOARD_LL` / `RegisterHotKey`), record system/mic audio via WASAPI, and detect clicks during optional Step-by-Step Guide recording (`WH_MOUSE_LL`). All processing is 100% local with zero cloud uploads or telemetry.
- **Age ratings**: Complete the quick IARC questionnaire (All Ages / Everyone).
- **Store listings (English)**:
  - **App icon (300×300)**: Upload `store/Assets/PartnerCenter-300x300.png` from this repo.
  - **Screenshots**: Upload 2–4 real Windows screenshots of SnapKit in action.
  - **Short description**:
    > Fast, zero-dependency Windows screenshot, Excel OCR table, step-by-step guide, and tutorial MP4/GIF tool.
  - **Description**:
    > SnapKit sits quietly in your Windows system tray and helps you capture, annotate, explain, and share anything on your screen in seconds — with zero cloud uploads, zero telemetry, and nothing saved to disk unless you ask.
    >
    > Key features:
    > • Instant area, window, full-screen, multi-monitor, delayed, and auto-stitched scrolling capture (up to 20,000 px)
    > • Clean floating annotation toolbar: arrows, pen, boxes, callouts, numbered steps (1, 2, 3…), 2× Magnifier loupe, Spotlight focus, Docs Backdrop Frames, and optional Ticket Proof Stamps
    > • Built-in privacy protection: Pixelate Blur, Solid Redact, and one-click offline Auto-Blur for emails, IP addresses, phones, credit cards, API keys, and passwords
    > • Offline Windows OCR with smart Table (Excel / Google Sheets) mode — paste tables straight into spreadsheet cells
    > • Record MP4 (H.264 + system audio & mic) or animated GIFs with click rings, 3-2-1 countdown, Live Draw, Live Blur, and a post-recording timeline editor
    > • Step-by-Step Client Guide recorder — click through any workflow to build a numbered visual guide ready to paste into Outlook, Word, or ticket portals
    > • Combine 2–6 recent shots into Before/After or multi-step images, Pin shots always-on-top, and Print (Ctrl+P) with automatic multi-page pagination

Click **Submit to the Store** — Microsoft Store review typically completes within 24–72 hours!
