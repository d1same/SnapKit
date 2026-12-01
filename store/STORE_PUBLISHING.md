# Publishing SnapKit to the Microsoft Store

SnapKit is configured to run cleanly as a Microsoft Store **MSIX** app (`PackagedRuntime.IsPackaged` automatically disables the GitHub self-installer and self-updater, switches startup to Windows' native `StartupTask`, and lets Microsoft Store sign and update the package for free).

> **Privacy & Security:** Never commit Partner Center IDs, Entra tenant/client credentials, or personal contact details to this repository. Keep all Store identifiers and credentials strictly in **GitHub Actions Secrets**.

## Step 1 — Reserve the App Name in Partner Center

1. Sign in to [Microsoft Partner Center](https://partner.microsoft.com/dashboard/apps-and-games/overview) with your Microsoft developer account.
2. Click **New product** → choose **MSIX or PWA app**.
3. Reserve the product name and open **Product management → Product Identity** to copy:
   - `Package/Identity/Name`
   - `Package/Identity/Publisher`
   - `Package/Properties/PublisherDisplayName`
   - `Store ID` (Product ID)

Save these in GitHub under **Settings → Secrets and variables → Actions → Secrets**:
- `MSIX_IDENTITY_NAME`
- `MSIX_PUBLISHER`
- `MSIX_PUBLISHER_DISPLAY_NAME`
- `MSSTORE_PRODUCT_ID`

## Step 2 — Build the Initial Store `.msix` on GitHub

1. Open [Actions → Build & Publish Microsoft Store MSIX](https://github.com/d1same/SnapKit/actions/workflows/store-msix.yml).
2. Click **Run workflow** (with `publish_to_store` unchecked for the very first submission) and wait ~1 minute.
3. Download the **`SnapKit-Store-MSIX`** artifact zip and unzip **`SnapKit-store-x.y.z.0-x64.msix`**.
   *(Do **not** sign it yourself — Microsoft Store signs MSIX packages automatically with Microsoft's trusted certificate for free.)*

## Step 3 — Complete Submission 1 in Partner Center

*(Microsoft Store CLI requires the initial Store submission — listing, screenshots, and IARC age rating — to be created once in Partner Center before automated updates can publish.)*

Fill out the 4 required sections:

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

## Step 4 — Automatic Updates Going Forward

Once Submission 1 is published and your Microsoft Entra ID application credentials are saved in GitHub Actions Secrets:
- `MSSTORE_SELLER_ID`
- `MSSTORE_TENANT_ID`
- `MSSTORE_CLIENT_ID`
- `MSSTORE_CLIENT_SECRET`

Every time you bump `<Version>` in `SnapKit.csproj` and push a `v*` tag (for example `v0.5.2`), GitHub Actions automatically:
1. Builds the GitHub Release zip (`release.yml`), and
2. Builds the updated `.msix` and publishes it strictly to SnapKit's `MSSTORE_PRODUCT_ID` on the Microsoft Store (`store-msix.yml`).
