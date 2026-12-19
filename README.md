<div align="center">

<img src="media/Compact.png" alt="Pulselet with sample quota readings for Claude, Codex and Antigravity" width="335">

# Pulselet

**See your AI quotas at the top of your Windows desktop.**

[Download for Windows x64](https://github.com/GigiBeridzeAxal/Pulselet/releases/latest) · [Watch the demo with sound](https://github.com/GigiBeridzeAxal/Pulselet/releases/download/v1.4.0/Pulselet.mp4) · [Technical notes](Research.md)

</div>

Pulselet shows how much Claude, Codex and Antigravity usage you have left. Hold **Ctrl** near the top center of your screen to see reset times and weekly limits. Release Ctrl to get back to work.

<div align="center">
<a href="https://github.com/GigiBeridzeAxal/Pulselet/releases/download/v1.4.0/Pulselet.mp4"><img src="media/Demo.webp" width="768" alt="Pulselet opens to show five-hour and weekly quotas and switches to light mode"></a>
<br>
<sub>Sample readings · <a href="media/Expanded.png">Dark mode</a> · <a href="media/Light.png">Light mode</a></sub>
</div>

## Get started

1. Download the ZIP from the [latest release](https://github.com/GigiBeridzeAxal/Pulselet/releases/latest) and extract it to a permanent folder.
2. Sign in to at least one supported Windows CLI with a qualifying subscription. You only need the tools you use.
3. Run **Pulselet.exe**. The strip appears as each provider returns a supported quota.

Requires x64 Windows with .NET Framework 4.8 or newer. The build is unsigned. No administrator access or additional API keys are required.

To start Pulselet when you sign in, press **Win + R**, enter `shell:startup`, and place a shortcut to **Pulselet.exe** in the folder. Remove the shortcut to disable automatic startup.

## Using the strip

| Action | Result |
| --- | --- |
| Point at the strip without Ctrl | The strip fades and clicks reach the app underneath. |
| Hold Ctrl near the strip | The panel opens after a short delay. Keep Ctrl held while using it. |
| Click a provider, then a limit | Choose the quota shown in the strip. The smaller bar shows the other time window when available. |
| Click the pin | Keep details visible. Clicks still pass through when you release Ctrl. |
| Select the moon or sun beside Refresh | Switch between light and dark. The switch makes a soft click and remembers your choice. Turn off animation effects in Windows to skip its bounce. |
| Open **…** | Switch between used and remaining percentages, adjust the hover range, reset the displayed limits or hide the widget. |
| Right-click the tray icon | Recheck subscriptions, show or hide the strip, or quit. |

The strip fits one to three providers. If none qualify, only the tray icon remains. Zero remaining quota still appears. You can open the widget again from the tray or by running the executable a second time.

## Supported accounts

| Provider | Local interface | Tested CLI version |
| --- | --- | --- |
| [Claude Code](https://code.claude.com/docs/en/statusline) | Experimental `get_usage` request with transcript scanning disabled | 2.1.353 |
| [Codex](https://developers.openai.com/codex/app-server/) | App server `account/rateLimits/read` and, when needed, `account/read` | 0.179.0 |
| [Antigravity](https://antigravity.google/docs/cli/commands/usage/) | `agy usage --json` with model groups | 1.6.1 |

Claude and Codex report plan names. When Antigravity omits the tier, Pulselet infers subscription access from a five-hour and a weekly window in the same model group. A subscription with weekly-only data and no tier name may be missed. API-key sessions and unrecognized plans are hidden.

The display updates every second. The app checks quotas about every 30 seconds while expanded or after local activity and every three minutes when idle. A check can take up to 25 seconds. Failed checks hide the provider until a retry succeeds. After signing in, choose **Recheck subscriptions** in the tray menu. Manual checks have an eight-second cooldown.

## Updating Pulselet

Starting with v1.3.0, Pulselet checks the latest stable GitHub release shortly after launch and every six hours. You can also open **… → Check for updates** or use the tray menu. When a newer package is available, select **Update** to download it and restart in place. Keep `Pulselet.exe` in a folder you can write to. Your preferences and startup shortcut stay in place.

If you installed v1.2.0, quit that version and replace its executable once with the latest download. It predates the updater.

The updater requires the expected ZIP name and a matching SHA-256 digest from the GitHub release API. It reads only the expected executable and checks its assembly name and version. These builds are unsigned. The update mechanism trusts this repository and its release maintainers. The digest detects corruption, but it is not an independent publisher signature.

## Privacy

Pulselet runs the installed CLIs using their existing sign-ins. It listens for file changes in session directories without reading conversation contents. It does not send prompts, read token files or save raw CLI responses. The CLIs contact their providers to retrieve usage.

Update checks contact GitHub with the app version. They send no provider credentials or quota data. Display preferences are stored in `%LOCALAPPDATA%\Pulselet\preferences.txt`. Live readings stay in memory during normal use.

## Build from source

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

Create a stable GitHub release from the desired commit using a higher tag such as `v1.3.1`. The Windows release workflow tests a staged copy, sets the executable version from the tag, and attaches the ZIP and SHA-256 checksum. Make the release the latest. Installed clients detect it after the package finishes uploading. Drafts and prereleases are excluded.

To test packaging locally, run `.\package.ps1 -Tag v1.3.1`. Upload the ZIP and checksum in `dist` manually only if the release workflow is unavailable.
