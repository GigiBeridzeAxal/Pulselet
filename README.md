<div align="center">

<img src="media/Compact.png" alt="Pulselet with sample quota readings for Claude, Codex and Antigravity" width="335">

# Pulselet

**See your AI quotas at the top of your Mac or Windows desktop.**

[Download for macOS](https://github.com/GigiBeridzeAxal/Pulselet/releases/download/v1.5.0/Pulselet-1.5.0-macos-universal.zip) · [Download for Windows x64](https://github.com/GigiBeridzeAxal/Pulselet/releases/download/v1.5.0/Pulselet-1.5.0-windows-x64.zip) · [Watch the demo](https://github.com/GigiBeridzeAxal/Pulselet/releases/download/v1.5.0/Pulselet.mp4)

</div>

Pulselet shows how much Claude, Codex and Antigravity usage you have left. Hold **⌘ Command** on Mac or **Ctrl** on Windows and point near the top center of your screen to see reset times and weekly limits. Release the key to get back to work.

<div align="center">
<a href="https://github.com/GigiBeridzeAxal/Pulselet/releases/download/v1.5.0/Pulselet.mp4"><img src="media/Demo.webp" width="768" alt="Pulselet opens in Windows, shows five-hour and weekly quotas, switches to light mode and displays both download options"></a>
<br>
<sub>Sample readings · <a href="media/Expanded.png">Dark mode</a> · <a href="media/Light.png">Light mode</a></sub>
</div>

## Get started

### macOS 13 or later

1. Download the universal Mac ZIP from the [latest release](https://github.com/GigiBeridzeAxal/Pulselet/releases/latest). The same app runs on Apple Silicon and Intel.
2. Extract the ZIP and move **Pulselet.app** to **Applications**. The app is ad hoc signed and has no Apple notarization. macOS may block the first launch. Review [Apple’s guidance for apps from unidentified developers](https://support.apple.com/guide/mac-help/open-a-mac-app-from-an-unknown-developer-mh40616/mac) before deciding whether to open it.
3. Sign in to a supported CLI, then launch Pulselet. The waveform icon in the menu bar offers **Recheck subscriptions**, **Open at login**, themes, and updates. The first launch from Applications requests login registration. Approve it in Login Items if required.

Hold **⌘** and hover at the top of the primary display. On a MacBook with a camera housing, Pulselet leaves a gap for the camera and puts the expanded controls below it. See [Mac setup and builds](macOS/README.md).

### Windows x64

1. Download the ZIP from the [latest release](https://github.com/GigiBeridzeAxal/Pulselet/releases/latest) and extract it to a permanent folder.
2. Sign in to at least one supported Windows CLI with a qualifying subscription. You only need the tools you use.
3. Run **Pulselet.exe**. The strip appears as each provider returns a supported quota.

Requires x64 Windows with .NET Framework 4.8 or newer. The build is unsigned. No administrator access or additional API keys are required.

To start Pulselet when you sign in, press **Win + R**, enter `shell:startup`, and place a shortcut to **Pulselet.exe** in the folder. Remove the shortcut to disable automatic startup.

## Using the strip

| Action | Result |
| --- | --- |
| Point at the strip without the modifier | The strip fades and clicks reach the app underneath. |
| Hold ⌘ on Mac or Ctrl on Windows near the strip | The panel opens after a short delay. Keep the key held while using it. |
| Click a provider, then a limit | Choose the quota shown in the strip. The smaller bar shows the other time window when available. |
| Click the pin | Keep details visible. Clicks still pass through when you release the key. |
| Select the moon or sun beside Refresh | Switch between light and dark. The switch makes a soft click and remembers your choice. It follows your system’s reduced motion setting. |
| Open **…** | Switch between used and remaining percentages, adjust the hover range, reset the displayed limits or hide the widget. |
| Click the menu bar icon on Mac or right-click the Windows tray icon | Recheck subscriptions, show or hide the strip, or quit. |

The strip fits one to three providers. If none qualify, only the menu bar or tray icon remains. Zero remaining quota still appears. Use the icon to show a hidden widget or open the app again.

## Supported accounts

| Provider | Local interface | CLI version tested on Windows |
| --- | --- | --- |
| [Claude Code](https://code.claude.com/docs/en/statusline) | Experimental `get_usage` request with transcript scanning disabled | 2.1.353 |
| [Codex](https://developers.openai.com/codex/app-server/) | App server `account/rateLimits/read` and, when needed, `account/read` | 0.179.0 |
| [Antigravity](https://antigravity.google/docs/cli/commands/usage/) | `agy usage --json` with model groups | 1.6.1 |

Claude and Codex report plan names. When Antigravity omits the tier, Pulselet infers subscription access from a five-hour and a weekly window in the same model group. A subscription with weekly-only data and no tier name may be missed. API-key sessions and unrecognized plans are hidden.

Countdowns update every second. While expanded, Pulselet checks active quotas about every 30 seconds. In compact mode, macOS checks active quotas every minute. Windows checks after local activity or every three minutes when idle. A check can take up to 25 seconds. Failed checks hide the provider until a retry succeeds. After signing in, choose **Recheck subscriptions** from the menu. Manual checks have an eight-second cooldown.

## Updating Pulselet

Pulselet checks the latest stable GitHub release shortly after launch and every six hours. Open **… → Check for updates** or use the menu bar or tray menu. When a newer package is available, select **Update** to download it and restart in place. Keep the app in a folder you can write to.

If you installed v1.2.0, quit that version and replace its executable once with the latest download. It predates the updater.

The updater requires the expected ZIP name and a matching SHA-256 digest from the GitHub release API. Windows checks the assembly name and version. macOS verifies the bundle identifier, version and code signature before swapping apps. The updater trusts this repository and its release maintainers. The digest detects corruption. Neither platform has an independent publisher signature.

## Privacy

Pulselet runs the installed CLIs using their existing sign-ins. Windows also listens for file changes in session directories without reading conversation contents. Pulselet does not send prompts, read token files or save raw CLI responses. The CLIs contact their providers to retrieve usage.

Update checks contact GitHub with the app version. They send no provider credentials or quota data. Display preferences use UserDefaults on macOS and `%LOCALAPPDATA%\Pulselet\preferences.txt` on Windows. Live readings stay in memory during normal use.

## Build from source

For macOS, run `bash macOS/build.sh v1.5.0 --test` from the repository root with Xcode command line tools installed. See the [Mac build guide](macOS/README.md).

Install a current .NET SDK on Windows x64 and open PowerShell in the repository. Quit any running copy in the same folder before rebuilding.

```powershell
.\build.ps1 -Test
.\build.ps1
.\Pulselet.exe
```

The project uses WPF, Win32 and the .NET Framework libraries included with Windows. The offline tests exercise the parsers, subscription filtering and layout with sample data. Optional `.\build.ps1 -Live` queries the installed CLIs and can save private quota snapshots to the ignored `design` folder. See [Research.md](Research.md) for the rendering comparison and implementation notes.

## Credits

Provider icons come from [Lobe Icons](https://github.com/lobehub/lobe-icons) under the [MIT license](assets/LICENSE-lobe-icons.txt). All product names and marks belong to their respective owners. Pulselet is an independent project.

The motion demo uses [Geist](https://github.com/vercel/geist-font).

Music in the demo is an edited excerpt of [Electric Dreams by Scott Buckley](https://www.scottbuckley.com.au/library/electric-dreams/) under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The mix includes EQ and volume changes. The interface sounds use edited samples from [Kenney's Interface Sounds](https://github.com/Calinou/kenney-interface-sounds) under [CC0](https://creativecommons.org/publicdomain/zero/1.0/).

## Publishing an update

Publish a stable GitHub release from the desired commit using a higher tag such as `v1.5.1`. The release workflow tests both platforms, sets their versions from the tag and attaches both ZIPs and checksums. Make the release the latest. Installed clients detect it after their package finishes uploading. Drafts and prereleases are excluded.

To test packaging locally, run `.\package.ps1 -Tag v1.5.1` on Windows or `bash macOS/build.sh v1.5.1 --test` on Mac.
