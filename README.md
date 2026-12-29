# PLEASE READ!
This project is developed with the help of AI and contains AI-generated code. If you are not comfortable running software containing AI generated code, please skip this project or review the source before using it.

# ED Overlay

ED Overlay helps you navigate Elite's left panel when you're doing AFK missions or stacking wing mining missions.

**[Download for Windows x64](https://github.com/heavy333/ED-Overlay/releases/latest/download/ED-Overlay-win-x64.zip)** | [SHA-256 checksums](https://github.com/heavy333/ED-Overlay/releases/latest/download/ED-Overlay-SHA256.txt) | [Release notes](https://github.com/heavy333/ED-Overlay/releases/latest)

![ED Overlay imports a stock list, marks missions for the current station and labels carriers with their cargo as you scroll](https://raw.githubusercontent.com/heavy333/ED-Overlay/main/docs/ed-overlay.gif)

**Carrier Finder** puts cargo names beside the carriers in **Navigation**. Paste your stock list once, then scroll through the panel to find the carrier you need.

**Station Missions** helps when you've stacked missions from several stations. Dock and open **Transactions** to see which ones belong to this stop. This is especially helpful for AFK mission sharing. You can use it without a stock list.

![ED Overlay with Carrier Finder and Station Missions switched on](docs/menu.png)

## Getting started

You'll need the English PC version of Elite Dangerous and 64-bit Windows 10 (version 2004 or later) or Windows 11. Run the game in **Borderless** or **Windowed** mode. A flat screen at 1920x1080 works well.

1. Download `ED-Overlay-win-x64.zip` using the link above and extract it to a folder of your choice.
2. Run **EDOverlay.exe**. Both switches are enabled by default.
3. If you're using Carrier Finder, [import your list](#carrier-finder). Minimize the menu and switch back to Elite.

Click **?** or press **F1** in ED Overlay for the quick guide. Press **Esc** to close the guide. Closing the main window stops the overlay.

<details>
<summary>See the quick guide</summary>

![The in-app guide with an example stock list](docs/guide.png)

</details>

## Carrier Finder

Copy a stock report as text, or press **Win+Shift+S** and snip the part of the screen with the list. Include the system name and each carrier's full callsign.

You can also write your own list. Use one system per import and one line per commodity. Here's an example with fictional carriers.

```text
System: LHS 20
Indite x 1,200 t - Wayfarer (ABC-123)
Gold x 800 t - Horizon (XYZ-789)
Tritium x 500 t - Wayfarer (ABC-123)
```

1. In ED Overlay, click **Import Carrier Stock** or press **Ctrl+V**. The button briefly shows how many carriers it found. Hover over it to check the system and import time.
2. In that system, open **Navigation** in the left panel and filter for **Carriers**.
3. Scroll through the list!

ED Overlay checks the full callsign and only marks carriers with stock left on your list. If the list has no system name, it uses your current system in Elite.

**Stock can change while you're flying.** The app uses the copy you gave it. Import a fresh list when the numbers change. Each successful import replaces the previous list, so copy everything you need in one go. If the import fails, your old list stays in place. Lists expire after 24 hours.

## Station Missions

Dock, open **Transactions** and choose **Missions**. A red outline means a wing mining or massacre mission belongs to this station.

ED Overlay matches massacre missions to the station where you picked them up. If you took missions with the same title at different stations, some may go unmarked.

## Troubleshooting

- **No outlines?** Check the switches, switch back to Elite and pause on a fully visible row. If you've just changed displays, reopen the left panel or restart ED Overlay.
- **Missing a carrier?** Check the system, the callsign and the age of the list. Try copying the text directly or take a closer screenshot with the full callsigns visible.
- **Missing a mission?** Make sure you're docked at the right station. The app needs the journal entry from when you accepted the mission. For missions with identical titles, opening the details and returning to the list can help ED Overlay tell them apart. Reading mission details is still experimental.
- **Trouble reading the panel?** Small text, unusual HUD colours, other overlays, head tracking, VR and HDR can all affect recognition.

Windows Graphics Capture may draw a border around the game. Windows may show **Unknown publisher** when you open the app. You can [verify your download](#verify-your-download) before running it.

Still stuck? [Report a bug](https://github.com/heavy333/ED-Overlay/issues/new?template=bug.yml) or [check the changelog](https://github.com/heavy333/ED-Overlay/blob/main/CHANGELOG.md).

## What stays on your PC

ED Overlay reads Elite's `Journal.*.log` and `Status.json` in the `Frontier Developments\Elite Dangerous` folder under Saved Games. It keeps commanders separate and leaves the files untouched.

The app only reads the game window while Elite is in front and the left panel is open. It reads your clipboard only when you import a list. Text recognition runs locally with Tesseract. The app doesn't save screenshots, copy your journals or send data anywhere. You do all the flying, targeting and mission hand-ins yourself.

The switches and imported list are saved in `%LOCALAPPDATA%\EDOverlay\preferences.json`. To start fresh, close ED Overlay and delete that file. To uninstall, delete the extracted app folder as well.

## Build from source

On Windows x64, install PowerShell 7 and the .NET 10 SDK. Open PowerShell and run the following commands.

```powershell
git clone https://github.com/heavy333/ED-Overlay.git
Set-Location ED-Overlay
./Build.ps1 -CheckBundle
```

If you downloaded the source ZIP, extract it and run just the last command in the folder containing `Build.ps1`.

The build runs the offline tests and checks that the packaged app starts. Run `output/ED-Overlay-win-x64/EDOverlay.exe` to try it. The portable ZIP, source ZIP and SHA-256 checksums are in `output/`. The portable app includes the .NET runtime, Tesseract 5.5.6 and English recognition data.

<details>
<summary>Build options and tests</summary>

The original build used .NET SDK 10.0.116. To rebuild the bundled OCR library, run `./Build-Ocr.ps1` before the normal build. This optional step downloads a compiler and checks the hashes of the upstream archives in `.local/native`.

Use `EDOverlay.exe --minimized` to keep the menu out of the way at startup. `EDOverlay.exe --self-check` runs a quick test without reading the clipboard or game window.

| Exit code | Meaning |
| --- | --- |
| 0 | All checks passed |
| 11 | OCR failed to start |
| 12 | The desktop or click-through overlay failed to start |
| 13 | Windows Graphics Capture is unavailable |

`EDOverlay.Tests.exe` runs the offline checks by default. These extra commands are optional.

| Arguments | What they check |
| --- | --- |
| `capture` | Capture and resizing of a test window. The display must be on. |
| `window output-folder` | Menu, guide and stock import using isolated test data |
| `journal` | Local game journals, reporting aggregate counts |
| `replay folder` | Row matching against the original screenshots and `stock-tonnes.txt`, with one expected quantity per line |
| `layout folder` | Variations in screenshot size and HUD colour |
| `scroll video.mp4` | Carrier labels while scrolling, sampled at 20 frames per second. Add `full` to check all 1,300 frames. This test needs FFmpeg on the path. |

The replay, layout and scroll tests use private game captures that aren't included in the repository. The menu and guide images above are the only screenshots in the archives.

</details>

## Verify your download

The signed checksum file covers both the ZIP and the EXE. The EXE itself doesn't have a Windows code signing certificate.

<details>
<summary>Check both files in PowerShell (optional)</summary>

You'll need OpenSSL 3 or newer for this check. You don't need it to run ED Overlay.

1. Save the [checksums](https://github.com/heavy333/ED-Overlay/releases/latest/download/ED-Overlay-SHA256.txt), [signature](https://github.com/heavy333/ED-Overlay/releases/latest/download/ED-Overlay-SHA256.txt.sig) and [public key](https://github.com/heavy333/ED-Overlay/releases/latest/download/ED-Overlay.pub) next to the ZIP. Use files from the same release.
2. Extract the ZIP so the `ED-Overlay-win-x64` folder sits beside it. Leave the EXE closed.
3. Open PowerShell in the folder containing the ZIP and run this check. It checks the fingerprint of [ED Overlay's Ed25519 key](https://github.com/heavy333/ED-Overlay/blob/main/ED-Overlay.pub), verifies the signature and checks both files.

```powershell
& {
    $ErrorActionPreference = 'Stop'
    $keyHash = 'daa727f17c93ce9df8d257f7fddde75dcb73a5b07a7cb478fa0ba24f43a98c04'
    if ((Get-FileHash ED-Overlay.pub).Hash -ne $keyHash) { throw 'Unexpected public key' }
    openssl pkeyutl -verify -pubin -inkey ED-Overlay.pub -rawin -in ED-Overlay-SHA256.txt -sigfile ED-Overlay-SHA256.txt.sig
    if ($LASTEXITCODE -ne 0) { throw 'Invalid signature' }

    $checks = Get-Content ED-Overlay-SHA256.txt
    foreach ($file in 'ED-Overlay-win-x64.zip', 'ED-Overlay-win-x64/EDOverlay.exe') {
        $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
        if ($checks -notcontains "$hash  $file") { throw "Checksum mismatch for $file" }
        "Verified $file"
    }
}
```

Look for a `Verified` line for each file. If the check fails, leave the EXE closed and download the files again from the same release.

</details>

ED Overlay is an independent player project. Its code is available under the [MIT License](LICENSE). Bundled components keep their [own licenses](ThirdPartyNotices.txt).
