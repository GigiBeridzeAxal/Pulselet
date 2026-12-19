# Pulselet for Mac

[Download the universal ZIP](https://github.com/GigiBeridzeAxal/Pulselet/releases/download/v1.5.0/Pulselet-1.5.0-macos-universal.zip) for macOS 13 or newer. Apple Silicon and Intel use the same app.

<p align="center">
<img src="../media/MacDark.png" width="360" alt="Dark mode with three providers and secondary weekly limits">
<img src="../media/MacLight.png" width="360" alt="Light mode with three providers and secondary weekly limits">
<br><sub>Native Mac previews with sample readings</sub>
</p>

## First launch

<p align="center"><img src="../media/MacNotch.png" width="536" alt="Compact mode with space around a MacBook camera housing"></p>

1. Extract the ZIP and move **Pulselet.app** to **Applications** or **~/Applications**. The binary is ad hoc signed. It has no Apple Developer ID or notarization. If macOS blocks it, review [Apple’s guidance](https://support.apple.com/guide/mac-help/open-a-mac-app-from-an-unknown-developer-mh40616/mac) or build the app locally.
2. Sign in with Claude Code, Codex CLI or Antigravity CLI using a supported subscription. Installing a desktop client alone may leave the CLI unavailable.
3. Open Pulselet. Look for the waveform in the menu bar. When the app first runs from Applications, it requests **Open at login** using macOS Login Items. Manage that setting from the menu or System Settings.
4. Hold **⌘ Command** near the top center of the primary screen for a moment. Keep holding while you click. Release to collapse. The pin keeps details visible and releases clicks to the app beneath.

Select a provider and a time window to put it on the strip. The smaller meter shows another available window for the same group. Use the sun or moon to change themes and **…** for display settings, hover distance and updates.

## If the strip is missing

- Use **Show Pulselet** if hidden. Select **Recheck subscriptions** after installing a CLI or signing in. A check can take up to 25 seconds.
- Only accounts with a recognized subscription and readable quota data appear. If none qualify, Pulselet keeps the menu bar icon available.
- In Terminal, check the relevant tool with `command -v claude`, `command -v codex` or `command -v agy`. Pulselet checks common Homebrew, npm, nvm, Volta, mise, asdf and local binary locations, plus its inherited PATH. Finder can have a different PATH from Terminal.
- The provider interfaces and plan limitations are described in the [account guide](../README.md#supported-accounts). Claude’s usage request is experimental. A failed read hides the provider until the next successful check.

## Privacy and updates

The app runs local CLI requests over standard input and output, with no prompts or shell startup scripts. Only the provider’s own tool handles its login. No Accessibility or Input Monitoring grant is required. Preferences use UserDefaults.

The app checks the public GitHub release feed at launch and every six hours. You choose whether to install. The updater verifies the expected asset name, GitHub SHA-256 digest, bundle identity, version and local code signature. It exchanges the old and new bundles on the same volume and attempts to revert the swap if macOS rejects the relaunch. This trusts the repository maintainers. If the app’s folder is read-only, download the new ZIP and replace the app manually.

## Build and test

From a Mac with Xcode command line tools, run these commands at the repository root.

```bash
bash macOS/build.sh v1.5.0 --test
open dist/mac
```

The version argument must be a stable three-part tag. The script produces a universal ZIP, a checksum and sample previews. It checks both CPU slices and exercises the updater against the actual package. `bash macOS/test.sh` runs the smaller offline test suite. These tests use simulated CLI replies. They do not require a paid account.

The package uses SwiftUI for the content, an AppKit nonactivating panel and menu bar item, and Service Management for login. The build has no third-party package dependencies. Provider marks are rendered from the SVG files in [assets](../assets) and covered by the included [Lobe Icons license](../assets/LICENSE-lobe-icons.txt).
